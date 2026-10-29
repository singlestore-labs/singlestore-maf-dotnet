
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Agents.AI.Workflows.Checkpointing;
using Microsoft.Extensions.VectorData;
using SingleStore.SemanticKernel;

namespace SingleStore.AgentFramework;

public sealed class SingleStoreCheckpointStore : JsonCheckpointStore
{
    private readonly SingleStoreVectorStore _vectorStore;

    public SingleStoreCheckpointStore(SingleStoreVectorStore vectorStore)
    {
        _vectorStore = vectorStore;
    }
    
    /// <inheritdoc />
    public override async ValueTask<CheckpointInfo> CreateCheckpointAsync(string sessionId, JsonElement value, CheckpointInfo? parent = null)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            throw new ArgumentException("Cannot be null or whitespace", nameof(sessionId));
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
            Timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        };
        
        // TODO: check name in other implementations
        // TODO: move to constructor?
        var collection = this._vectorStore.GetCollection<string, CheckpointStoreItem>("MAFCheckpoint");
        await collection.EnsureCollectionExistsAsync();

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

        // TODO: check name in other implementations
        // TODO: move to constructor?
        var collection = this._vectorStore.GetCollection<string, CheckpointStoreItem>("MAFCheckpoint");
        await collection.EnsureCollectionExistsAsync();
        
        var checkpoint = await collection.GetAsync(id).ConfigureAwait(false);
        if (checkpoint == null)
        {
            throw new InvalidOperationException($"Checkpoint with ID '{key.CheckpointId}' for session '{sessionId}' not found.");
        }

        using var document = JsonDocument.Parse(checkpoint.Value.ToString());
        return document.RootElement.Clone();
    }

    /// <inheritdoc />
    public override async ValueTask<IEnumerable<CheckpointInfo>> RetrieveIndexAsync(string sessionId, CheckpointInfo? withParent = null)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            throw new ArgumentException("Cannot be null or whitespace", nameof(sessionId));
        }

        // TODO: check name in other implementations
        // TODO: move to constructor?
        var collection = this._vectorStore.GetCollection<string, CheckpointStoreItem>("MAFCheckpoint");
        await collection.EnsureCollectionExistsAsync();

        if (withParent is null)
        {
            var items = await collection
                .GetAsync(
                    checkpoint => checkpoint.SessionId == sessionId,
                    // TODO: check limit
                    1_000_000,
                    new() { OrderBy = static checkpoint => checkpoint.Ascending(item => item.Timestamp) })
                .ToListAsync()
                .ConfigureAwait(false);

            return items.Select(item => new CheckpointInfo(item.SessionId, item.CheckpointId));
        }
        else
        {
            var items = await collection
                .GetAsync(
                    checkpoint => checkpoint.SessionId == sessionId && checkpoint.ParentCheckpointId == withParent.CheckpointId,
                    // TODO: check limit
                    1_000_000,
                    new() { OrderBy = static checkpoint => checkpoint.Ascending(item => item.Timestamp) })
                .ToListAsync()
                .ConfigureAwait(false);

            return items.Select(item => new CheckpointInfo(item.SessionId, item.CheckpointId));
        }
    }

    /// <summary>Represents a checkpoint stored in SingleStore.</summary>
    /// TODO: remove id and make PK with two columns, add indexes
    private sealed class CheckpointStoreItem
    {
        [VectorStoreKey] public string? Id { get; set; }

        [VectorStoreData] public string? SessionId { get; set; }

        [VectorStoreData] public string? CheckpointId { get; set; }

        [VectorStoreData] public string? Value { get; set; }

        [VectorStoreData] public string? ParentCheckpointId { get; set; }

        [VectorStoreData] public long Timestamp { get; set; }
    }
}