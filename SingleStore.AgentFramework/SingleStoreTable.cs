using Microsoft.Extensions.VectorData;
using SingleStore.SemanticKernel;
using SingleStoreConnector;

namespace SingleStore.AgentFramework;

internal sealed class SingleStoreTable<TRecord> : IDisposable
    where TRecord : class
{
    private readonly SingleStoreVectorStore _vectorStore;
    private readonly SemaphoreSlim _collectionInitializationLock = new(1, 1);
    private volatile bool _collectionInitialized;
    private readonly VectorStoreCollection<string, TRecord> _collection;

    public SingleStoreTable(string connectionString, string tableName)
    {
        _vectorStore = new SingleStoreVectorStore(Utils.AddConnectionAttributes(connectionString));
        _collection = _vectorStore.GetCollection<string, TRecord>(tableName);
    }

    public async Task<VectorStoreCollection<string, TRecord>> GetCollectionAsync(CancellationToken cancellationToken = default)
    {
        if (_collectionInitialized)
        {
            return _collection;
        }

        await _collectionInitializationLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_collectionInitialized)
            {
                return _collection;
            }

            await _collection.EnsureCollectionExistsAsync(cancellationToken).ConfigureAwait(false);
            _collectionInitialized = true;
            
            return _collection;
        }
        finally
        {
            _collectionInitializationLock.Release();
        }
    }

    public async ValueTask<SingleStoreConnection> OpenConnectionAsync(CancellationToken cancellationToken = default)
    {
        var collection = await GetCollectionAsync(cancellationToken).ConfigureAwait(false);
        var dataSource = (SingleStoreDataSource)collection.GetService(typeof(SingleStoreDataSource))!;
        return await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<string> GetSqlTableNameAsync(CancellationToken cancellationToken = default)
    {
        var collection = await GetCollectionAsync(cancellationToken).ConfigureAwait(false);
        var metadata = (VectorStoreCollectionMetadata)collection.GetService(typeof(VectorStoreCollectionMetadata))!;
        return $"{Utils.QuoteIdentifier(metadata.VectorStoreName!)}.{Utils.QuoteIdentifier(metadata.CollectionName!)}";
    }

    public void Dispose()
    {
        _collectionInitializationLock.Dispose();
        _collection.Dispose();
        _vectorStore.Dispose();
    }
}
