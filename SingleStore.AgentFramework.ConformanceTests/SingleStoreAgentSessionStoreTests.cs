using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using SingleStoreConnector;

namespace SingleStore.AgentFramework.ConformanceTests;

public sealed class SingleStoreAgentSessionStoreTests : ConformanceTestBase
{
    [Fact]
    public async Task SaveThenGet_RestoresStateAsync()
    {
        AIAgent agent = new ChatClientAgent(new NotInvokedChatClient(), name: "assistant");
        var key = new AgentSessionStoreKey("session-1");
        using var store = new SingleStoreAgentSessionStore(
            ConnectionString,
            "agent",
            new SingleStoreAgentSessionStoreOptions { TableName = "SaveThenGet_RestoresStateAsync" });
        AgentSession session = await agent.CreateSessionAsync();
        session.StateBag.SetValue("marker", "saved");

        await store.SaveSessionAsync(agent, key, session);
        AgentSession? restored = await store.GetSessionAsync(agent, key);

        Assert.NotNull(restored);
        Assert.Equal("saved", restored.StateBag.GetValue<string>("marker"));
    }

    [Fact]
    public async Task SaveSessionAsync_StoresIndexedNamespaceAndUpdatedAtAsync()
    {
        AIAgent agent = new ChatClientAgent(new NotInvokedChatClient(), name: "assistant");
        const string tableName = "SaveSessionAsync_StoresIndexedNamespaceAndUpdatedAtAsync";
        using var store = new SingleStoreAgentSessionStore(
            ConnectionString,
            "agent",
            new SingleStoreAgentSessionStoreOptions { TableName = tableName });
        DateTimeOffset before = DateTimeOffset.UtcNow;

        await store.SaveSessionAsync(agent, new AgentSessionStoreKey("session-1"), await agent.CreateSessionAsync());

        DateTimeOffset after = DateTimeOffset.UtcNow;

        using var connection = new SingleStoreConnection(ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT AgentNamespace, UpdatedAt FROM `{tableName}`";
        using var reader = command.ExecuteReader();
        Assert.True(reader.Read());
        Assert.Equal("agent", reader.GetString(reader.GetOrdinal("AgentNamespace")));
        DateTime updatedAt = reader.GetDateTime(reader.GetOrdinal("UpdatedAt"));
        DateTime updatedAtUtc = updatedAt.Kind == DateTimeKind.Utc ? updatedAt : DateTime.SpecifyKind(updatedAt, DateTimeKind.Utc);
        Assert.InRange(updatedAtUtc, before.UtcDateTime.AddSeconds(-2), after.UtcDateTime.AddSeconds(2));
        Assert.False(reader.Read());
    }

    [Fact]
    public async Task GetSessionAsync_MissingSession_ReturnsNullAsync()
    {
        AIAgent agent = new ChatClientAgent(new NotInvokedChatClient(), name: "assistant");
        using var store = new SingleStoreAgentSessionStore(
            ConnectionString,
            "agent",
            new SingleStoreAgentSessionStoreOptions { TableName = "GetSessionAsync_MissingSession_ReturnsNullAsync" });

        AgentSession? session = await store.GetSessionAsync(agent, new AgentSessionStoreKey("missing"));

        Assert.Null(session);
    }

    [Fact]
    public async Task Partitions_IsolateSessionsAsync()
    {
        AIAgent agent = new ChatClientAgent(new NotInvokedChatClient(), name: "assistant");
        var user1 = new AgentSessionStoreKey("session-1").WithPartition("user", "user-1");
        var user2 = new AgentSessionStoreKey("session-1").WithPartition("user", "user-2");
        using var store = new SingleStoreAgentSessionStore(
            ConnectionString,
            "agent",
            new SingleStoreAgentSessionStoreOptions { TableName = "Partitions_IsolateSessionsAsync" });
        AgentSession session = await agent.CreateSessionAsync();
        session.StateBag.SetValue("marker", "user-1");
        await store.SaveSessionAsync(agent, user1, session);

        AgentSession? matching = await store.GetSessionAsync(agent, user1);
        AgentSession? other = await store.GetSessionAsync(agent, user2);

        Assert.NotNull(matching);
        Assert.Equal("user-1", matching.StateBag.GetValue<string>("marker"));
        Assert.Null(other);
    }

    [Fact]
    public async Task AgentNamespaces_IsolateSessionsAsync()
    {
        AIAgent agent = new ChatClientAgent(new NotInvokedChatClient(), name: "assistant");
        var key = new AgentSessionStoreKey("session-1");
        using var first = new SingleStoreAgentSessionStore(
            ConnectionString,
            "agent-a",
            new SingleStoreAgentSessionStoreOptions { TableName = "AgentNamespaces_IsolateSessionsAsync" });
        using var second = new SingleStoreAgentSessionStore(
            ConnectionString,
            "agent-b",
            new SingleStoreAgentSessionStoreOptions { TableName = "AgentNamespaces_IsolateSessionsAsync" });
        AgentSession session = await agent.CreateSessionAsync();
        session.StateBag.SetValue("marker", "agent-a");
        await first.SaveSessionAsync(agent, key, session);

        AgentSession? matching = await first.GetSessionAsync(agent, key);
        AgentSession? other = await second.GetSessionAsync(agent, key);

        Assert.NotNull(matching);
        Assert.Equal("agent-a", matching.StateBag.GetValue<string>("marker"));
        Assert.Null(other);
    }

    [Fact]
    public async Task SaveSessionAsync_OverwritesExistingSessionAsync()
    {
        AIAgent agent = new ChatClientAgent(new NotInvokedChatClient(), name: "assistant");
        var key = new AgentSessionStoreKey("session-1");
        using var store = new SingleStoreAgentSessionStore(
            ConnectionString,
            "agent",
            new SingleStoreAgentSessionStoreOptions { TableName = "SaveSessionAsync_OverwritesExistingSessionAsync" });
        AgentSession session = await agent.CreateSessionAsync();
        session.StateBag.SetValue("marker", "first");
        await store.SaveSessionAsync(agent, key, session);
        session.StateBag.SetValue("marker", "second");
        await store.SaveSessionAsync(agent, key, session);

        AgentSession? restored = await store.GetSessionAsync(agent, key);

        Assert.NotNull(restored);
        Assert.Equal("second", restored.StateBag.GetValue<string>("marker"));
    }

    [Fact]
    public async Task DeleteSessionAsync_RemovesOnlyTheTargetSessionAsync()
    {
        AIAgent agent = new ChatClientAgent(new NotInvokedChatClient(), name: "assistant");
        var key = new AgentSessionStoreKey("session-1");
        var otherKey = new AgentSessionStoreKey("session-2");
        using var store = new SingleStoreAgentSessionStore(
            ConnectionString,
            "agent",
            new SingleStoreAgentSessionStoreOptions { TableName = "DeleteSessionAsync_RemovesOnlyTheTargetSessionAsync" });
        await store.SaveSessionAsync(agent, key, await agent.CreateSessionAsync());
        await store.SaveSessionAsync(agent, otherKey, await agent.CreateSessionAsync());

        await store.DeleteSessionAsync(agent, key);

        Assert.Null(await store.GetSessionAsync(agent, key));
        Assert.NotNull(await store.GetSessionAsync(agent, otherKey));
    }

    [Fact]
    public async Task DeleteSessionAsync_MissingSession_DoesNotThrowAsync()
    {
        AIAgent agent = new ChatClientAgent(new NotInvokedChatClient(), name: "assistant");
        using var store = new SingleStoreAgentSessionStore(
            ConnectionString,
            "agent",
            new SingleStoreAgentSessionStoreOptions { TableName = "DeleteSessionAsync_MissingSession_DoesNotThrowAsync" });

        await store.DeleteSessionAsync(agent, new AgentSessionStoreKey("missing"));
    }

    [Fact]
    public async Task NewStore_SameNamespace_ResumesSessionAsync()
    {
        AIAgent agent = new ChatClientAgent(new NotInvokedChatClient(), name: "assistant");
        var key = new AgentSessionStoreKey("session-1");
        AgentSession session = await agent.CreateSessionAsync();
        session.StateBag.SetValue("marker", "saved");
        using (var store = new SingleStoreAgentSessionStore(
            ConnectionString,
            "agent",
            new SingleStoreAgentSessionStoreOptions { TableName = "NewStore_SameNamespace_ResumesSessionAsync" }))
        {
            await store.SaveSessionAsync(agent, key, session);
        }

        using var resumed = new SingleStoreAgentSessionStore(
            ConnectionString,
            "agent",
            new SingleStoreAgentSessionStoreOptions { TableName = "NewStore_SameNamespace_ResumesSessionAsync" });
        AgentSession? restored = await resumed.GetSessionAsync(agent, key);

        Assert.NotNull(restored);
        Assert.Equal("saved", restored.StateBag.GetValue<string>("marker"));
    }

    [Fact]
    public async Task TableName_UsesTheConfiguredTableAsync()
    {
        AIAgent agent = new ChatClientAgent(new NotInvokedChatClient(), name: "assistant");
        var key = new AgentSessionStoreKey("session-1");
        using var custom = new SingleStoreAgentSessionStore(
            ConnectionString,
            "agent",
            new SingleStoreAgentSessionStoreOptions { TableName = "TableName_UsesTheConfiguredTableAsync" });
        using var other = new SingleStoreAgentSessionStore(
            ConnectionString,
            "agent",
            new SingleStoreAgentSessionStoreOptions { TableName = "TableName_UsesTheConfiguredTableAsync_Other" });
        AgentSession session = await agent.CreateSessionAsync();
        session.StateBag.SetValue("marker", "custom-table");
        await custom.SaveSessionAsync(agent, key, session);

        AgentSession? fromCustom = await custom.GetSessionAsync(agent, key);
        AgentSession? fromOther = await other.GetSessionAsync(agent, key);

        Assert.NotNull(fromCustom);
        Assert.Equal("custom-table", fromCustom.StateBag.GetValue<string>("marker"));
        Assert.Null(fromOther);
    }

    private sealed class NotInvokedChatClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
