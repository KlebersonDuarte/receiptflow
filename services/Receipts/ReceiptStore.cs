using System.Security.Cryptography;
using System.Text;
using Azure;
using Azure.Data.Tables;
using ReceiptFlow.LocalAccess;

namespace ReceiptFlow.Receipts;

public sealed class ApiError(int status, string code) : Exception(code)
{
    public int Status => status;
    public string Code => Message;
}

public sealed partial class ReceiptStore(StorageProbe storage, TimeProvider clock)
{
    // Stable synthetic partitions survive rotation of the local credentials.
    internal static readonly Dictionary<string, string> Owners = new()
    {
        ["A"] = "o!ab392b1db37e42cebaba5aabc8b6d019",
        ["B"] = "o!8afce029d9294834bb4765d11365491d"
    };
    const string Generation = "00000000000000000001";
    DateTimeOffset Now => clock.GetUtcNow();
    static string Id() => Guid.NewGuid().ToString("N");
    static string Due(DateTimeOffset time) => time.UtcDateTime.ToString("yyyyMMddHHmmssffffff");
    static string TaskKey(DateTimeOffset due, string kind, string id) => $"x!{Due(due)}!{kind}!{id}!{Id()}";
    static TableTransactionAction Add(TableEntity row) => new(TableTransactionActionType.Add, row);
    static TableTransactionAction Update(TableEntity row) => new(TableTransactionActionType.UpdateReplace, row, row.ETag);
    static TableTransactionAction Delete(TableEntity row) => new(TableTransactionActionType.Delete, row, row.ETag);
    static bool Conflict(RequestFailedException ex) => ex.Status is 404 or 409 or 412;
    static ApiError Busy() => new(503, "storageBusy");

    async Task<TableEntity?> Read(string owner, string key)
    {
        var result = await storage.Table.GetEntityIfExistsAsync<TableEntity>(owner, key);
        return result.HasValue ? result.Value : null;
    }

    async Task<TableTransactionAction> Advance(string owner)
    {
        var head = await Read(owner, "head");
        if (head is null) return Add(new TableEntity(owner, "head") { ["Revision"] = 1L });
        head["Revision"] = head.GetInt64("Revision")!.Value + 1;
        return Update(head);
    }

    async Task<bool> Commit(params TableTransactionAction[] actions)
    {
        try
        {
            await storage.Table.SubmitTransactionAsync(actions);
            return true;
        }
        catch (RequestFailedException ex) when (Conflict(ex)) { return false; }
    }

    bool Live(TableEntity? receipt) => receipt?.GetDateTimeOffset("Expires") > Now;
    internal static string Tag(TableEntity receipt) => "\"" + receipt.GetString("Version") + "\"";
    internal static object Tracking(TableEntity receipt) => new
    {
        receiptId = receipt.RowKey[2..], state = receipt.GetString("State"),
        acceptedAt = receipt.GetDateTimeOffset("Accepted"), sourceExpiresAt = receipt.GetDateTimeOffset("Expires")
    };

