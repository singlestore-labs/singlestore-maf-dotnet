// This sample stores chat messages in a SingleStore vector index and retrieves the relevant ones later.
// ChatHistoryMemoryProvider embeds each message and searches that index, which is how the agent recalls
// an earlier conversation that is not in the current session.
// The chat and embedding models run locally through Ollama, so the sample needs no cloud account.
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
// 2. Start Ollama and download the chat and embedding models.
//
//    docker run -d --name ollama -p 127.0.0.1:11434:11434 ollama/ollama
//
//    Wait until the Ollama API responds, then download both models.
//
//    until curl -sf http://127.0.0.1:11434/api/tags; do sleep 2; done
//    docker exec ollama ollama pull qwen2.5:3b
//    docker exec ollama ollama pull nomic-embed-text
//
//    nomic-embed-text produces 768-dimensional vectors. If you use another embedding model,
//    set OLLAMA_EMBEDDING_DIMENSIONS to that model's dimension count.
//    If Ollama is already installed on the machine, run the same API check, then pull both models.
//
// 3. Point the sample at both services. The Ollama settings have defaults, so only ConnectionString is required.
//
//    export ConnectionString="Host=localhost;Port=3306;Username=root;Password=password;Database=db"
//    export OLLAMA_ENDPOINT="http://localhost:11434"
//    export OLLAMA_MODEL_NAME="qwen2.5:3b"
//    export OLLAMA_EMBEDDING_MODEL_NAME="nomic-embed-text"
//    export OLLAMA_EMBEDDING_DIMENSIONS="768"
//
// 4. Run the sample from the repository root.
//
//    dotnet run --project SingleStore.AgentFramework.Samples -- chat-history-memory
//
// The first conversation tells the agent a preference. A second conversation has no chat history from the first.
// The provider searches the ChatHistoryMemory collection for that user and adds the matching messages to the prompt.

using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using OllamaSharp;
using SingleStore.SemanticKernel;

namespace SingleStore.AgentFramework.Samples;

internal static class SingleStoreChatHistoryMemorySample
{
    public static async Task RunAsync()
    {
        var endpoint = Environment.GetEnvironmentVariable("OLLAMA_ENDPOINT") ?? "http://localhost:11434";
        var modelName = Environment.GetEnvironmentVariable("OLLAMA_MODEL_NAME") ?? "qwen2.5:3b";
        var embeddingModelName = Environment.GetEnvironmentVariable("OLLAMA_EMBEDDING_MODEL_NAME") ?? "nomic-embed-text";
        var connectionString = Environment.GetEnvironmentVariable("ConnectionString") ?? "Host=localhost;Port=3306;Username=root;Password=password;Database=db";
        var embeddingDimensions = 768;
        if (Environment.GetEnvironmentVariable("OLLAMA_EMBEDDING_DIMENSIONS") is string embeddingDimensionsValue &&
            (!int.TryParse(embeddingDimensionsValue, out embeddingDimensions) || embeddingDimensions <= 0))
        {
            throw new InvalidOperationException("OLLAMA_EMBEDDING_DIMENSIONS must be a positive integer.");
        }

        var userId = $"sample-{Guid.NewGuid():N}";

        using var vectorStore = new SingleStoreVectorStore(
            connectionString,
            new SingleStoreVectorStoreOptions
            {
                EmbeddingGenerator = new OllamaApiClient(new Uri(endpoint), embeddingModelName),
            });
        using var memoryProvider = new ChatHistoryMemoryProvider(
            vectorStore,
            collectionName: "ChatHistoryMemory",
            vectorDimensions: embeddingDimensions,
            _ => new ChatHistoryMemoryProvider.State(
                storageScope: new() { UserId = userId, SessionId = Guid.NewGuid().ToString("N") },
                searchScope: new() { UserId = userId }));
        AIAgent agent = new OllamaApiClient(new Uri(endpoint), modelName)
            .AsAIAgent(new ChatClientAgentOptions
            {
                ChatOptions = new()
                {
                    Instructions = "You are a helpful travel assistant. When memories are provided, use them in your answer.",
                },
                AIContextProviders = [memoryProvider],
            });

        AgentSession firstSession = await agent.CreateSessionAsync();
        Console.WriteLine(await agent.RunAsync("Remember this for future trips: I am vegetarian and I travel with my dog.", firstSession));

        AgentSession secondSession = await agent.CreateSessionAsync();
        Console.WriteLine();
        Console.WriteLine(await agent.RunAsync("What should I keep in mind when choosing a restaurant?", secondSession));
    }
}
