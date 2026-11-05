using System.Text.Json;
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
        using var provider = CreateProvider();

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
        using var provider = CreateProvider();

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
        using var provider = CreateProvider(new SingleStoreChatHistoryProviderOptions { MaxMessagesToRetrieve = 2 });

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

    [Fact]
    public async Task ClearMessagesAsync_DeletesOnlyThatSession()
    {
        var sessionA = new TestSession();
        var sessionB = new TestSession();
        using var provider = CreateProvider();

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

        var deleted = await provider.ClearMessagesAsync(sessionA);

        Assert.Equal(2, deleted);
        Assert.Empty(await provider.InvokingAsync(new ChatHistoryProvider.InvokingContext(Agent, sessionA, [])));
        var messagesB = (await provider.InvokingAsync(new ChatHistoryProvider.InvokingContext(Agent, sessionB, []))).ToList();
        Assert.Equal([ChatRole.User, ChatRole.Assistant], messagesB.Select(message => message.Role));
        Assert.Equal(["only-b", "reply-b"], messagesB.Select(message => message.Text));
        Assert.Equal(0, await provider.ClearMessagesAsync(sessionA));
    }

    [Fact]
    public async Task SerializedSession_ResumesHistory()
    {
        var session = new TestSession();
        using var provider = CreateProvider();

        await provider.InvokedAsync(new ChatHistoryProvider.InvokedContext(
            Agent,
            session,
            [new ChatMessage(ChatRole.User, "remember this")],
            [new ChatMessage(ChatRole.Assistant, "stored")]));

        var resumed = new TestSession(AgentSessionStateBag.Deserialize(session.StateBag.Serialize()));
        using var resumedProvider = new SingleStoreChatHistoryProvider(
            ConnectionString,
            _ => throw new InvalidOperationException("The resumed session should already contain the stored session key."));

        var messages = (await resumedProvider.InvokingAsync(new ChatHistoryProvider.InvokingContext(Agent, resumed, []))).ToList();

        Assert.Equal([ChatRole.User, ChatRole.Assistant], messages.Select(message => message.Role));
        Assert.Equal(["remember this", "stored"], messages.Select(message => message.Text));
    }

    [Fact]
    public async Task ToolCalls_RoundTrip()
    {
        var session = new TestSession();
        using var provider = CreateProvider();
        var call = new FunctionCallContent("call-1", "GetWeather", new Dictionary<string, object?> { ["city"] = "Amsterdam" });
        var result = new FunctionResultContent("call-1", "Sunny");

        await provider.InvokedAsync(new ChatHistoryProvider.InvokedContext(
            Agent,
            session,
            [new ChatMessage(ChatRole.User, "What is the weather?")],
            [
                new ChatMessage(ChatRole.Assistant, [call]),
                new ChatMessage(ChatRole.Tool, [result]),
            ]));

        var messages = (await provider.InvokingAsync(new ChatHistoryProvider.InvokingContext(Agent, session, []))).ToList();

        Assert.Equal([ChatRole.User, ChatRole.Assistant, ChatRole.Tool], messages.Select(message => message.Role));
        Assert.Equal("What is the weather?", messages[0].Text);
        var restoredCall = Assert.IsType<FunctionCallContent>(Assert.Single(messages[1].Contents));
        Assert.Equal("call-1", restoredCall.CallId);
        Assert.Equal("GetWeather", restoredCall.Name);
        Assert.Equal("Amsterdam", ((JsonElement)restoredCall.Arguments!["city"]!).GetString());
        var restoredResult = Assert.IsType<FunctionResultContent>(Assert.Single(messages[2].Contents));
        Assert.Equal("call-1", restoredResult.CallId);
        Assert.Equal("Sunny", ((JsonElement)restoredResult.Result!).GetString());
    }

    [Fact]
    public async Task InvokedAsync_WithoutResponseMessages_StoresOnlyRequestMessages()
    {
        var session = new TestSession();
        using var provider = CreateProvider();

        await provider.InvokedAsync(new ChatHistoryProvider.InvokedContext(
            Agent,
            session,
            [new ChatMessage(ChatRole.User, "request-only")],
            []));

        var messages = (await provider.InvokingAsync(new ChatHistoryProvider.InvokingContext(Agent, session, []))).ToList();

        var message = Assert.Single(messages);
        Assert.Equal(ChatRole.User, message.Role);
        Assert.Equal("request-only", message.Text);
    }

    [Fact]
    public async Task InvokedAsync_WithInvokeException_StoresNothing()
    {
        var session = new TestSession();
        using var provider = CreateProvider();

        await provider.InvokedAsync(new ChatHistoryProvider.InvokedContext(
            Agent,
            session,
            [new ChatMessage(ChatRole.User, "keep me")],
            [new ChatMessage(ChatRole.Assistant, "kept")]));
        await provider.InvokedAsync(new ChatHistoryProvider.InvokedContext(
            Agent,
            session,
            [new ChatMessage(ChatRole.User, "should not be stored")],
            new InvalidOperationException("run failed")));

        var messages = (await provider.InvokingAsync(new ChatHistoryProvider.InvokingContext(Agent, session, []))).ToList();

        Assert.Equal([ChatRole.User, ChatRole.Assistant], messages.Select(message => message.Role));
        Assert.Equal(["keep me", "kept"], messages.Select(message => message.Text));
    }

    private static SingleStoreChatHistoryProvider CreateProvider(SingleStoreChatHistoryProviderOptions? options = null) =>
        new(ConnectionString, _ => new SingleStoreChatHistoryProvider.State(Guid.NewGuid().ToString("N")), options);

    private sealed class TestSession : AgentSession
    {
        public TestSession()
        {
        }

        public TestSession(AgentSessionStateBag stateBag)
            : base(stateBag)
        {
        }
    }
}
