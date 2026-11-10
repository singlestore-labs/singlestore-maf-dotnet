using System.Diagnostics.CodeAnalysis;
using Microsoft.Agents.AI;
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
        path = NormalizeRelativePath(path);
        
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
        path = NormalizeRelativePath(path);
        
        var collection = await _table.GetCollectionAsync(cancellationToken).ConfigureAwait(false);
        
        var agentFileStoreItem = await collection.GetAsync(path, null, cancellationToken).ConfigureAwait(false);
        return agentFileStoreItem?.Content;
    }

    /// <inheritdoc />
    public override async Task<bool> DeleteAsync(string path, CancellationToken cancellationToken = default)
    {
        path = NormalizeRelativePath(path);

        var collection = await _table.GetCollectionAsync(cancellationToken).ConfigureAwait(false);

        // Collection DeleteAsync discards how many rows were removed, so delete by key and use that count.
        var metadata = (VectorStoreCollectionMetadata)collection.GetService(typeof(VectorStoreCollectionMetadata))!;
        var dataSource = (SingleStoreDataSource)collection.GetService(typeof(SingleStoreDataSource))!;
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText =
            $"DELETE FROM {Utils.QuoteIdentifier(metadata.VectorStoreName!)}.{Utils.QuoteIdentifier(metadata.CollectionName!)} WHERE {Utils.QuoteIdentifier(nameof(AgentFileStoreItem.Path))} = @path";
        command.Parameters.AddWithValue("@path", path);

        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0;
    }

    /// <inheritdoc />
    public override async Task<IReadOnlyList<FileStoreEntry>> ListChildrenAsync(string directory, CancellationToken cancellationToken = default)
    {
        string prefix = NormalizeRelativePath(directory, isDirectory: true);
        if (prefix.Length > 0 && !prefix.EndsWith("/", StringComparison.Ordinal))
        {
            prefix += "/";
        }
        
        var collection = await _table.GetCollectionAsync(cancellationToken).ConfigureAwait(false);
        // TODO: Implement Get with SQL input at the Semantic Kernel layer.
        var metadata = (VectorStoreCollectionMetadata)collection.GetService(typeof(VectorStoreCollectionMetadata))!;
        var dataSource = (SingleStoreDataSource)collection.GetService(typeof(SingleStoreDataSource))!;
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        await using var command = connection.CreateCommand();
        command.CommandText = $"""
                              SELECT DISTINCT SUBSTRING_INDEX(SUBSTRING(path, CHAR_LENGTH(@prefix) + 1), '/', 1) AS name, LOCATE('/', SUBSTRING(path, CHAR_LENGTH(@prefix) + 1)) > 0 AS is_dir
                              FROM {Utils.QuoteIdentifier(metadata.VectorStoreName!)}.{Utils.QuoteIdentifier(metadata.CollectionName!)}
                              WHERE Path LIKE CONCAT(@likePrefix, '%')
                              ORDER BY is_dir DESC
                              """;
        command.Parameters.AddWithValue("@prefix", prefix);
        command.Parameters.AddWithValue("@likePrefix", EscapeLike(prefix));
        
        var entries = new List<FileStoreEntry>();
        await using SingleStoreDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken))
        {
            entries.Add(new FileStoreEntry(reader.GetString("name"), reader.GetBoolean("is_dir") ? FileStoreEntry.Directory : FileStoreEntry.File));
        }

        return entries;
    }

    /// <inheritdoc />
    public override async Task<bool> FileExistsAsync(string path, CancellationToken cancellationToken = default)
    {
        path = NormalizeRelativePath(path);
        
        var collection = await _table.GetCollectionAsync(cancellationToken).ConfigureAwait(false);
        
        var agentFileStoreItem = await collection.GetAsync(path, null, cancellationToken).ConfigureAwait(false);
        
        return agentFileStoreItem != null;
    }

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<string>> FindMatchingFilesAsync(string directory, string regexPattern, string? globPattern = null, bool recursive = false, CancellationToken cancellationToken = default)
    {
        // This query narrows only by directory and recursion. SearchAsync applies the regex and glob
        // itself, by reading each candidate and scanning its content, so both patterns are unused here.
        // Filtering in SQL would need a case-insensitive regex that SingleStore does not provide, and a
        // mismatch there would drop real matches. Returning extra files is safe; missing one is not.

        string prefix = NormalizeRelativePath(directory, isDirectory: true);
        if (prefix.Length > 0 && !prefix.EndsWith("/", StringComparison.Ordinal))
        {
            prefix += "/";
        }

        var collection = await _table.GetCollectionAsync(cancellationToken).ConfigureAwait(false);
        // TODO: Implement Get with SQL input at the Semantic Kernel layer.
        var metadata = (VectorStoreCollectionMetadata)collection.GetService(typeof(VectorStoreCollectionMetadata))!;
        var dataSource = (SingleStoreDataSource)collection.GetService(typeof(SingleStoreDataSource))!;
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        
        await using SingleStoreCommand command = connection.CreateCommand();
        command.CommandText = $"""
                               SELECT SUBSTRING(path, CHAR_LENGTH(@prefix) + 1) AS relative_path
                               FROM {Utils.QuoteIdentifier(metadata.VectorStoreName!)}.{Utils.QuoteIdentifier(metadata.CollectionName!)}
                               WHERE path LIKE CONCAT(@likePrefix, '%') AND (@recursive OR LOCATE('/', SUBSTRING(path, CHAR_LENGTH(@prefix) + 1)) = 0)
                               """;
        command.Parameters.AddWithValue("@prefix", prefix);
        command.Parameters.AddWithValue("@likePrefix", EscapeLike(prefix));
        command.Parameters.AddWithValue("@recursive", recursive ? 1 : 0);
        
        var entries = new List<string>();
        await using SingleStoreDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken))
        {
            entries.Add(reader.GetString("relative_path"));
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
    
    // Copied from microsoft/agent-framework (MIT License, Copyright (c) Microsoft Corporation):
    // https://github.com/microsoft/agent-framework/blob/ad15f10663f78219f19e401f0c4bf16355018420/dotnet/src/Microsoft.Agents.AI/Harness/FileStore/StorePaths.cs#L31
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
    internal static string NormalizeRelativePath(string path, bool isDirectory = false)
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
#if !NET8_0_OR_GREATER
#pragma warning restore MAAI001
#endif
