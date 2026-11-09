using System.Text.Json;
using Microsoft.Agents.AI.Workflows;

namespace SingleStore.AgentFramework.UnitTests;

public sealed class SingleStoreCheckpointStoreTests
{
    private const string ConnectionString = "Host=localhost;Database=testdb;";

    [Fact]
    public void Constructor_NullConnectionString_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
        {
            using var store = new SingleStoreCheckpointStore(null!, null);
        });

        Assert.Equal("connectionString", exception.ParamName);
    }

    [Fact]
    public void Options_TableName_DefaultsToMafCheckpoint()
    {
        var options = new SingleStoreCheckpointStoreOptions();

        Assert.Equal("MAFCheckpoint", options.TableName);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task CreateCheckpointAsync_MissingSessionId_ThrowsAsync(string? sessionId)
    {
        using var store = new SingleStoreCheckpointStore(ConnectionString, null);

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            store.CreateCheckpointAsync(sessionId!, JsonSerializer.SerializeToElement(new { marker = "saved" })).AsTask());

        Assert.Equal("sessionId", exception.ParamName);
    }

    [Fact]
    public async Task CreateCheckpointAsync_ParentFromAnotherSession_ThrowsAsync()
    {
        using var store = new SingleStoreCheckpointStore(ConnectionString, null);
        var parent = new CheckpointInfo("other-session", "parent-checkpoint");

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            store.CreateCheckpointAsync("session", JsonSerializer.SerializeToElement(new { marker = "saved" }), parent).AsTask());

        Assert.Equal("parent", exception.ParamName);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task RetrieveCheckpointAsync_MissingSessionId_ThrowsAsync(string? sessionId)
    {
        using var store = new SingleStoreCheckpointStore(ConnectionString, null);

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            store.RetrieveCheckpointAsync(sessionId!, new CheckpointInfo("session", "checkpoint")).AsTask());

        Assert.Equal("sessionId", exception.ParamName);
    }

    [Fact]
    public async Task RetrieveCheckpointAsync_NullKey_ThrowsAsync()
    {
        using var store = new SingleStoreCheckpointStore(ConnectionString, null);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            store.RetrieveCheckpointAsync("session", null!).AsTask());

        Assert.Equal("key", exception.ParamName);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task RetrieveIndexAsync_MissingSessionId_ThrowsAsync(string? sessionId)
    {
        using var store = new SingleStoreCheckpointStore(ConnectionString, null);

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            store.RetrieveIndexAsync(sessionId!).AsTask());

        Assert.Equal("sessionId", exception.ParamName);
    }
}
