using Microsoft.Agents.AI;
using SingleStoreConnector;

namespace SingleStore.AgentFramework;

internal static class Utils
{
    internal static string AddConnectionAttributes(string connectionString)
    {
        var builder = new SingleStoreConnectionStringBuilder(connectionString);

        if (string.IsNullOrWhiteSpace(builder.Database))
        {
            throw new ArgumentException("The connection string must specify a database.", nameof(connectionString));
        }

        if (!builder.ConnectionAttributes.Contains("_connector_name"))
        {
            if (builder.ConnectionAttributes.Length > 0)
                builder.ConnectionAttributes += ",";
            var agentFrameworkVersion = typeof(ChatHistoryProvider).Assembly.GetName().Version!.ToString(3);
            var singlestoreConnectorVersion = typeof(SingleStoreChatHistoryProvider).Assembly.GetName().Version!.ToString(3);
            builder.ConnectionAttributes +=
                $"_connector_name:SingleStore Agent Framework .NET Connector,_connector_version:{singlestoreConnectorVersion},_product_version:{agentFrameworkVersion}";
        }
        return builder.ConnectionString;
    }

    private static readonly SingleStoreCommandBuilder CommandBuilder = new ();

    internal static string QuoteIdentifier(string identifier)
    {
        return CommandBuilder.QuoteIdentifier(identifier);
    }
}
