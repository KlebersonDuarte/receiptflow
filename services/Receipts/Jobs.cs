using System.Text.Json;
using Azure;
using Azure.Data.Tables;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;
using ReceiptFlow.LocalAccess;

namespace ReceiptFlow.Receipts;

public sealed class Recovery(ReceiptStore store, ILogger<Recovery> log)
{
    [Function("RecoverWork")]
    public Task Run([TimerTrigger("*/15 * * * * *")] TimerInfo timer) => store.Sweep(log);
}

public sealed partial class ReceiptStore
{
    internal async Task Sweep(ILogger log)
    {
        foreach (var owner in Owners.Values)
        foreach (var prefix in new[] { "x!", "w!" })
        {
            var end = prefix + Due(Now) + "~";
            var query = TableClient.CreateQueryFilter(
                $"PartitionKey eq {owner} and RowKey ge {prefix} and RowKey lt {end}");
            await foreach (var task in storage.Table.QueryAsync<TableEntity>(query))
            {
                try
                {
                    var parts = task.RowKey.Split('!');
                    if (prefix == "w!")
                    {
                        if (await Read(owner, "j!" + parts[2]) is { } job)
                            await DispatchWork(job, task.RowKey);
                    }
                    else if (parts[2] == "source")
                    {
                        var receipt = await Read(owner, "r!" + parts[3]);
                        if (receipt != null && !Live(receipt)) await Retire(receipt);
                    }
                    else await Release(task);
                }
                catch (Exception ex) when (ex is RequestFailedException or ApiError)
                {
                    log.LogWarning("Deferred lifecycle work to the next sweep");
                }
            }
        }
    }

    static ApiError Stale() => new(409, "staleClaim");
    static (string Owner, string Id) Locate(string reference, string generation)
    {
        if (reference is not { Length: 64 } || !Guid.TryParseExact(reference[32..], "N", out _)
            || generation != Generation || !Owners.ContainsValue("o!" + reference[..32])) throw Stale();
        return ("o!" + reference[..32], reference[32..]);
    }

    async Task<List<TableTransactionAction>> MoveWake(TableEntity job, DateTimeOffset? due)
    {
        var owner = job.PartitionKey;
        var old = job.GetString("Wake") ?? throw Stale();
        var wake = await Read(owner, old) ?? throw Stale();
        var actions = new List<TableTransactionAction>();
        if (due is null) job.Remove("Wake");
        else
        {
            var next = $"w!{Due(due.Value)}!{job.RowKey[2..]}";
            if (next == old) return actions;
            job["Wake"] = next;
            actions.Add(Add(new TableEntity(owner, next)));
        }
        actions.Add(Delete(wake));
        return actions;
    }

    async Task DispatchWork(TableEntity job, string key)
    {
        if (job.GetString("Wake") != key || job.GetDateTimeOffset("Until") > Now) return;
        var owner = job.PartitionKey;
        var id = job.RowKey[2..];
        var receipt = await Read(owner, "r!" + id);
        if (!Live(receipt)) return;
        if (job.GetInt32("Attempts") >= 5)
        {
            await Finish(job, receipt!, "temporary", expired: true);
            return;
        }
        var actions = await MoveWake(job, Now.AddSeconds(30));
        job["Phase"] = "queued";
        job.Remove("Claim");
        job.Remove("Until");
        // Keep queued hints usable during a backlog. The first claim fences all copies.
        if (job.GetInt32("Attempts") > 0) job["Dispatch"] = Id();
        actions.Add(Update(job));
        if (!await Commit(actions.ToArray())) return;
        var message = new Dispatch(1, owner[2..] + id, Generation, job.GetString("Dispatch"), job.GetString("Correlation"));
        await storage.Queue.SendMessageAsync(JsonSerializer.Serialize(message, JsonSerializerOptions.Web));
    }

