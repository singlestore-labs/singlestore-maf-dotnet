using SingleStore.AgentFramework.Samples;

var samples = new Dictionary<string, Func<Task>>(StringComparer.OrdinalIgnoreCase)
{
    ["chat-history"] = SingleStoreChatHistoryProviderSample.RunAsync,
    ["chat-history-memory"] = SingleStoreChatHistoryMemorySample.RunAsync,
    ["session-store"] = SingleStoreAgentSessionStoreSample.RunAsync,
    ["checkpoint-store"] = SingleStoreCheckpointStoreSample.RunAsync,
    ["file-store"] = SingleStoreAgentFileStoreSample.RunAsync,
};

if (args.Length != 1 || !samples.TryGetValue(args[0], out var run))
{
    Console.WriteLine("Usage: dotnet run --project SingleStore.AgentFramework.Samples -- <sample>");
    Console.WriteLine();
    Console.WriteLine("Samples:");
    foreach (var name in samples.Keys)
    {
        Console.WriteLine($"  {name}");
    }

    return 1;
}

await run();
return 0;
