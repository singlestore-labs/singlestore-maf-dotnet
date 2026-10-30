using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using Microsoft.Agents.AI;
using Microsoft.Extensions.FileSystemGlobbing;
using Microsoft.Extensions.VectorData;
using SingleStore.SemanticKernel;
using SingleStoreConnector;

namespace SingleStore.AgentFramework;

[Experimental("MAAI001")]
public sealed class SingleStoreAgentFileStore : AgentFileStore
{
    private readonly SingleStoreVectorStore _vectorStore;
    private readonly SingleStoreDataSource _dataSource;

    public SingleStoreAgentFileStore(string connectionString)
    {
        if (connectionString is null)
        {
            throw new ArgumentNullException(nameof(connectionString));
        }
        
        var builder = new SingleStoreConnectionStringBuilder(connectionString);
        if (!builder.ContainsKey("AllowLoadLocalInfile"))
        {
            builder.AllowLoadLocalInfile = true;
        }
        // TODO: add connection attributes
        
        _dataSource = new SingleStoreDataSource(builder.ConnectionString);
        _vectorStore = new SingleStoreVectorStore(_dataSource, ownsDataSource: true);
    }

    /// <inheritdoc />
    public override async Task WriteAsync(string path, string content, CancellationToken cancellationToken = default)
    {
        path = NormalizeRelativePath(path);
        
        // TODO: check name in other implementations
        // TODO: move to constructor?
        var collection = this._vectorStore.GetCollection<string, AgentFileStoreItem>("MAFAgentFile");
        await collection.EnsureCollectionExistsAsync(cancellationToken);
        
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
        path = NormalizeRelativePath(path);
        
        // TODO: check name in other implementations
        // TODO: move to constructor?
        var collection = this._vectorStore.GetCollection<string, AgentFileStoreItem>("MAFAgentFile");
        await collection.EnsureCollectionExistsAsync(cancellationToken);
        
        var agentFileStoreItem = await collection.GetAsync(path, null, cancellationToken).ConfigureAwait(false);
        
        return agentFileStoreItem?.Content;
    }

    /// <inheritdoc />
    public override async Task<bool> DeleteAsync(string path, CancellationToken cancellationToken = default)
    {
        path = NormalizeRelativePath(path);
        var collection = this._vectorStore.GetCollection<string, AgentFileStoreItem>("MAFAgentFile");
        await collection.EnsureCollectionExistsAsync(cancellationToken);
        
        var agentFileStoreItem = await collection.GetAsync(path, null, cancellationToken).ConfigureAwait(false);
        await collection.DeleteAsync(path, cancellationToken).ConfigureAwait(false);

        return agentFileStoreItem != null;
    }

    /// <inheritdoc />
    public override async Task<IReadOnlyList<FileStoreEntry>> ListChildrenAsync(string directory, CancellationToken cancellationToken = default)
    {
        string prefix = NormalizeRelativePath(directory, isDirectory: true);
        if (prefix.Length > 0 && !prefix.EndsWith("/", StringComparison.Ordinal))
        {
            prefix += "/";
        }
        
        const string sql = """
                           SELECT DISTINCT SUBSTRING_INDEX(SUBSTRING(path, CHAR_LENGTH(@prefix) + 1), '/', 1) AS name, LOCATE('/', SUBSTRING(path, CHAR_LENGTH(@prefix) + 1)) > 0 AS is_dir
                           FROM MAFAgentFile
                           WHERE Path LIKE CONCAT(@prefix, '%')
                           ORDER BY is_dir DESC
                           """;

        await using SingleStoreConnection connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using SingleStoreCommand command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("@prefix", prefix);
        
        var entries = new List<FileStoreEntry>();
        await using SingleStoreDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            entries.Add(new FileStoreEntry(reader.GetString("name"), reader.GetString("is_dir")));
        }

