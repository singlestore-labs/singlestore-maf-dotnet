using Microsoft.Agents.AI;

namespace SingleStore.AgentFramework.UnitTests;

public sealed class SingleStoreAgentFileStoreTests
{
    private const string ConnectionString = "Host=localhost;Database=testdb;";

    [Fact]
    public void Constructor_NullConnectionString_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
        {
            using var store = new SingleStoreAgentFileStore(null!, null);
        });

        Assert.Equal("connectionString", exception.ParamName);
    }

    [Fact]
    public async Task CreateDirectoryAsync_CompletesWithoutStoringAnythingAsync()
    {
        using var store = new SingleStoreAgentFileStore(ConnectionString, null);

        await store.CreateDirectoryAsync("notes");
    }
}
