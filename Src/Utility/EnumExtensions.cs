namespace LedgerAndroid.Src.Utility;

using LedgerAndroid.Src.Models;

public static class EnumExtensions
{
    public static string ToDisplayString(this PaymentStatus status)
    {
        return status switch
        {
            PaymentStatus.Paid => "Paid",
            PaymentStatus.NotRecorded => "Not Recorded",
            _ => "Unknown"
        };
    }

    public static string ToDisplayString(this DeliveryStatus status)
    {
        return status switch
        {
            DeliveryStatus.Delivered => "Delivered",
            DeliveryStatus.NotDelivered => "Not Delivered",
            _ => "Unknown"
        };
    }

    public static string ToDisplayString(this GrnRequired grn)
    {
        return grn switch
        {
            GrnRequired.Yes => "Yes",
            GrnRequired.No => "No",
            _ => "Unknown"
        };
    }

    public static string ToDisplayString(this Role role)
    {
        return role switch
        {
            Role.Admin => "Admin",
            Role.Salesperson => "Salesperson",
            _ => "Unknown"
        };
    }
}