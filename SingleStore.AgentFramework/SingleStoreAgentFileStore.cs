using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using Microsoft.Agents.AI;
using Microsoft.Extensions.FileSystemGlobbing;
using Microsoft.Extensions.VectorData;
using SingleStoreConnector;

namespace SingleStore.AgentFramework;

/// <summary>
/// Stores agent files in SingleStore.
/// </summary>
#if NET8_0_OR_GREATER
[Experimental("MAAI001")]
#else
#pragma warning disable MAAI001 // ExperimentalAttribute is inaccessible on this target, so the diagnostic is suppressed directly.
#endif
public sealed class SingleStoreAgentFileStore : AgentFileStore, IDisposable
{
    private readonly SingleStoreTable<AgentFileStoreItem> _table;
    
    private static readonly TimeSpan s_regexMatchTimeout = TimeSpan.FromSeconds(5);

    internal static TimeSpan SearchTimeout { get; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Initializes a new instance of the <see cref="SingleStoreAgentFileStore"/> class.
    /// </summary>
    /// <param name="connectionString">The SingleStore connection string.</param>
    /// <param name="options">Optional configuration options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="connectionString"/> is <see langword="null"/>.</exception>
    public SingleStoreAgentFileStore(string connectionString, SingleStoreAgentFileStoreOptions? options)
    {
        if (connectionString == null)
        {
            throw new ArgumentNullException(nameof(connectionString));
        }

        _table = new SingleStoreTable<AgentFileStoreItem>(connectionString, options?.TableName ?? SingleStoreAgentFileStoreOptions.DefaultTableName);
    }

    /// <inheritdoc />
    public override async Task WriteAsync(string path, string content, CancellationToken cancellationToken = default)
    {
        path = StorePaths.NormalizeRelativePath(path);
        
        var collection = await _table.GetCollectionAsync(cancellationToken).ConfigureAwait(false);
        
        await collection.UpsertAsync(new AgentFileStoreItem() 
            { 
                Path = path, 
                Content = content 
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public override async Task<string?> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        path = StorePaths.NormalizeRelativePath(path);
        
        var collection = await _table.GetCollectionAsync(cancellationToken).ConfigureAwait(false);
        
        var agentFileStoreItem = await collection.GetAsync(path, null, cancellationToken).ConfigureAwait(false);
        return agentFileStoreItem?.Content;
    }

    /// <inheritdoc />
    public override async Task<bool> DeleteAsync(string path, CancellationToken cancellationToken = default)
    {
        path = StorePaths.NormalizeRelativePath(path);

        // Collection DeleteAsync discards how many rows were removed, so delete by key and use that count.
        var tableName = await _table.GetSqlTableNameAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await _table.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText =
            $"DELETE FROM {tableName} WHERE {Utils.QuoteIdentifier(nameof(AgentFileStoreItem.Path))} = @path";
        command.Parameters.AddWithValue("@path", path);

        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0;
    }

    /// <inheritdoc />
    public override async Task<IReadOnlyList<FileStoreEntry>> ListChildrenAsync(string directory, CancellationToken cancellationToken = default)
    {
        string prefix = GetDirectoryPrefix(StorePaths.NormalizeRelativePath(directory, isDirectory: true));
        
        // TODO: Implement Get with SQL input at the Semantic Kernel layer.
        var tableName = await _table.GetSqlTableNameAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await _table.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        await using var command = connection.CreateCommand();
        command.CommandText = $"""
                              SELECT DISTINCT SUBSTRING_INDEX(SUBSTRING({Utils.QuoteIdentifier(nameof(AgentFileStoreItem.Path))}, CHAR_LENGTH(@prefix) + 1), '/', 1) AS name, LOCATE('/', SUBSTRING({Utils.QuoteIdentifier(nameof(AgentFileStoreItem.Path))}, CHAR_LENGTH(@prefix) + 1)) > 0 AS is_dir
                              FROM {tableName}
                              WHERE {Utils.QuoteIdentifier(nameof(AgentFileStoreItem.Path))} LIKE CONCAT(@likePrefix, '%')
                              ORDER BY is_dir DESC
                              """;
        command.Parameters.AddWithValue("@prefix", prefix);
        command.Parameters.AddWithValue("@likePrefix", EscapeLike(prefix));
        
        var entries = new List<FileStoreEntry>();
        await using SingleStoreDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            entries.Add(new FileStoreEntry(reader.GetString("name"), reader.GetBoolean("is_dir") ? FileStoreEntry.Directory : FileStoreEntry.File));
        }

        return entries;
    }

    /// <inheritdoc />
    public override async Task<bool> FileExistsAsync(string path, CancellationToken cancellationToken = default)
    {
        path = StorePaths.NormalizeRelativePath(path);

        var tableName = await _table.GetSqlTableNameAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await _table.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText =
            $"SELECT 1 FROM {tableName} WHERE {Utils.QuoteIdentifier(nameof(AgentFileStoreItem.Path))} = @path LIMIT 1";
        command.Parameters.AddWithValue("@path", path);

        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not null;
    }

    private string GetDirectoryPrefix(string directory)
    {
        return directory.Length == 0 ? directory : directory + "/";
    }
    
    private static Regex CreateSearchRegex(string pattern) => new(pattern, RegexOptions.IgnoreCase, s_regexMatchTimeout);

    private static RegexMatchTimeoutException CreateSearchTimeoutException(string pattern) =>
        new(string.Empty, pattern, SearchTimeout);

    /// <inheritdoc />
    public override async Task<IReadOnlyList<FileSearchResult>> SearchAsync(string directory, string regexPattern, string? globPattern = null, bool recursive = false, CancellationToken cancellationToken = default)
    {
        var regex = CreateSearchRegex(regexPattern);
        using var timeout = new MultiStepOperationTimeout(SearchTimeout, cancellationToken);

        try
        {
            IReadOnlyList<AgentFileStoreItem> files = await timeout.RunStepAsync(
                token => FindMatchingFileStoreItemsAsync(directory, recursive, token)).ConfigureAwait(false);
            Matcher? matcher = globPattern is not null ? StorePaths.CreateGlobMatcher(globPattern) : null;
            var results = new List<FileSearchResult>();

            foreach (AgentFileStoreItem file in files)
            {
                timeout.ThrowIfCancellationRequested();

                string name = file.Path!;
                // Re-apply the caller's scope: FindMatchingFileStoreItemsAsync is explicitly allowed to
                // over-return, and must not be able to widen what the caller asked for.
                if (!StorePaths.MatchesGlob(name, matcher) ||
                    (!recursive && name.IndexOf("/", StringComparison.Ordinal) >= 0))
                {
                    continue;
                }

                string? content = file.Content;
                if (content is null)
                {
                    continue; // Deleted between enumeration and read.
                }

                FileSearchResult? result = timeout.RunStep(token => ScanContent(name, content, regex, token));
                if (result is not null)
                {
                    results.Add(result);
                }
            }

            timeout.ThrowIfCancellationRequested();
            return results;
        }
        catch (TimeoutException) when (timeout.Token.IsCancellationRequested)
        {
            throw CreateSearchTimeoutException(regexPattern);
        }
    }

    private async Task<IReadOnlyList<AgentFileStoreItem>> FindMatchingFileStoreItemsAsync(string directory, bool recursive = false, CancellationToken cancellationToken = default)
    {
        string prefix = GetDirectoryPrefix(StorePaths.NormalizeRelativePath(directory, isDirectory: true));

        // TODO: Implement Get with SQL input at the Semantic Kernel layer.
        var tableName = await _table.GetSqlTableNameAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await _table.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using SingleStoreCommand command = connection.CreateCommand();
        command.CommandText = $"""
                               SELECT SUBSTRING({Utils.QuoteIdentifier(nameof(AgentFileStoreItem.Path))}, CHAR_LENGTH(@prefix) + 1) AS relative_path,
                                      {Utils.QuoteIdentifier(nameof(AgentFileStoreItem.Content))} AS content
                               FROM {tableName}
                               WHERE {Utils.QuoteIdentifier(nameof(AgentFileStoreItem.Path))} LIKE CONCAT(@likePrefix, '%') AND (@recursive OR LOCATE('/', SUBSTRING({Utils.QuoteIdentifier(nameof(AgentFileStoreItem.Path))}, CHAR_LENGTH(@prefix) + 1)) = 0)
                               """;
        command.Parameters.AddWithValue("@prefix", prefix);
        command.Parameters.AddWithValue("@likePrefix", EscapeLike(prefix));
        command.Parameters.AddWithValue("@recursive", recursive ? 1 : 0);
        
        var entries = new List<AgentFileStoreItem>();
        await using SingleStoreDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (reader.IsDBNull(1))
            {
                continue;
            }
            entries.Add(new AgentFileStoreItem() 
            { 
                Path = reader.GetString("relative_path"),
                Content = reader.GetString("content"),
            });
        }

        return entries;
    }
    
    private static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\")
            .Replace("%", "\\%")
            .Replace("_", "\\_");

    /// <inheritdoc />
    public override Task CreateDirectoryAsync(string path, CancellationToken cancellationToken = default)
    {
        // No-op: directories are implicit from file paths in the SingleStore store.
        return Task.CompletedTask;
    }
    
    /// <inheritdoc />
    public void Dispose()
    {
        _table.Dispose();
    }
    
    /// <summary>
    /// The data structure used to store file store items in the vector store.
    /// </summary>
    private sealed class AgentFileStoreItem
    {
        [VectorStoreKey] public string? Path { get; set; }

        [VectorStoreData] public string? Content { get; set; }
    }
}
#if !NET8_0_OR_GREATER
#pragma warning restore MAAI001
#endif