    internal async Task<Lease?> Start(Dispatch dispatch)
    {
        if (dispatch.Version != 1) return null;
        var (owner, id) = Locate(dispatch.WorkRef, dispatch.Generation);
        var job = await Read(owner, "j!" + id);
        if (job is null || job.GetString("Phase") != "queued" ||
            job.GetString("Dispatch") != dispatch.DispatchId || job.GetString("Correlation") != dispatch.CorrelationId)
            return null;
        var receipt = await Read(owner, "r!" + id);
        if (receipt is null || !Live(receipt)) return null;
        var attempt = job.GetInt32("Attempts")!.Value + 1;
        if (attempt > 5) return null;
        var lease = new Lease(new Claim(dispatch.WorkRef, Generation, Id()), Now.AddSeconds(45), attempt, "extract");
        var actions = await MoveWake(job, lease.ExpiresAt);
        job["Claim"] = lease.Claim.ClaimId;
        job["Until"] = lease.ExpiresAt;
        job["Attempts"] = receipt["Attempts"] = attempt;
        job["Phase"] = receipt["State"] = "processing";
        receipt["Version"] = Id();
        receipt.Remove("Code");
        receipt.Remove("RetryAt");
        actions.AddRange([Update(job), Update(receipt), await Advance(owner)]);
        if (!Live(receipt) || !await Commit(actions.ToArray())) return null;
        return lease;
    }

    async Task<(TableEntity Job, TableEntity Receipt)> Current(Claim claim)
    {
        var (owner, id) = Locate(claim.WorkRef, claim.Generation);
        var job = await Read(owner, "j!" + id);
        var receipt = await Read(owner, "r!" + id);
        if (!Live(receipt) || job is null || job.GetString("Phase") != "processing" ||
            job.GetString("Claim") != claim.ClaimId || !(job.GetDateTimeOffset("Until") > Now)) throw Stale();
        return (job, receipt!);
    }

    internal async Task<Lease> Renew(Claim claim)
    {
        var (job, receipt) = await Current(claim);
        var lease = new Lease(claim, Now.AddSeconds(45), job.GetInt32("Attempts")!.Value, "extract");
        var actions = await MoveWake(job, lease.ExpiresAt);
        if (!Live(receipt) || job.GetDateTimeOffset("Until") <= Now) throw Stale();
        job["Until"] = lease.ExpiresAt;
        actions.Add(Update(job));
        if (!await Commit(actions.ToArray())) throw Stale();
        return lease;
    }

    internal async Task<(string Type, BinaryData Data)> Source(Claim claim)
    {
        var (_, receipt) = await Current(claim);
        var blob = storage.Container.GetBlobClient(receipt.GetString("Blob"));
        var bytes = await blob.DownloadContentAsync();
        await Current(claim);
        return (receipt.GetString("Type"), bytes.Value.Content);
    }

    internal async Task Complete(Claim claim, string code)
    {
        for (var i = 0; i < 10; i++)
        {
            var (job, receipt) = await Current(claim);
            if (await Finish(job, receipt, code)) return;
        }
        throw Busy();
    }

    async Task<bool> Finish(TableEntity job, TableEntity receipt, string code, bool expired = false)
    {
        var attempts = job.GetInt32("Attempts")!.Value;
        var retry = code == "temporary" && attempts < 5;
        var state = retry ? "retryScheduled" : code == "validated" ? "needsReview" : "failed";
        DateTimeOffset? due = retry ? Now.AddSeconds(5 << (attempts - 1)) : null;
        var actions = await MoveWake(job, due);
        var until = job.GetDateTimeOffset("Until");
        job.Remove("Claim");
        job.Remove("Until");
        job["Phase"] = receipt["State"] = state;
        receipt["Code"] = code;
        receipt["Version"] = Id();
        if (due.HasValue) receipt["RetryAt"] = due.Value;
        actions.AddRange([Update(job), Update(receipt), await Advance(job.PartitionKey)]);
        if (!Live(receipt) || (!expired && until <= Now)) throw Stale();
        return await Commit(actions.ToArray());
    }
}
