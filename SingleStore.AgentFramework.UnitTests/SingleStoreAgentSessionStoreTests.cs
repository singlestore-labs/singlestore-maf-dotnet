using Microsoft.Agents.AI;
using Moq;

namespace SingleStore.AgentFramework.UnitTests;

public sealed class SingleStoreAgentSessionStoreTests
{
    private const string ConnectionString = "Host=localhost;Database=testdb;";

    [Fact]
    public void Constructor_NullConnectionString_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => new SingleStoreAgentSessionStore(null!, "agent", null));

        Assert.Equal("connectionString", exception.ParamName);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_MissingAgentNamespace_Throws(string? agentNamespace)
    {
        var exception = Assert.Throws<ArgumentException>(() => new SingleStoreAgentSessionStore(ConnectionString, agentNamespace!, null));

        Assert.Equal("agentNamespace", exception.ParamName);
        Assert.StartsWith("The agent namespace cannot be empty or whitespace.", exception.Message);
    }

    [Fact]
    public void Options_TableName_DefaultsToMafAgentSession()
    {
        var options = new SingleStoreAgentSessionStoreOptions();

        Assert.Equal("MAFAgentSession", options.TableName);
    }

    [Fact]
    public async Task SaveSessionAsync_NullAgent_ThrowsAsync()
    {
        using var store = new SingleStoreAgentSessionStore(ConnectionString, "agent", null);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            store.SaveSessionAsync(null!, new AgentSessionStoreKey("session"), new TestAgentSession()).AsTask());

        Assert.Equal("agent", exception.ParamName);
    }

    [Fact]
    public async Task SaveSessionAsync_NullKey_ThrowsAsync()
    {
        using var store = new SingleStoreAgentSessionStore(ConnectionString, "agent", null);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            store.SaveSessionAsync(new Mock<AIAgent>().Object, null!, new TestAgentSession()).AsTask());

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public async Task SaveSessionAsync_NullSession_ThrowsAsync()
    {
        using var store = new SingleStoreAgentSessionStore(ConnectionString, "agent", null);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            store.SaveSessionAsync(new Mock<AIAgent>().Object, new AgentSessionStoreKey("session"), null!).AsTask());

        Assert.Equal("session", exception.ParamName);
    }

    [Fact]
    public async Task GetSessionAsync_NullAgent_ThrowsAsync()
    {
        using var store = new SingleStoreAgentSessionStore(ConnectionString, "agent", null);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            store.GetSessionAsync(null!, new AgentSessionStoreKey("session")).AsTask());

        Assert.Equal("agent", exception.ParamName);
    }

    [Fact]
    public async Task GetSessionAsync_NullKey_ThrowsAsync()
    {
        using var store = new SingleStoreAgentSessionStore(ConnectionString, "agent", null);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            store.GetSessionAsync(new Mock<AIAgent>().Object, null!).AsTask());

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public async Task DeleteSessionAsync_NullAgent_ThrowsAsync()
    {
        using var store = new SingleStoreAgentSessionStore(ConnectionString, "agent", null);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            store.DeleteSessionAsync(null!, new AgentSessionStoreKey("session")).AsTask());

        Assert.Equal("agent", exception.ParamName);
    }

    [Fact]
    public async Task DeleteSessionAsync_NullKey_ThrowsAsync()
    {
        using var store = new SingleStoreAgentSessionStore(ConnectionString, "agent", null);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            store.DeleteSessionAsync(new Mock<AIAgent>().Object, null!).AsTask());

        Assert.Equal("key", exception.ParamName);
    }

    private sealed class TestAgentSession : AgentSession;
}
