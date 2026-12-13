namespace Conbase.Domain;

public static class AcceptanceStatus
{
    public const string Draft = "DRAFT";
    public const string PendingApproval = "PENDING_APPROVAL";
    public const string Approved = "APPROVED";
    public const string Rejected = "REJECTED";
    public const string Cancelled = "CANCELLED";
    public static readonly string[] All = [Draft, PendingApproval, Approved, Rejected, Cancelled];
}

/// <summary>
/// Payment claim (hồ sơ thanh toán). PAYABLE claims (subcontractor / supplier) are certified by our own approval;
/// RECEIVABLE claims (to the investor) are SUBMITTED after internal approval and CERTIFIED when the investor's certification is recorded.
/// </summary>
public static class ClaimStatus
{
    public const string Draft = "DRAFT";
    public const string PendingApproval = "PENDING_APPROVAL";
    public const string Submitted = "SUBMITTED";
    public const string Certified = "CERTIFIED";
    public const string Rejected = "REJECTED";
    public const string Cancelled = "CANCELLED";
    public static readonly string[] All = [Draft, PendingApproval, Submitted, Certified, Rejected, Cancelled];
}

public static class PayableStatus
{
    public const string Open = "OPEN";
    public const string PartiallyPaid = "PARTIALLY_PAID";
    public const string Paid = "PAID";
    public const string Cancelled = "CANCELLED";
    public static readonly string[] All = [Open, PartiallyPaid, Paid, Cancelled];
    public static string For(decimal amount, decimal paid) => paid <= 0 ? Open : paid >= amount ? Paid : PartiallyPaid;
}

public static class ReceivableStatus
{
    public const string Open = "OPEN";
    public const string PartiallyReceived = "PARTIALLY_RECEIVED";
    public const string Received = "RECEIVED";
    public const string Cancelled = "CANCELLED";
    public static readonly string[] All = [Open, PartiallyReceived, Received, Cancelled];
    public static string For(decimal amount, decimal received) => received <= 0 ? Open : received >= amount ? Received : PartiallyReceived;
}

public static class PaymentPlanStatus
{
    public const string Draft = "DRAFT";
    public const string PendingApproval = "PENDING_APPROVAL";
    public const string Approved = "APPROVED";
    public const string Rejected = "REJECTED";
    public const string Executing = "EXECUTING";
    public const string Closed = "CLOSED";
    public const string Cancelled = "CANCELLED";
    public static readonly string[] All = [Draft, PendingApproval, Approved, Rejected, Executing, Closed, Cancelled];
}

/// <summary>
/// Payment order (lệnh chi). The system never assumes a transfer happened: CONFIRMED is reached only when a user with pay.order.confirm records the
/// bank's reference (or an authorised bank integration reports it). FAILED / CANCELLED orders leave the plan line open for a new order.
/// </summary>
public static class PaymentOrderStatus
{
    public const string Created = "CREATED";
    public const string SentToBank = "SENT_TO_BANK";
    public const string Confirmed = "CONFIRMED";
    public const string Failed = "FAILED";
    public const string Cancelled = "CANCELLED";
    public static readonly string[] All = [Created, SentToBank, Confirmed, Failed, Cancelled];
    public static readonly string[] Pending = [Created, SentToBank];
}

public static class BudgetStatus
{
    public const string Draft = "DRAFT";
    public const string PendingApproval = "PENDING_APPROVAL";
    public const string Approved = "APPROVED";
    public const string Rejected = "REJECTED";
    public const string Superseded = "SUPERSEDED";
    public static readonly string[] All = [Draft, PendingApproval, Approved, Rejected, Superseded];
}
