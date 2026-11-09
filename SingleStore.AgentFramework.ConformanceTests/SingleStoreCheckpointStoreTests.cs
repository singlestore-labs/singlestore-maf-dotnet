using System.Text.Json;
using Microsoft.Agents.AI.Workflows;

namespace SingleStore.AgentFramework.ConformanceTests;

public sealed class SingleStoreCheckpointStoreTests : ConformanceTestBase
{
    private static JsonElement Value(string marker) => JsonSerializer.SerializeToElement(new { marker });

    [Fact]
    public async Task CreateThenRetrieve_RestoresValueAsync()
    {
        using var store = new SingleStoreCheckpointStore(
            ConnectionString,
            new SingleStoreCheckpointStoreOptions { TableName = "CreateThenRetrieve_RestoresValueAsync" });

        CheckpointInfo created = await store.CreateCheckpointAsync("session-1", Value("saved"));
        JsonElement restored = await store.RetrieveCheckpointAsync("session-1", created);

        Assert.Equal("session-1", created.SessionId);
        Assert.False(string.IsNullOrWhiteSpace(created.CheckpointId));
        Assert.Equal("saved", restored.GetProperty("marker").GetString());
    }

    [Fact]
    public async Task RetrieveCheckpointAsync_MissingCheckpoint_ThrowsAsync()
    {
        using var store = new SingleStoreCheckpointStore(
            ConnectionString,
            new SingleStoreCheckpointStoreOptions { TableName = "RetrieveCheckpointAsync_MissingCheckpoint_ThrowsAsync" });

        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            store.RetrieveCheckpointAsync("session-1", new CheckpointInfo("session-1", "missing")).AsTask());
    }

    [Fact]
    public async Task RetrieveIndexAsync_ReturnsCheckpointsInCreateOrderAsync()
    {
        using var store = new SingleStoreCheckpointStore(
            ConnectionString,
            new SingleStoreCheckpointStoreOptions { TableName = "RetrieveIndexAsync_ReturnsCheckpointsInCreateOrderAsync" });
        var expected = new List<string>(20);
        for (int i = 0; i < 20; i++)
        {
            CheckpointInfo created = await store.CreateCheckpointAsync("session-1", Value($"step-{i}"));
            expected.Add(created.CheckpointId);
        }

        await store.CreateCheckpointAsync("session-2", Value("other"));

        CheckpointInfo[] index = (await store.RetrieveIndexAsync("session-1")).ToArray();

        Assert.Equal(expected, index.Select(item => item.CheckpointId));
        Assert.All(index, item => Assert.Equal("session-1", item.SessionId));
    }

    [Fact]
    public async Task RetrieveIndexAsync_MissingSession_ReturnsEmptyAsync()
    {
        using var store = new SingleStoreCheckpointStore(
            ConnectionString,
            new SingleStoreCheckpointStoreOptions { TableName = "RetrieveIndexAsync_MissingSession_ReturnsEmptyAsync" });

        CheckpointInfo[] index = (await store.RetrieveIndexAsync("missing")).ToArray();

        Assert.Empty(index);
    }

    [Fact]
    public async Task RetrieveIndexAsync_WithParent_ReturnsOnlyChildrenAsync()
    {
        using var store = new SingleStoreCheckpointStore(
            ConnectionString,
            new SingleStoreCheckpointStoreOptions { TableName = "RetrieveIndexAsync_WithParent_ReturnsOnlyChildrenAsync" });
        CheckpointInfo root = await store.CreateCheckpointAsync("session-1", Value("root"));
        CheckpointInfo child = await store.CreateCheckpointAsync("session-1", Value("child"), root);
        await store.CreateCheckpointAsync("session-1", Value("other"));

        CheckpointInfo[] index = (await store.RetrieveIndexAsync("session-1", root)).ToArray();

        Assert.Equal([child.CheckpointId], index.Select(item => item.CheckpointId));
    }
}
