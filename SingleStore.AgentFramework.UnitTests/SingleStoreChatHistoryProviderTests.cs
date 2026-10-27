using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Moq;

namespace SingleStore.AgentFramework.UnitTests;

public sealed class SingleStoreChatHistoryProviderTests
{
    private const string ConnectionString = "Host=localhost;Database=testdb;";

    [Fact]
    public void Constructor_NullConnectionString_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => new SingleStoreChatHistoryProvider(null!));

        Assert.Equal("connectionString", exception.ParamName);
    }
    
    [Fact]
    public void StateKeys_ReturnsProviderName()
    {
        using var provider = new SingleStoreChatHistoryProvider(ConnectionString);

        var key = Assert.Single(provider.StateKeys);

        Assert.Equal(nameof(SingleStoreChatHistoryProvider), key);
    }

    [Fact]
    public void StateKeys_WithCustomKey_ReturnsCustomKey()
    {
        using var provider = new SingleStoreChatHistoryProvider(ConnectionString, stateKey: "custom_key");

        var key = Assert.Single(provider.StateKeys);

        Assert.Equal("custom_key", key);
    }

    [Fact]
    public void State_NullSessionDbKey_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => new SingleStoreChatHistoryProvider.State(null!));

        Assert.Equal("sessionDbKey", exception.ParamName);
    }

    [Fact]
    public async Task InvokingAsync_NegativeMaxMessagesToRetrieve_ThrowsAsync()
    {
        using var provider = new SingleStoreChatHistoryProvider(ConnectionString);
        provider.MaxMessagesToRetrieve = -1;

        var exception = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => provider.InvokingAsync(CreateInvokingContext()).AsTask());

        Assert.Equal("MaxMessagesToRetrieve", exception.ParamName);
    }

    [Fact]
    public async Task InvokingAsync_ZeroMaxMessagesToRetrieve_ReturnsRequestMessagesAsync()
    {
        using var provider = new SingleStoreChatHistoryProvider("Host=invalid;Database=testdb;");
        provider.MaxMessagesToRetrieve = 0;
        var request = new ChatMessage(ChatRole.User, "hello");

        var messages = await provider.InvokingAsync(CreateInvokingContext([request]));

        var message = Assert.Single(messages);
        Assert.Equal("hello", message.Text);
    }

    private static ChatHistoryProvider.InvokingContext CreateInvokingContext(IEnumerable<ChatMessage>? requestMessages = null)
    {
        return new ChatHistoryProvider.InvokingContext(
            new Mock<AIAgent>().Object,
            new TestAgentSession(),
            requestMessages ?? [new ChatMessage(ChatRole.User, "test")]);
    }

    private sealed class TestAgentSession : AgentSession
    {
    }
}
