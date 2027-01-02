using Azure.Data.Tables;

namespace ReceiptFlow.Receipts;

internal record HistoryQuery(DateOnly? From, DateOnly? To, string? Merchant, string? Category,
    string? State, bool? IncludeUndated, int Limit = 25, string? Cursor = null)
{
    public void Validate()
    {
        if (From > To || Merchant?.Trim().Length is 0 or > 240 || Category?.Trim().Length is 0 or > 80 ||
            State is not (null or "queued" or "processing" or "retryScheduled" or "needsReview" or "failed"
                or "investigationRequired" or "confirmed") || Limit is < 1 or > 100 || Cursor?.Length is 0 or > 2048)
            throw new ApiError(400, "invalidFilter");
    }

    // Until extraction, every purchase field is unknown.
    public bool Includes(TableEntity row) =>
        (State is null || row.GetString("State") == State) && Merchant is null && Category is null &&
        (IncludeUndated ?? (From is null && To is null));
}

public sealed partial class ReceiptStore
{
    sealed record Page(string Owner, HistoryQuery Filters, long Revision, int Offset, DateTimeOffset Deadline);
    readonly Dictionary<string, Page> pages = new();

    async Task<long> Revision(string owner) => (await Read(owner, "head"))?.GetInt64("Revision") ?? 0;

    internal async Task<object> Search(string owner, HistoryQuery query)
    {
        query.Validate();
        var revision = await Revision(owner);
        var filters = query with { Cursor = null };
        var offset = 0;
        if (query.Cursor != null)
        {
            Page? page;
            lock (pages) page = pages.GetValueOrDefault(query.Cursor);
            if (page is null || page.Owner != owner || page.Filters != filters ||
                page.Revision != revision || page.Deadline <= Now) throw new ApiError(409, "historyChanged");
            offset = page.Offset;
        }
        var selection = TableClient.CreateQueryFilter(
            $"PartitionKey eq {owner} and RowKey ge 'r!' and RowKey lt 'r~'");
        var rows = new List<TableEntity>();
        await foreach (var row in storage.Table.QueryAsync<TableEntity>(selection))
            if (Live(row) && query.Includes(row)) rows.Add(row);

        var items = rows.OrderByDescending(row => row.GetDateTimeOffset("Accepted"))
            .ThenByDescending(row => row.RowKey, StringComparer.Ordinal)
            .Skip(offset).Take(query.Limit).Select(row => new
            {
                tracking = Tracking(row), merchant = (string?)null, purchaseDate = (string?)null,
                category = (string?)null, amountCents = (string?)null
            }).ToArray();

        var deadline = rows.Min(row => row.GetDateTimeOffset("Expires")) ?? DateTimeOffset.MaxValue;
        if (await Revision(owner) != revision || deadline <= Now) throw new ApiError(409, "historyChanged");
        string? nextCursor = null;
        if (offset + items.Length < rows.Count)
        {
            nextCursor = Id();
            lock (pages)
            {
                if (pages.Count >= 1024) pages.Remove(pages.MinBy(p => p.Value.Deadline).Key);
                var until = Now.AddMinutes(5);
                pages[nextCursor] = new Page(owner, filters, revision, offset + items.Length,
                    deadline < until ? deadline : until);
            }
        }
        return new { items, count = rows.Count, nextCursor };
    }

    internal static object Detail(TableEntity row)
    {
        var state = row.GetString("State");
        var code = row.GetString("Code");
        var pending = state is "queued" or "processing" or "retryScheduled";
        var job = new Dictionary<string, object>
        {
            ["generation"] = Generation, ["attempts"] = row.GetInt32("Attempts")!.Value,
            ["retryEligible"] = false,
            ["nextAction"] = pending ? "wait" : state == "needsReview" ? "review" : "replace"
        };
        if (code != null) job["code"] = code;
        if (row.GetDateTimeOffset("RetryAt") is { } next) job["nextAttemptAt"] = next;
        return new
        {
            tracking = Tracking(row), job, correctionOpen = false,
            sourceStatus = pending || code == "temporary" ? "quarantined" : state == "failed" ? "rejected" : "available",
            deleteImpact = new { removedCents = "0", stopsWork = pending }
        };
    }
}
