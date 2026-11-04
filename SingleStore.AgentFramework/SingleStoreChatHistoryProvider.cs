using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.VectorData;
using SingleStore.SemanticKernel;
using SingleStoreConnector;

namespace SingleStore.AgentFramework;

/// <summary>
/// Stores an agent's chat history in SingleStore and returns it on later turns.
/// </summary>
public sealed class SingleStoreChatHistoryProvider : ChatHistoryProvider, IDisposable
{
    private readonly ProviderSessionState<State> _sessionState;
    private readonly SingleStoreVectorStore _vectorStore;
    private readonly VectorStoreCollection<string, ChatHistoryItem> _collection;
    private readonly SemaphoreSlim _collectionInitializationLock = new(1, 1);
    private readonly int? _maxMessagesToRetrieve;

    private volatile bool _collectionInitialized;

    /// <summary>
    /// Initializes a new instance of the <see cref="SingleStoreChatHistoryProvider"/> class.
    /// </summary>
    /// <param name="connectionString">The SingleStore connection string.</param>
    /// <param name="stateInitializer">
    /// A delegate that creates the provider state the first time a session has none.
    /// The returned <see cref="State.SessionDbKey"/> identifies the stored conversation and must stay stable across turns.
    /// </param>
    /// <param name="options">Optional configuration options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="connectionString"/> or <paramref name="stateInitializer"/> is <see langword="null"/>.</exception>
    public SingleStoreChatHistoryProvider(
        string connectionString,
        Func<AgentSession?, State> stateInitializer,
        SingleStoreChatHistoryProviderOptions? options = null)
        : base(options?.ProvideOutputMessageFilter, options?.StoreInputRequestMessageFilter, options?.StoreInputResponseMessageFilter)
    {
        if (connectionString == null)
        {
            throw new ArgumentNullException(nameof(connectionString));
        }
        if (stateInitializer == null)
        {
            throw new ArgumentNullException(nameof(stateInitializer));
        }
        
        _sessionState = new ProviderSessionState<State>(
            stateInitializer,
            options?.StateKey ?? nameof(SingleStoreChatHistoryProvider));
        _vectorStore = new SingleStoreVectorStore(Utils.AddConnectionAttributes(connectionString));
        _collection = _vectorStore.GetCollection<string, ChatHistoryItem>(options?.TableName ?? SingleStoreChatHistoryProviderOptions.DefaultTableName);
        _maxMessagesToRetrieve = options?.MaxMessagesToRetrieve;
    }

    /// <inheritdoc />
    public override IReadOnlyList<string> StateKeys => [_sessionState.StateKey];

    /// <inheritdoc />
    protected override async ValueTask<IEnumerable<ChatMessage>> ProvideChatHistoryAsync(InvokingContext context, CancellationToken cancellationToken = default)
    {
        if (_maxMessagesToRetrieve == 0)
        {
            return [];
        }
        
        var state = _sessionState.GetOrInitializeState(context.Session);
        await EnsureCollectionExistsAsync(cancellationToken);

        var records = await _collection
            .GetAsync(
                x => x.SessionId == state.SessionDbKey, 
                _maxMessagesToRetrieve ?? int.MaxValue,
                new() { OrderBy = x => x.Descending(y => y.BatchTimestamp).Descending(y => y.BatchId) },
                cancellationToken)
            .ToListAsync(cancellationToken);

        var messages = records.ConvertAll(x => JsonSerializer.Deserialize<ChatMessage>(x.SerializedMessage!)!);
        messages.Reverse();
        return messages;
    }

    /// <inheritdoc />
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

        if (items.Count == 0)
        {
            return;
        }

        await _collection.UpsertAsync(items, cancellationToken);
    }

    /// <summary>
    /// Deletes all messages in this conversation.
    /// This is an additional utility method beyond the base contract.
    /// </summary>
    /// <param name="session">The agent session to get state from.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of messages deleted.</returns>
    public async Task<int> ClearMessagesAsync(AgentSession? session, CancellationToken cancellationToken = default)
    {
        var state = _sessionState.GetOrInitializeState(session);
        await EnsureCollectionExistsAsync(cancellationToken);

        // TODO: Implement filtered DeleteAsync at the Semantic Kernel layer.
        var metadata = (VectorStoreCollectionMetadata)_collection.GetService(typeof(VectorStoreCollectionMetadata))!;
        var dataSource = (SingleStoreDataSource)_collection.GetService(typeof(SingleStoreDataSource))!;

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText =
            $"DELETE FROM {Utils.QuoteIdentifier(metadata.VectorStoreName!)}.{Utils.QuoteIdentifier(metadata.CollectionName!)} WHERE {Utils.QuoteIdentifier(nameof(ChatHistoryItem.SessionId))} = @sessionId";
        command.Parameters.AddWithValue("@sessionId", state.SessionDbKey);

        return await command.ExecuteNonQueryAsync(cancellationToken);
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
            if (_collectionInitialized)
            {
                return;
            }

            await _collection.EnsureCollectionExistsAsync(cancellationToken);
            _collectionInitialized = true;
        }
        finally
        {
            _collectionInitializationLock.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _collectionInitializationLock.Dispose();
        _collection.Dispose();
        _vectorStore.Dispose();
    }

    /// <summary>
    /// Represents the per-session state of a <see cref="SingleStoreChatHistoryProvider"/> stored in the <see cref="AgentSession.StateBag"/>.
    /// </summary>
    public sealed class State
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="State"/> class.
        /// </summary>
        /// <param name="sessionDbKey">The key that identifies the stored conversation.</param>
        /// <exception cref="ArgumentNullException"><paramref name="sessionDbKey"/> is <see langword="null"/>.</exception>
        public State(string sessionDbKey)
        {
            this.SessionDbKey = sessionDbKey ?? throw new ArgumentNullException(nameof(sessionDbKey));
        }

        /// <summary>
        /// Gets the key that identifies the stored conversation.
        /// </summary>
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
