using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using OllamaSharp;
using SingleStore.AgentFramework;
using SingleStore.SemanticKernel;

AIAgent agent = new OllamaApiClient(new Uri("http://localhost:11434"), "qwen2.5:3b")
    .AsAIAgent(
        new ChatClientAgentOptions()
        {
            ChatOptions = new()
            {
                Instructions = "You are a helpful assistant.",
            },
            ChatHistoryProvider = new SingleStoreChatHistoryProvider(new SingleStoreVectorStore("Host=localhost;Port=3306;Username=root;Password=1;Database=db")),
        }
    );

AgentSession session = await agent.CreateSessionAsync();

// First turn
Console.WriteLine(await agent.RunAsync("My name is Alice and I love hiking.",
    session));
// Second turn — the agent remembers the user's name and hobby
Console.WriteLine(await agent.RunAsync("What do you remember about me?", session));