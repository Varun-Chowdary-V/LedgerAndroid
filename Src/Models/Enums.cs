namespace LedgerAndroid.Src.Models;

public enum Role
{
    Admin,
    Salesperson
}

public enum PaymentStatus
{
    Paid,
    NotRecorded
}

public enum DeliveryStatus
{
    Delivered,
    NotDelivered,
    Unknown
}

public enum GrnRequired
{
    Yes,
    No,
    Unknown
}