        return entries;
    }

    /// <inheritdoc />
    public override async Task<bool> FileExistsAsync(string path, CancellationToken cancellationToken = default)
    {
        path = NormalizeRelativePath(path);
        
        var collection = this._vectorStore.GetCollection<string, AgentFileStoreItem>("MAFAgentFile");
        await collection.EnsureCollectionExistsAsync(cancellationToken);
        
        var agentFileStoreItem = await collection.GetAsync(path, null, cancellationToken).ConfigureAwait(false);
        
        return agentFileStoreItem != null;
    }

    protected override async Task<IReadOnlyList<string>> FindMatchingFilesAsync(string directory, string regexPattern, string? globPattern = null, bool recursive = false, CancellationToken cancellationToken = default)
    {
        string prefix = NormalizeRelativePath(directory, isDirectory: true);
        if (prefix.Length > 0 && !prefix.EndsWith("/", StringComparison.Ordinal))
        {
            prefix += "/";
        }
        
        const string sql = """
                           SELECT SUBSTRING(path, CHAR_LENGTH(@prefix) + 1) AS relative_path
                           FROM files
                           WHERE path LIKE CONCAT(@likePrefix, '%')
                             AND (@recursive OR LOCATE('/', SUBSTRING(path, CHAR_LENGTH(@prefix) + 1)) = 0)
                           """;

        await using SingleStoreConnection connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using SingleStoreCommand command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("@prefix", prefix);
        command.Parameters.AddWithValue("@likePrefix", EscapeLike(prefix));
        command.Parameters.AddWithValue("@recursive", recursive ? 1 : 0);
        
        var entries = new List<string>();
        await using SingleStoreDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            entries.Add(reader.GetString("relative_path"));
        }

        return entries;
    }
    
    private static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);

    /// <inheritdoc />
    public override Task CreateDirectoryAsync(string path, CancellationToken cancellationToken = default)
    {
        // No-op: directories are implicit from file paths in the in-memory store.
        return Task.CompletedTask;
    }
    
    private sealed class AgentFileStoreItem
    {
        [VectorStoreKey] public string? Path { get; set; }

        [VectorStoreData] public string? Content { get; set; }
    }
    
    /// <summary>
    /// Normalizes a relative path by replacing backslashes with forward slashes, trimming leading
    /// and trailing separators, and collapsing consecutive separators. Also validates that the path
    /// does not contain rooted paths, drive roots, or <c>.</c>/<c>..</c> traversal segments.
    /// </summary>
    /// <param name="path">The relative path to normalize.</param>
    /// <param name="isDirectory">
    /// When <see langword="true"/>, the path represents a directory and an empty result (meaning root) is allowed.
    /// When <see langword="false"/> (default), the path represents a file and an empty result is rejected.
    /// </param>
    /// <returns>The normalized forward-slash path.</returns>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="path"/> is rooted, starts with a drive letter, contains
    /// <c>.</c> or <c>..</c> segments, or is empty when <paramref name="isDirectory"/> is <see langword="false"/>.
    /// </exception>
    private static string NormalizeRelativePath(string path, bool isDirectory = false)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            if (!isDirectory)
            {
                throw new ArgumentException("A file path must not be empty or whitespace-only.", nameof(path));
            }

            return string.Empty;
        }

        string normalized = path.Replace('\\', '/').Trim('/');

        if (Path.IsPathRooted(path) ||
            path.StartsWith("/", StringComparison.Ordinal) ||
            path.StartsWith("\\", StringComparison.Ordinal) ||
            (normalized.Length >= 2 && char.IsLetter(normalized[0]) && normalized[1] == ':'))
        {
            throw new ArgumentException(
                $"Invalid path: '{path}'. Paths must be relative and must not start with '/', '\\', or a drive root.",
                nameof(path));
        }

        // Split, validate segments, and filter out empty segments to collapse consecutive separators.
        string[] segments = normalized.Split('/');
        var cleanSegments = new List<string>(segments.Length);
        foreach (string segment in segments)
        {
            if (segment.Length == 0)
            {
                continue;
            }

            if (segment.Equals(".", StringComparison.Ordinal) || segment.Equals("..", StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    $"Invalid path: '{path}'. Paths must not contain '.' or '..' segments.",
                    nameof(path));
            }

            cleanSegments.Add(segment);
        }

        string result = string.Join("/", cleanSegments);

        if (!isDirectory && result.Length == 0)
        {
            throw new ArgumentException("A file path must not be empty.", nameof(path));
        }

        return result;
    }
}