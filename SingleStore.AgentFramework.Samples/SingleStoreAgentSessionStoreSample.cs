// This sample persists an agent session in SingleStore and resumes it on the next request.
// The chat model runs locally through Ollama, so the sample needs no cloud account.
// Messages stay in the session through the default in-memory chat history. Saving the session
// stores that history, and loading the session brings it back.
//
// Prerequisites:
//   .NET 10 SDK
//   Docker
//
// 1. Start SingleStore and create the database used by the connection string.
//
//    docker run -d --name singlestoredb-dev \
//        -e ROOT_PASSWORD=password \
//        --platform linux/amd64 \
//        -p 127.0.0.1:3306:3306 -p 127.0.0.1:8080:8080 \
//        ghcr.io/singlestore-labs/singlestoredb-dev:latest
//
//    Wait until the SingleStore health check is healthy, then create the database.
//
//    until [ "$(docker inspect -f '{{.State.Health.Status}}' singlestoredb-dev)" = "healthy" ]; do sleep 2; done
//    docker exec singlestoredb-dev singlestore -ppassword -e "CREATE DATABASE IF NOT EXISTS db"
//
// 2. Start Ollama and download the model.
//
//    docker run -d --name ollama -p 127.0.0.1:11434:11434 ollama/ollama
//
//    Wait until the Ollama API responds, then download the model.
//
//    until curl -sf http://127.0.0.1:11434/api/tags; do sleep 2; done
//    docker exec ollama ollama pull qwen2.5:3b
//
//    If Ollama is already installed on the machine, run the same API check, then `ollama pull qwen2.5:3b`.
//
// 3. Point the sample at both services. OLLAMA_ENDPOINT and OLLAMA_MODEL_NAME
//    have defaults, so only ConnectionString is required.
//
//    export ConnectionString="Host=localhost;Port=3306;Username=root;Password=password;Database=db"
//    export OLLAMA_ENDPOINT="http://localhost:11434"
//    export OLLAMA_MODEL_NAME="qwen2.5:3b"
//
// 4. Run the sample from the repository root.
//
//    dotnet run --project SingleStore.AgentFramework.Samples -- session-store
//
// AIHostAgent takes the session store and calls it for each request.
// The host identity is a partition of the session key, and every get, save, and delete uses that key.
// The first request tells the agent your name and saves the session.
// The second request loads that session and asks what the agent remembers.
// DeleteSessionAsync then removes the stored session, and the third request starts empty.

using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Hosting;
using Microsoft.Extensions.AI;
using OllamaSharp;

namespace SingleStore.AgentFramework.Samples;

internal static class SingleStoreAgentSessionStoreSample
{
    public static async Task RunAsync()
    {
        var endpoint = Environment.GetEnvironmentVariable("OLLAMA_ENDPOINT") ?? "http://localhost:11434";
        var modelName = Environment.GetEnvironmentVariable("OLLAMA_MODEL_NAME") ?? "qwen2.5:3b";
        var connectionString = Environment.GetEnvironmentVariable("ConnectionString") ?? "Host=localhost;Port=3306;Username=root;Password=password;Database=db";
        const string agentNamespace = "sample-agent";
        const string hostIdentity = "host-identity";
        var conversationId = Guid.NewGuid().ToString("N");
        var sessionKey = new AgentSessionStoreKey(conversationId)
            .WithPartition("host", hostIdentity);

        using var store = new SingleStoreAgentSessionStore(connectionString, agentNamespace, null);
        var agent = new AIHostAgent(
            new OllamaApiClient(new Uri(endpoint), modelName)
                .AsAIAgent(new ChatClientAgentOptions
                {
                    ChatOptions = new() { Instructions = "You are a helpful assistant." },
                }),
            store,
            hostIdentity);

        AgentSession session = await agent.GetOrCreateSessionAsync(sessionKey);
        Console.WriteLine(await agent.RunAsync("My name is Alice and I love hiking.", session));
        await agent.SaveSessionAsync(sessionKey, session);

        AgentSession resumed = await agent.GetOrCreateSessionAsync(sessionKey);
        Console.WriteLine(await agent.RunAsync("What do you remember about me?", resumed));
        await agent.SaveSessionAsync(sessionKey, resumed);

        await store.DeleteSessionAsync(agent, sessionKey);
        AgentSession cleared = await agent.GetOrCreateSessionAsync(sessionKey);
        Console.WriteLine(await agent.RunAsync("What do you remember about me?", cleared));
    }
}
