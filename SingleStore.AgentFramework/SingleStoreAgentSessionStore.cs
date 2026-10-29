using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Extensions.VectorData;
using SingleStore.SemanticKernel;

namespace SingleStore.AgentFramework;

/// <summary>
/// Provides a SingleStore implementation of <see cref="AgentSessionStore"/>.
/// </summary>
[Experimental("MAAI001")]
public class SingleStoreAgentSessionStore : AgentSessionStore
{

    private readonly SingleStoreVectorStore _vectorStore;

    /// <summary>
    /// Initializes a new instance of the <see cref="SingleStoreAgentSessionStore"/> class.
    /// </summary>
    /// <param name="vectorStore">The SingleStore vector store to use for storage operations.</param>
    /// <exception cref="ArgumentNullException"><paramref name="vectorStore"/> is <see langword="null"/>.</exception>
    public SingleStoreAgentSessionStore(SingleStoreVectorStore vectorStore)
    {
        this._vectorStore = vectorStore ?? throw new ArgumentNullException(nameof(vectorStore));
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
        
        // TODO: create constant
        var collection = this._vectorStore.GetCollection<string, SessionStoreItem>("MAFAgentSession");
        // TODO: move to constructor?
        await collection.EnsureCollectionExistsAsync(cancellationToken);
        
        JsonElement serializedSession = await agent.SerializeSessionAsync(session, cancellationToken: cancellationToken).ConfigureAwait(false);
        await collection.UpsertAsync(new SessionStoreItem() 
            { 
                SessionKey = GetSessionKey(agent, key), 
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
        
        // TODO: create constant
        var collection = this._vectorStore.GetCollection<string, SessionStoreItem>("MAFAgentSession");
        // TODO: move to constructor?
        await collection.EnsureCollectionExistsAsync(cancellationToken);
        
        await collection.DeleteAsync(GetSessionKey(agent, key),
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

        // TODO: create constant
        var collection = this._vectorStore.GetCollection<string, SessionStoreItem>("MAFAgentSession");
        // TODO: move to constructor?
        await collection.EnsureCollectionExistsAsync(cancellationToken);
        var sessionKey = GetSessionKey(agent, key);
        
        var sessions = await collection
            .GetAsync(
                // TODO: customize amount of rows
                x => x.SessionKey == sessionKey, 
                1,
                null,
                cancellationToken)
            .ToListAsync(cancellationToken);

        if (sessions.Count == 0)
        {
            return null;
        }
        using JsonDocument document = JsonDocument.Parse(sessions[0].Session);
        return await agent.DeserializeSessionAsync(document.RootElement, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private string GetSessionKey(AIAgent agent, AgentSessionStoreKey key)
    {
        if (string.IsNullOrWhiteSpace(agent.Name))
        {
            throw new InvalidOperationException(
                $"SingleStore persistent session storage requires a stable {nameof(AIAgent.Name)}.");
        }
        
        StringBuilder builder = new();
        AppendComponent(builder, 'a', agent.Name);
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
        return builder.ToString();
    }
    
    private static void AppendComponent(StringBuilder builder, char prefix, string value)
        => builder.Append(prefix).Append(value.Length).Append(':').Append(value).Append('|');

    /// <summary>
    /// The data structure used to store session store items in the vector store.
    /// </summary>
    private sealed class SessionStoreItem
    {
        [VectorStoreKey] public string? SessionKey { get; set; }
        
        [VectorStoreData] public string? Session { get; set; }
    }
}