using Microsoft.Agents.AI;
using SingleStoreConnector;

namespace SingleStore.AgentFramework.UnitTests;

public class UtilsTests
{
    [Fact]
    public void AddConnectionAttributes_WhenAbsent_SetsConnectionAttributes()
    {
        var connectionString = Utils.AddConnectionAttributes("Host=localhost;Database=testdb;");

        var attributes = new SingleStoreConnectionStringBuilder(connectionString).ConnectionAttributes;

        Assert.Contains("_connector_name:SingleStore Agent Framework .NET Connector", attributes);
        Assert.Contains("_connector_version:", attributes);
        Assert.Contains("_product_version:", attributes);
    }

    [Fact]
    public void AddConnectionAttributes_WhenPresent_LeavesConnectionAttributesUnchanged()
    {
        const string connectionAttributes = "_connector_name:custom,_connector_version:0.1.0,_product_version:9.0.0";

        var connectionString = Utils.AddConnectionAttributes(
            $"Host=localhost;Database=testdb;ConnectionAttributes={connectionAttributes};");

        Assert.Equal(
            connectionAttributes,
            new SingleStoreConnectionStringBuilder(connectionString).ConnectionAttributes);
    }

    [Fact]
    public void AddConnectionAttributes_WhenPartial_AppendsMissingConnectionAttributes()
    {
        var connectionString = Utils.AddConnectionAttributes(
            "Host=localhost;Database=testdb;ConnectionAttributes=program_name:myapp");

        var attributes = new SingleStoreConnectionStringBuilder(connectionString).ConnectionAttributes;

        Assert.Contains("_connector_name:SingleStore Agent Framework .NET Connector", attributes);
        Assert.Contains("_connector_version:", attributes);
        Assert.Contains("_product_version:", attributes);
    }

    [Theory]
    [InlineData("Host=localhost;")]
    [InlineData("Host=localhost;Database=;")]
    [InlineData("Host=localhost;Database=   ;")]
    public void AddConnectionAttributes_WithoutDatabase_Throws(string connectionString)
    {
        var exception = Assert.Throws<ArgumentException>(() => Utils.AddConnectionAttributes(connectionString));

        Assert.Equal("connectionString", exception.ParamName);
        Assert.StartsWith("The connection string must specify a database.", exception.Message);
    }
}
