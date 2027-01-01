# ReceiptFlow API contracts

[openapi.yaml](openapi.yaml) is the implementation baseline for the proposed API. The draft suffix identifies a pre-implementation contract. The relative base path is `/api/v1`.

## Two callers

The owner interface uses a delegated identity. Receipts derives the owner from that identity and rejects caller-selected ownership. Expired sessions require authentication. Unknown and inaccessible records have the same response.

The processor uses a separate application identity on `/internal/` routes. A current job claim is required to read quarantined input or submit a proposal. The processor cannot post spending. Only the owner can confirm a saved review.

## Replay and consistency

| Action | Expected result |
| --- | --- |
| Submit a synthetic JPEG, PNG or PDF | Return 202 after durable acceptance. Repeating the same retained file for the same owner returns 200 and the existing reference. |
| Edit a review | Require a current strong ETag. Reject stale edits with 412 and missing preconditions with 428. |
| Confirm a saved version | Check the displayed amount, category and unresolved decisions. Repeating a successful confirmation adds zero to spending. |
| Correct a purchase | Keep the active posting until reconfirmation, then replace its contribution atomically. |
| Export spending | Reuse the summary filters and snapshot. Reject a changed selection instead of mixing report revisions. |

Exact BRL cents travel as decimal strings. For example, `"2890"` represents R$ 28,90. Dates represent the local purchase day. Unknown values remain distinct from zero.

Source evidence and unconfirmed work expire 24 hours after acceptance. Confirmed records expire 30 days after first confirmation. Replays and edits do not extend these deadlines. Deletion revokes access immediately and queues physical cleanup.

## Contract changes

Keep the specification self-contained and examples synthetic. Review the affected owner and processor operations, update the corresponding examples and run the [contract checks](../README.md#validate-the-api-contract). Runtime behavior, authorization and storage guarantees require later integration tests.
