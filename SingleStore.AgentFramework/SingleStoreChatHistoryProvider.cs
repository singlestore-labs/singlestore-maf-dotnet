using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.VectorData;
using SingleStore.SemanticKernel;

namespace SingleStore.AgentFramework;

public sealed class SingleStoreChatHistoryProvider : ChatHistoryProvider
{
    private readonly ProviderSessionState<State> _sessionState;
    private IReadOnlyList<string>? _stateKeys;
    private readonly SingleStoreVectorStore _vectorStore;

    public SingleStoreChatHistoryProvider(
        SingleStoreVectorStore vectorStore,
        Func<AgentSession?, State>? stateInitializer = null,
        string? stateKey = null)
    {
        this._sessionState = new ProviderSessionState<State>(
            stateInitializer ?? (_ => new State(Guid.NewGuid().ToString("N"))),
            stateKey ?? this.GetType().Name);
        this._vectorStore = vectorStore ?? throw new ArgumentNullException(nameof(vectorStore));
    }

    /// <inheritdoc />
    public override IReadOnlyList<string> StateKeys => this._stateKeys ??= [this._sessionState.StateKey];

    protected override async ValueTask<IEnumerable<ChatMessage>> ProvideChatHistoryAsync(InvokingContext context, CancellationToken cancellationToken = default)
    {
        var state = this._sessionState.GetOrInitializeState(context.Session);
        // TODO: check name in other implementations
        // TODO: move to constructor?
        var collection = this._vectorStore.GetCollection<string, ChatHistoryItem>("MAFChatHistory");
        await collection.EnsureCollectionExistsAsync(cancellationToken);

        var records = await collection
            .GetAsync(
                // TODO: customize amount of rows
                x => x.SessionId == state.SessionDbKey, 10,
                new() { OrderBy = x => x.Descending(y => y.Timestamp) },
                cancellationToken)
            .ToListAsync(cancellationToken);

        var messages = records.ConvertAll(x => JsonSerializer.Deserialize<ChatMessage>(x.SerializedMessage!)!);
        // TODO: remove reverse
        messages.Reverse();
        return messages;
    }

    protected override async ValueTask StoreChatHistoryAsync(InvokedContext context, CancellationToken cancellationToken = default)
    {
        var state = this._sessionState.GetOrInitializeState(context.Session);

        // TODO: check name in other implementations
        // TODO: use constant for name
        var collection = this._vectorStore.GetCollection<string, ChatHistoryItem>("MAFChatHistory");
        await collection.EnsureCollectionExistsAsync(cancellationToken);

        var allNewMessages = context.RequestMessages.Concat(context.ResponseMessages ?? []);

        await collection.UpsertAsync(allNewMessages.Select(x => new ChatHistoryItem()
        {
            Key = Guid.NewGuid().ToString(),
            Timestamp = DateTimeOffset.UtcNow,
            SessionId = state.SessionDbKey,
            SerializedMessage = JsonSerializer.Serialize(x),
            MessageText = x.Text
        }), cancellationToken);
    }

    /// <summary>
    /// Represents the per-session state stored in the <see cref="AgentSession.StateBag"/>.
    /// </summary>
    public sealed class State
    {
        public State(string sessionDbKey)
        {
            this.SessionDbKey = sessionDbKey ?? throw new ArgumentNullException(nameof(sessionDbKey));
        }

        public string SessionDbKey { get; }
    }

    /// <summary>
    /// The data structure used to store chat history items in the vector store.
    /// </summary>
    private sealed class ChatHistoryItem
    {
        [VectorStoreKey] public string? Key { get; set; }

        [VectorStoreData] public string? SessionId { get; set; }

        [VectorStoreData] public DateTimeOffset? Timestamp { get; set; }

        [VectorStoreData] public string? SerializedMessage { get; set; }

        [VectorStoreData] public string? MessageText { get; set; }
    }
}