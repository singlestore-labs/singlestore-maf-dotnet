using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Moq;

namespace SingleStore.AgentFramework.ConformanceTests;

public sealed class SingleStoreChatHistoryProviderTests : ConformanceTestBase
{
    private static readonly AIAgent Agent = new Mock<AIAgent>().Object;

    [Fact]
    public async Task StoreThenProvide_ReturnsMessagesInChronologicalOrder()
    {
        var session = new TestSession();
        using var provider = new SingleStoreChatHistoryProvider(ConnectionString);

        await provider.InvokedAsync(new ChatHistoryProvider.InvokedContext(
            Agent,
            session,
            [new ChatMessage(ChatRole.User, "My name is Alice")],
            [new ChatMessage(ChatRole.Assistant, "Hello Alice")]));
        await provider.InvokedAsync(new ChatHistoryProvider.InvokedContext(
            Agent,
            session,
            [new ChatMessage(ChatRole.User, "What is my name?")],
            [new ChatMessage(ChatRole.Assistant, "Your name is Alice")]));

        var messages = (await provider.InvokingAsync(new ChatHistoryProvider.InvokingContext(Agent, session, []))).ToList();

        Assert.Equal([ChatRole.User, ChatRole.Assistant, ChatRole.User, ChatRole.Assistant], messages.Select(message => message.Role));
        Assert.Equal(["My name is Alice", "Hello Alice", "What is my name?", "Your name is Alice"], messages.Select(message => message.Text));
    }

    [Fact]
    public async Task SeparateSessions_DoNotShareHistory()
    {
        var sessionA = new TestSession();
        var sessionB = new TestSession();
        using var provider = new SingleStoreChatHistoryProvider(ConnectionString);

        await provider.InvokedAsync(new ChatHistoryProvider.InvokedContext(
            Agent,
            sessionA,
            [new ChatMessage(ChatRole.User, "only-a")],
            [new ChatMessage(ChatRole.Assistant, "reply-a")]));
        await provider.InvokedAsync(new ChatHistoryProvider.InvokedContext(
            Agent,
            sessionB,
            [new ChatMessage(ChatRole.User, "only-b")],
            [new ChatMessage(ChatRole.Assistant, "reply-b")]));

        var messagesA = (await provider.InvokingAsync(new ChatHistoryProvider.InvokingContext(Agent, sessionA, []))).ToList();
        var messagesB = (await provider.InvokingAsync(new ChatHistoryProvider.InvokingContext(Agent, sessionB, []))).ToList();

        Assert.Equal([ChatRole.User, ChatRole.Assistant], messagesA.Select(message => message.Role));
        Assert.Equal(["only-a", "reply-a"], messagesA.Select(message => message.Text));
        Assert.Equal([ChatRole.User, ChatRole.Assistant], messagesB.Select(message => message.Role));
        Assert.Equal(["only-b", "reply-b"], messagesB.Select(message => message.Text));
    }

    [Fact]
    public async Task MaxMessagesToRetrieve_ReturnsNewestMessagesInChronologicalOrder()
    {
        var session = new TestSession();
        using var provider = new SingleStoreChatHistoryProvider(ConnectionString);
        provider.MaxMessagesToRetrieve = 2;

        await provider.InvokedAsync(new ChatHistoryProvider.InvokedContext(
            Agent,
            session,
            [
                new ChatMessage(ChatRole.User, "first"),
                new ChatMessage(ChatRole.Assistant, "second"),
                new ChatMessage(ChatRole.User, "third"),
                new ChatMessage(ChatRole.Assistant, "fourth"),
            ],
            []));

        var messages = (await provider.InvokingAsync(new ChatHistoryProvider.InvokingContext(Agent, session, []))).ToList();

        Assert.Equal([ChatRole.User, ChatRole.Assistant], messages.Select(message => message.Role));
        Assert.Equal(["third", "fourth"], messages.Select(message => message.Text));
    }

    private sealed class TestSession : AgentSession
    {
    }
}
