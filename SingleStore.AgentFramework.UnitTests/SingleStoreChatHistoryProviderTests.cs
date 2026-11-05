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
        var exception = Assert.Throws<ArgumentNullException>(() =>
            new SingleStoreChatHistoryProvider(null!, _ => new SingleStoreChatHistoryProvider.State("session")));

        Assert.Equal("connectionString", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullStateInitializer_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => new SingleStoreChatHistoryProvider(ConnectionString, null!));

        Assert.Equal("stateInitializer", exception.ParamName);
    }

    [Fact]
    public void StateKeys_ReturnsProviderName()
    {
        using var provider = CreateProvider();

        var key = Assert.Single(provider.StateKeys);

        Assert.Equal(nameof(SingleStoreChatHistoryProvider), key);
    }

    [Fact]
    public void StateKeys_WithCustomKey_ReturnsCustomKey()
    {
        using var provider = CreateProvider(new SingleStoreChatHistoryProviderOptions { StateKey = "custom_key" });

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
    public void MaxMessagesToRetrieve_NegativeValue_Throws()
    {
        var options = new SingleStoreChatHistoryProviderOptions();

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => options.MaxMessagesToRetrieve = -1);

        Assert.Equal("value", exception.ParamName);
    }

    [Fact]
    public async Task InvokingAsync_ZeroMaxMessagesToRetrieve_ReturnsRequestMessagesAsync()
    {
        using var provider = CreateProvider(new SingleStoreChatHistoryProviderOptions { MaxMessagesToRetrieve = 0 });
        var request = new ChatMessage(ChatRole.User, "hello");

        var messages = await provider.InvokingAsync(CreateInvokingContext([request]));

        var message = Assert.Single(messages);
        Assert.Equal("hello", message.Text);
    }

    private static SingleStoreChatHistoryProvider CreateProvider(SingleStoreChatHistoryProviderOptions? options = null) =>
        new(ConnectionString, _ => new SingleStoreChatHistoryProvider.State("session"), options);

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
