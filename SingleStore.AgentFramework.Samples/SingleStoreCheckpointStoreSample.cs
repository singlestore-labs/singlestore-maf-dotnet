// This sample saves workflow checkpoints in SingleStore and resumes from one after a new store is created.
// The workflow is two local agents: a writer drafts a slogan, then a reviewer comments on it.
// The chat model runs locally through Ollama, so the sample needs no cloud account.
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
//    dotnet run --project SingleStore.AgentFramework.Samples -- checkpoint-store
//
// CheckpointManager writes a checkpoint at the end of each workflow step.
// The first run asks the writer for a slogan and then the reviewer for a comment.
// A second store resumes from the checkpoint saved after the writer answered, so the reviewer runs again.
// Both runs build the agents with the same ids. The checkpoint matches each agent by that id.

using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.AI;
using OllamaSharp;

namespace SingleStore.AgentFramework.Samples;

internal static class SingleStoreCheckpointStoreSample
{
    private const string WriterId = "writer";
    private const string ReviewerId = "reviewer";

    public static async Task RunAsync()
    {
        var endpoint = Environment.GetEnvironmentVariable("OLLAMA_ENDPOINT") ?? "http://localhost:11434";
        var modelName = Environment.GetEnvironmentVariable("OLLAMA_MODEL_NAME") ?? "qwen2.5:3b";
        var connectionString = Environment.GetEnvironmentVariable("ConnectionString") ?? "Host=localhost;Port=3306;Username=root;Password=password;Database=db";
        var sessionId = Guid.NewGuid().ToString("N");
        var chatClient = new OllamaApiClient(new Uri(endpoint), modelName);

        using var store = new SingleStoreCheckpointStore(connectionString, null);
        var checkpointManager = CheckpointManager.CreateJson(store);
        var checkpoints = new List<CheckpointInfo>();
        int? checkpointsBeforeWriter = null;

        await using (StreamingRun run = await InProcessExecution.RunStreamingAsync(
            BuildWorkflow(chatClient),
            "Write a one-sentence slogan for a neighborhood bookstore.",
            checkpointManager,
            sessionId))
        {
            if (!await run.TrySendMessageAsync(new TurnToken()))
            {
                throw new InvalidOperationException("The workflow ended before the agents could run.");
            }

            await foreach (WorkflowEvent evt in run.WatchStreamAsync())
            {
                switch (evt)
                {
                    case SuperStepCompletedEvent step when step.CompletionInfo?.Checkpoint is { } checkpoint:
                        checkpoints.Add(checkpoint);
                        Console.WriteLine($"Checkpoint {checkpoints.Count}: {checkpoint.CheckpointId}");
                        break;
                    case AgentResponseEvent response:
                        Console.WriteLine($"{response.ExecutorId}: {response.Response}");
                        if (checkpointsBeforeWriter is null && response.ExecutorId == WriterId)
                        {
                            checkpointsBeforeWriter = checkpoints.Count;
                        }
                        break;
                    case ExecutorFailedEvent failed:
                        throw failed.Data ?? new InvalidOperationException($"Executor '{failed.ExecutorId}' failed.");
                    case WorkflowErrorEvent error:
                        throw error.Exception ?? new InvalidOperationException("The workflow failed.");
                }
            }
        }

        if (checkpointsBeforeWriter is not int writerIndex || writerIndex >= checkpoints.Count)
        {
            throw new InvalidOperationException("The workflow did not save a checkpoint after the writer.");
        }

        CheckpointInfo writerCheckpoint = checkpoints[writerIndex];

        using var resumedStore = new SingleStoreCheckpointStore(connectionString, null);
        var resumedManager = CheckpointManager.CreateJson(resumedStore);

        await using StreamingRun resumed = await InProcessExecution.ResumeStreamingAsync(BuildWorkflow(chatClient), writerCheckpoint, resumedManager);
        await foreach (WorkflowEvent evt in resumed.WatchStreamAsync())
        {
            switch (evt)
            {
                case AgentResponseEvent response:
                    Console.WriteLine($"Resumed {response.ExecutorId}: {response.Response}");
                    break;
                case ExecutorFailedEvent failed:
                    throw failed.Data ?? new InvalidOperationException($"Executor '{failed.ExecutorId}' failed.");
                case WorkflowErrorEvent error:
                    throw error.Exception ?? new InvalidOperationException("The workflow failed.");
            }
        }
    }

    private static Workflow BuildWorkflow(IChatClient chatClient)
    {
        var writer = chatClient.AsAIAgent(new ChatClientAgentOptions
        {
            Id = WriterId,
            ChatOptions = new() { Instructions = "You write one short slogan. Reply with the slogan only." },
        }).BindAsExecutor(new AIAgentHostOptions { EmitAgentResponseEvents = true });

        var reviewer = chatClient.AsAIAgent(new ChatClientAgentOptions
        {
            Id = ReviewerId,
            ChatOptions = new() { Instructions = "You review a slogan. Reply with one sentence on what works and one change." },
        }).BindAsExecutor(new AIAgentHostOptions { EmitAgentResponseEvents = true });

        return new WorkflowBuilder(writer)
            .AddEdge(writer, reviewer)
            .WithOutputFrom(reviewer)
            .Build();
    }
}
