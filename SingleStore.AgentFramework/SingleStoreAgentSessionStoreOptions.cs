namespace SingleStore.AgentFramework;

/// <summary>
/// Options controlling the behavior of <see cref="SingleStoreAgentSessionStore"/>.
/// </summary>
public class SingleStoreAgentSessionStoreOptions
{
    internal static readonly string DefaultTableName = "MAFAgentSession";

    /// <summary>
    /// Gets or sets the table that stores agent session information.
    /// </summary>
    /// <value>Defaults to <c>MAFAgentSession</c>.</value>
    public string TableName { get; set; } = DefaultTableName;

}
