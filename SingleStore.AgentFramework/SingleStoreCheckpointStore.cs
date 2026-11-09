
using System.Linq.Expressions;
using System.Text.Json;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Agents.AI.Workflows.Checkpointing;
using Microsoft.Extensions.VectorData;

namespace SingleStore.AgentFramework;

/// <summary>
/// Stores workflow checkpoints in SingleStore so a later run can resume from one.
/// </summary>
public sealed class SingleStoreCheckpointStore : JsonCheckpointStore, IDisposable
{
    private static readonly object TimestampLock = new();
    private static DateTimeOffset _lastTimestamp = DateTimeOffset.MinValue;

    private readonly SingleStoreTable<CheckpointStoreItem> _table;

    /// <summary>
    /// Initializes a new instance of the <see cref="SingleStoreCheckpointStore"/> class.
    /// </summary>
    /// <param name="connectionString">The SingleStore connection string.</param>
    /// <param name="options">Optional configuration options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="connectionString"/> is <see langword="null"/>.</exception>
    public SingleStoreCheckpointStore(string connectionString, SingleStoreCheckpointStoreOptions? options)
    {
        if (connectionString == null)
        {
            throw new ArgumentNullException(nameof(connectionString));
        }

        _table = new SingleStoreTable<CheckpointStoreItem>(connectionString, options?.TableName ?? SingleStoreCheckpointStoreOptions.DefaultTableName);
    }
    
    /// <inheritdoc />
    public override async ValueTask<CheckpointInfo> CreateCheckpointAsync(string sessionId, JsonElement value, CheckpointInfo? parent = null)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            throw new ArgumentException("Cannot be null or whitespace", nameof(sessionId));
        }

        if (parent is not null && parent.SessionId != sessionId)
        {
            throw new ArgumentException("The parent checkpoint must belong to the same session.", nameof(parent));
        }

        var checkpointId = Guid.NewGuid().ToString("N");
        var checkpointInfo = new CheckpointInfo(sessionId, checkpointId);

        var checkpoint = new CheckpointStoreItem
        {
            Id = $"{sessionId}_{checkpointId}",
            SessionId = sessionId,
            CheckpointId = checkpointId,
            Value = value.GetRawText(),
            ParentCheckpointId = parent?.CheckpointId,
            Timestamp = GetNextTimestamp()
        };
        
        var collection = await _table.GetCollectionAsync().ConfigureAwait(false);
        await collection.UpsertAsync(checkpoint).ConfigureAwait(false);
        return checkpointInfo;
    }

    /// <inheritdoc />
    public override async ValueTask<JsonElement> RetrieveCheckpointAsync(string sessionId, CheckpointInfo key)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            throw new ArgumentException("Cannot be null or whitespace", nameof(sessionId));
        }

        if (key is null)
        {
            throw new ArgumentNullException(nameof(key));
        }

        var id = $"{sessionId}_{key.CheckpointId}";

        var collection = await _table.GetCollectionAsync().ConfigureAwait(false);
        var checkpoint = await collection.GetAsync(id).ConfigureAwait(false);
        if (checkpoint == null)
        {
            throw new KeyNotFoundException($"Checkpoint with ID '{key.CheckpointId}' for session '{sessionId}' not found.");
        }

        using var document = JsonDocument.Parse(checkpoint.Value);
        return document.RootElement.Clone();
    }

    /// <inheritdoc />
    public override async ValueTask<IEnumerable<CheckpointInfo>> RetrieveIndexAsync(string sessionId, CheckpointInfo? withParent = null)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            throw new ArgumentException("Cannot be null or whitespace", nameof(sessionId));
        }

        var collection = await _table.GetCollectionAsync().ConfigureAwait(false);

        var parentId = withParent?.CheckpointId;
        Expression<Func<CheckpointStoreItem, bool>> filter = withParent is null ? 
            checkpoint => checkpoint.SessionId == sessionId :
            checkpoint => checkpoint.SessionId == sessionId && checkpoint.ParentCheckpointId == parentId;
        
        return await collection
            .GetAsync(
                filter,
                int.MaxValue,
                new() { OrderBy = static checkpoint => checkpoint.Ascending(item => item.Timestamp) })
            .Select(item => new CheckpointInfo(item.SessionId, item.CheckpointId))
            .ToListAsync()
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _table.Dispose();
    }

    // The column is datetime(6), so two checkpoints must differ by at least one microsecond (10 ticks) to keep their order.
    private static DateTimeOffset GetNextTimestamp()
    {
        lock (TimestampLock)
        {
            var earliest = _lastTimestamp.AddTicks(10);
            var now = DateTimeOffset.UtcNow;
            _lastTimestamp = now > earliest ? now : earliest;
            return _lastTimestamp;
        }
    }

    /// <summary>Represents a checkpoint stored in SingleStore.</summary>
    private sealed class CheckpointStoreItem
    {
        [VectorStoreKey] public string Id { get; set; } = string.Empty;

        [VectorStoreData(IsIndexed = true)] public string SessionId { get; set; } = string.Empty;

        [VectorStoreData] public string CheckpointId { get; set; } = string.Empty;

        [VectorStoreData] public string Value { get; set; } = string.Empty;

        [VectorStoreData(IsIndexed = true)] public string? ParentCheckpointId { get; set; }

        [VectorStoreData(IsIndexed = true)] public DateTimeOffset Timestamp { get; set; }
    }
}
