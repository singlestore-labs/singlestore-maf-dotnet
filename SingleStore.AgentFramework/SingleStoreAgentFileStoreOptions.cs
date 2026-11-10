namespace SingleStore.AgentFramework;

/// <summary>
/// Options controlling the behavior of <see cref="SingleStoreAgentFileStore"/>.
/// </summary>
public class SingleStoreAgentFileStoreOptions
{
    internal static readonly string DefaultTableName = "MAFAgentFile";

    /// <summary>
    /// Gets or sets the table that stores agent file information.
    /// </summary>
    /// <value>Defaults to <c>MAFAgentFile</c>.</value>
    public string TableName { get; set; } = DefaultTableName;
}
