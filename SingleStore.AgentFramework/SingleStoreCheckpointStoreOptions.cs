namespace SingleStore.AgentFramework;

/// <summary>
/// Options controlling the behavior of <see cref="SingleStoreCheckpointStore"/>.
/// </summary>
public class SingleStoreCheckpointStoreOptions
{
    internal static readonly string DefaultTableName = "MAFCheckpoint";

    
    /// <summary>
    /// Gets or sets the table that stores checkpoint information.
    /// </summary>
    /// <value>Defaults to <c>MAFCheckpoint</c>.</value>
    public string TableName { get; set; } = DefaultTableName;

}
