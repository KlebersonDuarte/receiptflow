using Azure.Data.Tables;
using Azure.Storage.Blobs;
using Azure.Storage.Queues;

namespace ReceiptFlow.Receipts;

public sealed class StorageProbe
{
    private readonly TableClient table;
    private readonly BlobContainerClient container;
    private readonly QueueClient queue;

    public StorageProbe()
    {
        var connection = Environment.GetEnvironmentVariable("RF_LOCAL_STORAGE")
            ?? throw new InvalidOperationException("Missing local storage.");
        table = new TableClient(connection, "ReceiptFlowData");
        container = new BlobContainerClient(connection, "receiptflow-private");
        queue = new QueueClient(connection, "receiptflow-work");
    }

    public async Task InitializeAsync(CancellationToken cancellation)
    {
        await Task.WhenAll(
            table.CreateIfNotExistsAsync(cancellation),
            container.CreateIfNotExistsAsync(cancellationToken: cancellation),
            queue.CreateIfNotExistsAsync(cancellationToken: cancellation));
    }
}
