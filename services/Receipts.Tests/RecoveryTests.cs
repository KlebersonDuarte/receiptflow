using System.Text.Json;
using Azure.Data.Tables;
using Microsoft.Extensions.Logging.Abstractions;
using ReceiptFlow.LocalAccess;
using Xunit;

namespace ReceiptFlow.Receipts.Tests;

public sealed class RecoveryTests
{
    sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Time = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Time;
    }

    readonly TestClock clock = new();
    readonly StorageProbe storage;
    readonly string owner = ReceiptStore.Owners["A"];
    ReceiptStore store;

    public RecoveryTests()
    {
        var test = Environment.GetEnvironmentVariable("RF_TEST_STORAGE");
        if (test is null || !test.Contains("AccountName=rftest;") || !test.Contains("TableEndpoint=http://127.0.0.1:"))
            throw new InvalidOperationException("Run node scripts/test-recovery.mjs with disposable storage.");
        Environment.SetEnvironmentVariable("RF_LOCAL_STORAGE", test);
        Environment.SetEnvironmentVariable("RF_JOBS", test);
        storage = new StorageProbe();
        store = new ReceiptStore(storage, clock);
    }

    async Task<Dispatch> Dequeue()
    {
        var message = (await storage.Queue.ReceiveMessageAsync()).Value;
        Assert.NotNull(message);
        await storage.Queue.DeleteMessageAsync(message.MessageId, message.PopReceipt);
        return JsonSerializer.Deserialize<Dispatch>(message.MessageText, JsonSerializerOptions.Web)!;
    }

    async Task Sweep(int seconds)
    {
        clock.Time = clock.Time.AddSeconds(seconds);
        store = new ReceiptStore(storage, clock);
        await store.Sweep(NullLogger.Instance);
    }

    [Fact]
    public async Task RecoverLostDispatchAndExpiredLeaseWithoutRevivingRetiredWork()
    {
        await storage.InitializeAsync(default);
        var bytes = Guid.NewGuid().ToByteArray();
        var (row, _) = await store.Accept(owner, bytes, "image/png");
        var id = row.RowKey[2..];
        var lost = await Dequeue();
        await Sweep(30);
        var dispatch = await Dequeue();
        var lease = Assert.IsType<Lease>(await store.Start(dispatch));
        Assert.Null(await store.Start(lost));
        Assert.Null(await store.Start(dispatch));
        await Sweep(15);
        var renewed = await store.Renew(lease.Claim);
        Assert.Equal(lease.ExpiresAt.AddSeconds(15), renewed.ExpiresAt);
        await Sweep(30);
        Assert.Equal(bytes, (await store.Source(lease.Claim)).Data.ToArray());
        await Sweep(15);
        await Assert.ThrowsAsync<ApiError>(() => store.Complete(lease.Claim, "validated"));
        var next = Assert.IsType<Lease>(await store.Start(await Dequeue()));
        Assert.Equal(2, next.Attempt);
        Assert.NotEqual(lease.Claim, next.Claim);
        var current = await store.Get(owner, id);
        await store.Remove(owner, id, ReceiptStore.Tag(current));
        await Assert.ThrowsAsync<ApiError>(() => store.Source(next.Claim));
        await Assert.ThrowsAsync<ApiError>(() => store.Complete(next.Claim, "validated"));
        var (fresh, created) = await store.Accept(owner, bytes, "image/png");
        Assert.True(created);
        Assert.NotEqual(row.RowKey, fresh.RowKey);
        await Sweep(1);
        Assert.False((await storage.Container.GetBlobClient(row.GetString("Blob")).ExistsAsync()).Value);
        Assert.True((await storage.Container.GetBlobClient(fresh.GetString("Blob")).ExistsAsync()).Value);
        await Dequeue();
        await store.Remove(owner, fresh.RowKey[2..], ReceiptStore.Tag(fresh));
    }

    [Fact]
    public async Task ExpireAtTheExactDeadlineAndReclaimOnlyAbandonedBytes()
    {
        await storage.InitializeAsync(default);
        var blob = storage.Container.GetBlobClient(Guid.NewGuid().ToString("N"));
        await blob.UploadAsync(BinaryData.FromString("synthetic"));
        await storage.Table.AddEntityAsync(new TableEntity(owner, "x!20270101120001000000!orphan!test!task")
        {
            ["Blob"] = blob.Name
        });
        var bytes = Guid.NewGuid().ToByteArray();
        var (row, _) = await store.Accept(owner, bytes, "image/png");
        var id = row.RowKey[2..];
        var lease = Assert.IsType<Lease>(await store.Start(await Dequeue()));
        await store.Complete(lease.Claim, "validated");
        await Assert.ThrowsAsync<ApiError>(() => store.Complete(lease.Claim, "corrupt"));
        await Sweep(1);
        Assert.False((await blob.ExistsAsync()).Value);
        clock.Time = row.GetDateTimeOffset("Expires")!.Value.AddTicks(-1);
        Assert.False((await store.Accept(owner, bytes, "image/png")).Created);
        clock.Time = clock.Time.AddTicks(1);
        Assert.Equal(404, (await Assert.ThrowsAsync<ApiError>(() => store.Get(owner, id))).Status);
        await Sweep(0);
        await Sweep(15);
        Assert.False((await storage.Container.GetBlobClient(row.GetString("Blob")).ExistsAsync()).Value);
    }

    [Fact]
    public async Task StopAfterFiveTransientFailures()
    {
        await storage.InitializeAsync(default);
        var (row, _) = await store.Accept(owner, Guid.NewGuid().ToByteArray(), "application/pdf");
        for (var attempt = 1; attempt <= 5; attempt++)
        {
            var lease = Assert.IsType<Lease>(await store.Start(await Dequeue()));
            Assert.Equal(attempt, lease.Attempt);
            await store.Complete(lease.Claim, "temporary");
            await Sweep(90);
        }
        Assert.Null((await storage.Queue.ReceiveMessageAsync()).Value);
        Assert.Equal("failed", (await store.Get(owner, row.RowKey[2..])).GetString("State"));
    }
}