    internal async Task<(TableEntity Receipt, bool Created)> Accept(string owner, byte[] input, string type)
    {
        using var fingerprint = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        fingerprint.AppendData(Encoding.ASCII.GetBytes("receiptflow:file:v1:" + owner + ":"));
        fingerprint.AppendData(input);
        var markerKey = "f!" + Convert.ToHexStringLower(fingerprint.GetHashAndReset());
        var id = Id();
        var blob = storage.Container.GetBlobClient(Id());
        TableEntity? orphan = null;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var marker = await Read(owner, markerKey);
            if (marker != null)
            {
                var current = await Read(owner, "r!" + marker.GetString("ReceiptId"));
                if (current is null) continue;
                if (!Live(current))
                {
                    await Retire(current);
                    continue;
                }
                if (orphan != null && current.RowKey != "r!" + id)
                    await Release(orphan);
                return (current, false);
            }

            if (orphan is null)
            {
                var key = TaskKey(Now.AddMinutes(5), "orphan", id);
                await storage.Table.AddEntityAsync(new TableEntity(owner, key) { ["Blob"] = blob.Name });
                orphan = await Read(owner, key) ?? throw Busy();
                await blob.UploadAsync(BinaryData.FromBytes(input), overwrite: false);
            }

            var now = Now;
            var expires = now.AddHours(24);
            var source = TaskKey(expires, "source", id);
            var receipt = new TableEntity(owner, "r!" + id)
            {
                ["Accepted"] = now, ["Expires"] = expires, ["State"] = "queued",
                ["Version"] = Id(), ["Source"] = source, ["Blob"] = blob.Name,
                ["Type"] = type, ["Marker"] = markerKey, ["Attempts"] = 0
            };
            var wake = new TableEntity(owner, $"w!{Due(now)}!{id}");
            var job = new TableEntity(owner, "j!" + id)
            {
                ["Generation"] = Generation, ["Dispatch"] = Id(), ["Correlation"] = Id(),
                ["Wake"] = wake.RowKey, ["Attempts"] = 0, ["Phase"] = "queued"
            };
            if (!await Commit(await Advance(owner), Delete(orphan), Add(receipt), Add(job), Add(wake),
                Add(new TableEntity(owner, markerKey) { ["ReceiptId"] = id }),
                Add(new TableEntity(owner, source) { ["Blob"] = blob.Name }))) continue;
            try
            {
                if (await Read(owner, job.RowKey) is { } saved) await DispatchWork(saved, wake.RowKey);
            }
            catch (Exception ex) when (ex is RequestFailedException or ApiError)
            {
                // The committed wake remains recoverable.
            }
            return (receipt, true);
        }
        throw Busy();
    }

    internal async Task<TableEntity> Get(string owner, string id)
    {
        var receipt = await Read(owner, "r!" + id);
        return Live(receipt) ? receipt! : throw new ApiError(404, "notFound");
    }

    internal async Task Remove(string owner, string id, string? tag)
    {
        for (var n = 0; n < 10; n++)
        {
            var receipt = await Get(owner, id);
            if (tag is null) throw new ApiError(428, "versionRequired");
            if (tag != Tag(receipt)) throw new ApiError(412, "staleView");
            if (await Retire(receipt)) return;
        }
        throw Busy();
    }

    async Task<bool> Retire(TableEntity receipt)
    {
        var owner = receipt.PartitionKey;
        var id = receipt.RowKey[2..];
        var marker = await Read(owner, receipt.GetString("Marker"));
        var source = await Read(owner, receipt.GetString("Source"));
        var job = await Read(owner, "j!" + id);
        if (source is null || marker?.GetString("ReceiptId") != id || job is null) return false;
        var actions = new List<TableTransactionAction>
        {
            await Advance(owner), Delete(receipt), Delete(marker), Delete(source), Delete(job),
            Add(new TableEntity(owner, TaskKey(Now, "purge", id)) { ["Blob"] = receipt.GetString("Blob") })
        };
        if (job.GetString("Wake") is string key)
        {
            var wake = await Read(owner, key);
            if (wake is null) return false;
            actions.Add(Delete(wake));
        }
        return await Commit(actions.ToArray());
    }

    async Task Release(TableEntity task)
    {
        if (task.RowKey.Contains("!orphan!"))
        {
            // Win the race against acceptance before deleting any staged bytes.
            var purge = new TableEntity(task.PartitionKey, TaskKey(Now, "purge", task.RowKey.Split('!')[3]))
            {
                ["Blob"] = task.GetString("Blob")
            };
            if (!await Commit(Delete(task), Add(purge))) return;
            task = await Read(task.PartitionKey, purge.RowKey) ?? throw Busy();
        }
        await storage.Container.GetBlobClient(task.GetString("Blob")).DeleteIfExistsAsync();
        await Commit(Delete(task));
    }
}
