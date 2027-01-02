using Azure.Data.Tables;
using Azure.Storage.Blobs;
using Azure.Storage.Queues;

namespace ReceiptFlow.Receipts;

public sealed class StorageProbe
{
    internal TableClient Table { get; }
    internal BlobContainerClient Container { get; }
    internal QueueClient Queue { get; }

    public StorageProbe()
    {
        var connection = Environment.GetEnvironmentVariable("RF_LOCAL_STORAGE")
            ?? throw new InvalidOperationException("Missing local storage.");
        Table = new TableClient(connection, "ReceiptFlowData");
        Container = new BlobContainerClient(connection, "receiptflow-private");
        Queue = new QueueClient(Environment.GetEnvironmentVariable("RF_JOBS")
            ?? throw new InvalidOperationException("Missing work queue."), "receiptflow-work");
    }

    public async Task InitializeAsync(CancellationToken cancellation)
    {
        await Task.WhenAll(
            Table.CreateIfNotExistsAsync(cancellation),
            Container.CreateIfNotExistsAsync(cancellationToken: cancellation),
            Queue.CreateIfNotExistsAsync(cancellationToken: cancellation));
    }
}
