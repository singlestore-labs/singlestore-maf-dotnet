using Microsoft.Agents.AI;

namespace SingleStore.AgentFramework.ConformanceTests;

public sealed class SingleStoreAgentFileStoreTests : ConformanceTestBase
{
    [Fact]
    public async Task WriteThenRead_RestoresContentAsync()
    {
        using var store = new SingleStoreAgentFileStore(
            ConnectionString,
            new SingleStoreAgentFileStoreOptions { TableName = "WriteThenRead_RestoresContentAsync" });

        await store.WriteAsync("notes/todo.txt", "buy milk");

        Assert.Equal("buy milk", await store.ReadAsync("notes/todo.txt"));
    }

    [Fact]
    public async Task ReadAsync_MissingFile_ReturnsNullAsync()
    {
        using var store = new SingleStoreAgentFileStore(
            ConnectionString,
            new SingleStoreAgentFileStoreOptions { TableName = "ReadAsync_MissingFile_ReturnsNullAsync" });

        Assert.Null(await store.ReadAsync("notes/missing.txt"));
    }

    [Fact]
    public async Task WriteAsync_OverwritesExistingContentAsync()
    {
        using var store = new SingleStoreAgentFileStore(
            ConnectionString,
            new SingleStoreAgentFileStoreOptions { TableName = "WriteAsync_OverwritesExistingContentAsync" });

        await store.WriteAsync("notes/todo.txt", "first");
        await store.WriteAsync("notes/todo.txt", "second");

        Assert.Equal("second", await store.ReadAsync("notes/todo.txt"));
    }

    [Fact]
    public async Task WriteAsync_NormalizesSeparatorsAsync()
    {
        using var store = new SingleStoreAgentFileStore(
            ConnectionString,
            new SingleStoreAgentFileStoreOptions { TableName = "WriteAsync_NormalizesSeparatorsAsync" });

        await store.WriteAsync("notes\\todo.txt", "buy milk");

        Assert.Equal("buy milk", await store.ReadAsync("notes/todo.txt"));
        Assert.True(await store.FileExistsAsync("notes/todo.txt"));
    }

    [Fact]
    public async Task FileExistsAsync_ReportsStoredFileAsync()
    {
        using var store = new SingleStoreAgentFileStore(
            ConnectionString,
            new SingleStoreAgentFileStoreOptions { TableName = "FileExistsAsync_ReportsStoredFileAsync" });

        await store.WriteAsync("notes/todo.txt", "buy milk");

        Assert.True(await store.FileExistsAsync("notes/todo.txt"));
        Assert.False(await store.FileExistsAsync("notes/missing.txt"));
    }

    [Fact]
    public async Task DeleteAsync_RemovesExistingFileAsync()
    {
        using var store = new SingleStoreAgentFileStore(
            ConnectionString,
            new SingleStoreAgentFileStoreOptions { TableName = "DeleteAsync_RemovesExistingFileAsync" });

        await store.WriteAsync("notes/todo.txt", "buy milk");

        Assert.True(await store.DeleteAsync("notes/todo.txt"));
        Assert.Null(await store.ReadAsync("notes/todo.txt"));
        Assert.False(await store.FileExistsAsync("notes/todo.txt"));
    }

    [Fact]
    public async Task DeleteAsync_MissingFile_ReturnsFalseAsync()
    {
        using var store = new SingleStoreAgentFileStore(
            ConnectionString,
            new SingleStoreAgentFileStoreOptions { TableName = "DeleteAsync_MissingFile_ReturnsFalseAsync" });

        Assert.False(await store.DeleteAsync("notes/missing.txt"));
    }

    [Fact]
    public async Task ListChildrenAsync_ListsDirectChildrenAsync()
    {
        using var store = new SingleStoreAgentFileStore(
            ConnectionString,
            new SingleStoreAgentFileStoreOptions { TableName = "ListChildrenAsync_ListsDirectChildrenAsync" });

        await store.WriteAsync("readme.md", "hello");
        await store.WriteAsync("notes/todo.txt", "buy milk");
        await store.WriteAsync("notes/done.txt", "paid rent");

        FileStoreEntry[] root = (await store.ListChildrenAsync("")).ToArray();
        FileStoreEntry[] notes = (await store.ListChildrenAsync("notes")).ToArray();

        Assert.Equal([("notes", FileStoreEntry.Directory), ("readme.md", FileStoreEntry.File)], root.Select(entry => (entry.Name, entry.Type)));
        Assert.Equal([("done.txt", FileStoreEntry.File), ("todo.txt", FileStoreEntry.File)], notes.Select(entry => (entry.Name, entry.Type)).OrderBy(entry => entry.Name));
    }

