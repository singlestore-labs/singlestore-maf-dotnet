#if NET8_0_OR_GREATER
using System.Diagnostics.CodeAnalysis;
#endif
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Extensions.VectorData;

namespace SingleStore.AgentFramework;

/// <summary>
/// Stores agent sessions in SingleStore so a later request can resume them.
/// </summary>
#if NET8_0_OR_GREATER
[Experimental("MAAI001")]
#else
#pragma warning disable MAAI001 // ExperimentalAttribute is inaccessible on this target, so the diagnostic is suppressed directly.
#endif
public sealed class SingleStoreAgentSessionStore : AgentSessionStore, IDisposable
{

    private readonly SingleStoreTable<SessionStoreItem> _table;
    private readonly string _agentNamespace;

    /// <summary>
    /// Initializes a new instance of the <see cref="SingleStoreAgentSessionStore"/> class.
    /// </summary>
    /// <param name="connectionString">The SingleStore connection string.</param>
    /// <param name="agentNamespace">
    /// A stable name that identifies the agent across restarts. Sessions saved with one namespace are not visible under another.
    /// </param>
    /// <param name="options">Optional configuration options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="connectionString"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="agentNamespace"/> is <see langword="null"/>, empty, or whitespace.</exception>
    public SingleStoreAgentSessionStore(string connectionString, string agentNamespace, SingleStoreAgentSessionStoreOptions? options)
    {
        if (connectionString == null)
        {
            throw new ArgumentNullException(nameof(connectionString));
        }
        if (string.IsNullOrWhiteSpace(agentNamespace))
        {
            throw new ArgumentException("The agent namespace cannot be empty or whitespace.", nameof(agentNamespace));
        }

        _table = new SingleStoreTable<SessionStoreItem>(connectionString, options?.TableName ?? SingleStoreAgentSessionStoreOptions.DefaultTableName);
        _agentNamespace = agentNamespace;
    }

    /// <inheritdoc />
    public override async ValueTask SaveSessionAsync(
        AIAgent agent,
        AgentSessionStoreKey key,
        AgentSession session,
        CancellationToken cancellationToken = default)
    {
        if (agent is null)
        {
            throw new ArgumentNullException(nameof(agent));
        }
        if (key is null)
        {
            throw new ArgumentNullException(nameof(key));
        }
        if (session is null)
        {
            throw new ArgumentNullException(nameof(session));
        }

        var collection = await _table.GetCollectionAsync(cancellationToken).ConfigureAwait(false);
        
        JsonElement serializedSession = await agent.SerializeSessionAsync(session, cancellationToken: cancellationToken).ConfigureAwait(false);
        await collection.UpsertAsync(new SessionStoreItem
            {
                SessionKey = GetSessionKey(key),
                AgentNamespace = _agentNamespace,
                UpdatedAt = DateTimeOffset.UtcNow,
                Session = serializedSession.GetRawText()
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public override async ValueTask DeleteSessionAsync(
        AIAgent agent,
        AgentSessionStoreKey key,
        CancellationToken cancellationToken = default)
    {
        if (agent is null)
        {
            throw new ArgumentNullException(nameof(agent));
        }
        if (key is null)
        {
            throw new ArgumentNullException(nameof(key));
        }
        
        var collection = await _table.GetCollectionAsync(cancellationToken).ConfigureAwait(false);
        
        await collection.DeleteAsync(GetSessionKey(key),
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public override async ValueTask<AgentSession?> GetSessionAsync(
        AIAgent agent,
        AgentSessionStoreKey key,
        CancellationToken cancellationToken = default)
    {
        if (agent is null)
        {
            throw new ArgumentNullException(nameof(agent));
        }
        if (key is null)
        {
            throw new ArgumentNullException(nameof(key));
        }

        var collection = await _table.GetCollectionAsync(cancellationToken).ConfigureAwait(false);
        var sessionKey = GetSessionKey(key);
        
        var session = await collection
            .GetAsync(sessionKey, null, cancellationToken).ConfigureAwait(false);

        if (session is null)
        {
            return null;
        }
        using JsonDocument document = JsonDocument.Parse(session.Session);
        return await agent.DeserializeSessionAsync(document.RootElement, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private string GetSessionKey(AgentSessionStoreKey key)
    {
        StringBuilder builder = new();
        AppendComponent(builder, 'a', _agentNamespace);
        AppendComponent(builder, 's', key.SessionId);
        if (key.Partitions is not null)
        {
            foreach (KeyValuePair<string, string> partition in key.Partitions)
            {
                AppendComponent(builder, 'n', partition.Key);
                AppendComponent(builder, 'v', partition.Value);
            }
        }
        builder.Length--;
        return ComputeKey(builder.ToString());
    }

    private static string ComputeKey(string value)
    {
        using SHA256 sha256 = SHA256.Create();
        byte[] hash = sha256.ComputeHash(Encoding.UTF8.GetBytes(value));
        char[] result = new char[hash.Length * 2];
        for (int index = 0; index < hash.Length; index++)
        {
            byte valueByte = hash[index];
            result[index * 2] = ToHexChar(valueByte >> 4);
            result[(index * 2) + 1] = ToHexChar(valueByte & 0x0F);
        }

        return new string(result);
    }

    private static char ToHexChar(int value)
        => (char)(value < 10 ? '0' + value : 'A' + value - 10);

    private static void AppendComponent(StringBuilder builder, char prefix, string value)
        => builder.Append(prefix).Append(value.Length).Append(':').Append(value).Append('|');
    
    /// <inheritdoc />
    public void Dispose()
    {
        _table.Dispose();
    }

    /// <summary>
    /// The data structure used to store session store items in the vector store.
    /// </summary>
    private sealed class SessionStoreItem
    {
        [VectorStoreKey] public string? SessionKey { get; set; }

        [VectorStoreData(IsIndexed = true)] public string AgentNamespace { get; set; } = string.Empty;

        [VectorStoreData(IsIndexed = true)] public DateTimeOffset UpdatedAt { get; set; }

        [VectorStoreData] public string Session { get; set; } = string.Empty;
    }
}
#if !NET8_0_OR_GREATER
#pragma warning restore MAAI001
#endif
