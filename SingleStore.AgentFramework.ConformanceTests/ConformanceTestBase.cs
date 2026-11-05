using SingleStoreConnector;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace SingleStore.AgentFramework.ConformanceTests;

public abstract class ConformanceTestBase
{
    private const string DatabaseName = "test";

    protected static readonly string ConnectionString = GetConnectionString();

    private static string GetConnectionString()
    {
        var raw = Environment.GetEnvironmentVariable("ConnectionString");
        if (string.IsNullOrWhiteSpace(raw))
        {
            throw new InvalidOperationException("ConnectionString environment variable is not set.");
        }

        var builder = new SingleStoreConnectionStringBuilder(raw);

        using var connection = new SingleStoreConnection(builder.ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"DROP DATABASE IF EXISTS `{DatabaseName}`";
        command.ExecuteNonQuery();
        command.CommandText = $"CREATE DATABASE `{DatabaseName}`";
        command.ExecuteNonQuery();

        builder.Database = DatabaseName;
        return builder.ConnectionString;
    }
}
