namespace ReceiptFlow.LocalAccess;

public record Dispatch(int Version, string WorkRef, string Generation, string DispatchId, string CorrelationId);
public record Claim(string WorkRef, string Generation, string ClaimId);
public record Lease(Claim Claim, DateTimeOffset ExpiresAt, int Attempt, string Action);
public record Failure(Claim Claim, string Code);
