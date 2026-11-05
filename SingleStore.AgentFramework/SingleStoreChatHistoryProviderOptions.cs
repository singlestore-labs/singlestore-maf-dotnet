using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace SingleStore.AgentFramework;

/// <summary>
/// Options controlling the behavior of <see cref="SingleStoreChatHistoryProvider"/>.
/// </summary>
public class SingleStoreChatHistoryProviderOptions
{
    /// <summary>
    /// Gets or sets the key used to store provider state in the <see cref="AgentSession.StateBag"/>.
    /// </summary>
    /// <value>Defaults to the provider's type name.</value>
    public string? StateKey { get; set; }

    private int? _maxMessagesToRetrieve;

    /// <summary>
    /// Gets or sets the maximum number of messages to retrieve from the provider.
    /// This helps prevent exceeding LLM context windows in long conversations.
    /// Default is null (no limit). When set, only the most recent messages are returned.
    /// </summary>
    public int? MaxMessagesToRetrieve
    {
        get => _maxMessagesToRetrieve;
        set
        {
            if (value < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), $"{nameof(MaxMessagesToRetrieve)} must be greater than or equal to 0.");
            }

            _maxMessagesToRetrieve = value;
        }
    }

    internal static readonly string DefaultTableName = "MAFChatHistory";

    /// <summary>
    /// Gets or sets the table that stores chat history messages.
    /// </summary>
    /// <value>Defaults to <c>MAFChatHistory</c>.</value>
    public string TableName { get; set; } = DefaultTableName;

    /// <summary>
    /// Gets or sets an optional filter applied to messages retrieved from chat history.
    /// </summary>
    public Func<IEnumerable<ChatMessage>, IEnumerable<ChatMessage>>? ProvideOutputMessageFilter { get; set; }

    /// <summary>
    /// Gets or sets an optional filter applied to request messages before storing them in chat history.
    /// </summary>
    /// <value>When <see langword="null"/>, messages with source type <see cref="AgentRequestMessageSourceType.ChatHistory"/> are excluded.</value>
    public Func<IEnumerable<ChatMessage>, IEnumerable<ChatMessage>>? StoreInputRequestMessageFilter { get; set; }

    /// <summary>
    /// Gets or sets an optional filter applied to response messages before storing them in chat history.
    /// </summary>
    /// <value>When <see langword="null"/>, all response messages are stored.</value>
    public Func<IEnumerable<ChatMessage>, IEnumerable<ChatMessage>>? StoreInputResponseMessageFilter { get; set; }
}