    [Fact]
    public async Task ListChildrenAsync_MissingDirectory_ReturnsEmptyAsync()
    {
        using var store = new SingleStoreAgentFileStore(
            ConnectionString,
            new SingleStoreAgentFileStoreOptions { TableName = "ListChildrenAsync_MissingDirectory_ReturnsEmptyAsync" });

        Assert.Empty(await store.ListChildrenAsync("missing"));
    }

    [Fact]
    public async Task ListChildrenAsync_UnderscoreDirectory_DoesNotMatchOthersAsync()
    {
        using var store = new SingleStoreAgentFileStore(
            ConnectionString,
            new SingleStoreAgentFileStoreOptions { TableName = "ListChildrenAsync_UnderscoreDirectory_DoesNotMatchOthersAsync" });

        await store.WriteAsync("a_b/kept.txt", "kept");
        await store.WriteAsync("axb/other.txt", "other");

        FileStoreEntry[] children = (await store.ListChildrenAsync("a_b")).ToArray();

        Assert.Equal([("kept.txt", FileStoreEntry.File)], children.Select(entry => (entry.Name, entry.Type)));
    }

    [Fact]
    public async Task SearchAsync_FindsMatchingContentAsync()
    {
        using var store = new SingleStoreAgentFileStore(
            ConnectionString,
            new SingleStoreAgentFileStoreOptions { TableName = "SearchAsync_FindsMatchingContentAsync" });

        await store.WriteAsync("notes/todo.txt", "first\nalpha line\n");
        await store.WriteAsync("notes/done.txt", "nothing here");

        FileSearchResult[] results = (await store.SearchAsync("notes", "alpha", recursive: true)).ToArray();

        Assert.Equal(["todo.txt"], results.Select(result => result.FileName));
        Assert.Equal(2, Assert.Single(results).MatchingLines[0].LineNumber);
    }

    [Fact]
    public async Task SearchAsync_WithoutRecursion_SkipsNestedFilesAsync()
    {
        using var store = new SingleStoreAgentFileStore(
            ConnectionString,
            new SingleStoreAgentFileStoreOptions { TableName = "SearchAsync_WithoutRecursion_SkipsNestedFilesAsync" });

        await store.WriteAsync("docs/guide.md", "alpha");
        await store.WriteAsync("docs/deep/hidden.md", "alpha");

        FileSearchResult[] results = (await store.SearchAsync("docs", "alpha")).ToArray();

        Assert.Equal(["guide.md"], results.Select(result => result.FileName));
    }

    [Fact]
    public async Task SearchAsync_GlobPattern_FiltersFilesAsync()
    {
        using var store = new SingleStoreAgentFileStore(
            ConnectionString,
            new SingleStoreAgentFileStoreOptions { TableName = "SearchAsync_GlobPattern_FiltersFilesAsync" });

        await store.WriteAsync("notes/todo.md", "alpha");
        await store.WriteAsync("notes/todo.txt", "alpha");

        FileSearchResult[] results = (await store.SearchAsync("notes", "alpha", "*.md")).ToArray();

        Assert.Equal(["todo.md"], results.Select(result => result.FileName));
    }

    [Fact]
    public async Task FileStore_TableName_UsesTheConfiguredTableAsync()
    {
        using var custom = new SingleStoreAgentFileStore(
            ConnectionString,
            new SingleStoreAgentFileStoreOptions { TableName = "FileStore_TableName_UsesTheConfiguredTableAsync" });
        using var other = new SingleStoreAgentFileStore(
            ConnectionString,
            new SingleStoreAgentFileStoreOptions { TableName = "FileStore_TableName_UsesTheConfiguredTableAsync_Other" });

        await custom.WriteAsync("notes/todo.txt", "custom-table");

        Assert.Equal("custom-table", await custom.ReadAsync("notes/todo.txt"));
        Assert.Null(await other.ReadAsync("notes/todo.txt"));
    }
}
