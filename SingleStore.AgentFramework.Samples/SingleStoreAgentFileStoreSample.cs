// This sample stores an agent's files in SingleStore and reads them in a later conversation.
// The chat model runs locally through Ollama, so the sample needs no cloud account.
// FileMemoryProvider gives the agent tools that write and read those files.
//
// Prerequisites:
//   .NET 10 SDK
//   Docker
//
// 1. Start SingleStore and create the database used by the connection string.
//
//    docker run -d --name singlestoredb-dev \
//        -e ROOT_PASSWORD=password \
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
//    dotnet run --project SingleStore.AgentFramework.Samples -- file-store
//
// The first conversation asks the agent to save one memory file. The provider stores it
// under users/alice. A second conversation has no chat history from the first, and the agent
// reads that file to answer. The instructions name the file and the tool so a small local
// model does not retry with a folder path or a reserved file name.

using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using OllamaSharp;

namespace SingleStore.AgentFramework.Samples;

internal static class SingleStoreAgentFileStoreSample
{
    public static async Task RunAsync()
    {
        var endpoint = Environment.GetEnvironmentVariable("OLLAMA_ENDPOINT") ?? "http://localhost:11434";
        var modelName = Environment.GetEnvironmentVariable("OLLAMA_MODEL_NAME") ?? "qwen2.5:3b";
        var connectionString = Environment.GetEnvironmentVariable("ConnectionString") ?? "Host=localhost;Port=3306;Username=root;Password=password;Database=db";
        const string workingFolder = "users/alice";

        using var store = new SingleStoreAgentFileStore(connectionString, null);
        using var fileMemoryProvider = new FileMemoryProvider(
            store,
            _ => new FileMemoryState { WorkingFolder = workingFolder },
            new FileMemoryProviderOptions
            {
                Instructions = """
                    Save and recall memories with the file_memory tools.
                    users/alice is the working folder.
                    Do not write memories.md or a name ending in _description.md. Put a description in the description argument.
                    """,
            });
        AIAgent agent = new OllamaApiClient(new Uri(endpoint), modelName)
            .AsAIAgent(new ChatClientAgentOptions
            {
                ChatOptions = new()
                {
                    Instructions = "You are a helpful travel assistant. Use the file memory tools exactly as instructed.",
                },
                AIContextProviders = [fileMemoryProvider],
            });

        AgentSession firstSession = await agent.CreateSessionAsync();
        Console.WriteLine(await agent.RunAsync("Remember this for future trips: I am vegetarian and I travel with my dog.", firstSession));

        Console.WriteLine();
        Console.WriteLine("Stored files:");
        foreach (FileStoreEntry entry in await store.ListChildrenAsync(workingFolder))
        {
            Console.WriteLine($"{entry.Type}: {entry.Name}");
        }

        AgentSession secondSession = await agent.CreateSessionAsync();
        Console.WriteLine();
        Console.WriteLine(await agent.RunAsync("Suggest a restaurant for my trip to Paris next week.", secondSession));
    }
}
