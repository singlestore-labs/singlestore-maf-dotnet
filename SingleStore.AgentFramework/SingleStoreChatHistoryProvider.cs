using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.VectorData;
using SingleStore.SemanticKernel;

namespace SingleStore.AgentFramework;

public sealed class SingleStoreChatHistoryProvider : ChatHistoryProvider, IDisposable
{
    private readonly ProviderSessionState<State> _sessionState;
    private readonly SingleStoreVectorStore _vectorStore;
    private readonly VectorStoreCollection<string, ChatHistoryItem> _collection;
    private readonly SemaphoreSlim _collectionInitializationLock = new(1, 1);

    private int? _maxMessagesToRetrieve;
    private volatile bool _collectionInitialized;

    /// <summary>
    /// Gets or sets the maximum number of messages to retrieve from the provider.
    /// This helps prevent exceeding LLM context windows in long conversations.
    /// Default is null (no limit). When set, only the most recent messages are returned.
    /// </summary>
    public int? MaxMessagesToRetrieve
    {
        get => _maxMessagesToRetrieve;
        set
        {
            if (value < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), $"{nameof(MaxMessagesToRetrieve)} must be greater than or equal to 0.");
            }

            _maxMessagesToRetrieve = value;
        }
    }

    public SingleStoreChatHistoryProvider(
        string connectionString,
        Func<AgentSession?, State>? stateInitializer = null,
        string? stateKey = null)
    {
        if (connectionString == null)
        {
            throw new ArgumentNullException(nameof(connectionString));
        }
        
        _sessionState = new ProviderSessionState<State>(
            stateInitializer ?? (_ => new State(Guid.NewGuid().ToString("N"))),
            stateKey ?? nameof(SingleStoreChatHistoryProvider));
        _vectorStore = new SingleStoreVectorStore(Utils.AddConnectionAttributes(connectionString));
        _collection = _vectorStore.GetCollection<string, ChatHistoryItem>("MAFChatHistory");
    }

    /// <inheritdoc />
    public override IReadOnlyList<string> StateKeys => [_sessionState.StateKey];

    protected override async ValueTask<IEnumerable<ChatMessage>> ProvideChatHistoryAsync(InvokingContext context, CancellationToken cancellationToken = default)
    {
        if (MaxMessagesToRetrieve == 0)
        {
            return [];
        }
        
        var state = _sessionState.GetOrInitializeState(context.Session);
        await EnsureCollectionExistsAsync(cancellationToken);

        var records = await _collection
            .GetAsync(
                x => x.SessionId == state.SessionDbKey, 
                MaxMessagesToRetrieve ?? int.MaxValue,
                new() { OrderBy = x => x.Descending(y => y.BatchTimestamp).Descending(y => y.BatchId) },
                cancellationToken)
            .ToListAsync(cancellationToken);

        var messages = records.ConvertAll(x => JsonSerializer.Deserialize<ChatMessage>(x.SerializedMessage!)!);
        messages.Reverse();
        return messages;
    }

    protected override async ValueTask StoreChatHistoryAsync(InvokedContext context, CancellationToken cancellationToken = default)
    {
        var state = _sessionState.GetOrInitializeState(context.Session);

        await EnsureCollectionExistsAsync(cancellationToken);

        var allNewMessages = context.RequestMessages.Concat(context.ResponseMessages ?? []);

        int batchId = 0;
        DateTimeOffset? batchTimestamp = DateTimeOffset.UtcNow;
        var items = allNewMessages.Select(x => new ChatHistoryItem
        {
            Key = Guid.NewGuid().ToString(),
            BatchTimestamp = batchTimestamp,
            BatchId = batchId++,
            SessionId = state.SessionDbKey,
            SerializedMessage = JsonSerializer.Serialize(x)
        }).ToList();
        await _collection.UpsertAsync(items, cancellationToken);
    }

    private async Task EnsureCollectionExistsAsync(CancellationToken cancellationToken)
    {
        if (_collectionInitialized)
        {
            return;
        }

        await _collectionInitializationLock.WaitAsync(cancellationToken);
        try
        {
            await _collection.EnsureCollectionExistsAsync(cancellationToken);
            _collectionInitialized = true;
        }
        finally
        {
            _collectionInitializationLock.Release();
        }
    }

    public void Dispose()
    {
        _collectionInitializationLock.Dispose();
        _collection.Dispose();
        _vectorStore.Dispose();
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

        [VectorStoreData(IsIndexed = true)] public string? SessionId { get; set; }

        [VectorStoreData(IsIndexed = true)] public DateTimeOffset? BatchTimestamp { get; set; }

        [VectorStoreData(IsIndexed = true)] public int? BatchId { get; set; }

        [VectorStoreData] public string? SerializedMessage { get; set; }
    }
}
