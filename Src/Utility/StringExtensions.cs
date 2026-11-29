namespace LedgerAndroid.Src.Utility;

using LedgerAndroid.Src.Models;

public static class StringExtensions
{
    public static string Normalize(this string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;
        return value.Trim().ToUpperInvariant();
    }

    public static DeliveryStatus ToDeliveryStatus(this string rawValue)
    {
        // Call static Normalize directly; rawValue.Normalize() resolves to System.String.Normalize() (Unicode NFC) instead of trimming/uppercasing.
        var normalized = Normalize(rawValue);

        // Delivered variants
        if (normalized == "YES" ||
            normalized == "VERIFIED AT HOME" ||
            normalized == "DELIVERED" ||
            normalized == "Y" ||
            normalized == "TRUE" ||
            normalized == "1")
            return DeliveryStatus.Delivered;

        // Not Delivered variants
        if (normalized == "NO" ||
            normalized == "NOT DELIVERED" ||
            normalized == "N" ||
            normalized == "FALSE" ||
            normalized == "0")
            return DeliveryStatus.NotDelivered;

        return DeliveryStatus.Unknown;
    }

    public static GrnRequired ToGrnRequired(this string rawValue)
    {
        // Call static Normalize directly; rawValue.Normalize() resolves to System.String.Normalize() (Unicode NFC) instead of trimming/uppercasing.
        var normalized = Normalize(rawValue);

        // Yes variants
        if (normalized == "YES" ||
            normalized == "Y" ||
            normalized == "YSE" || // Common typo
            normalized == "TRUE" ||
            normalized == "1")
            return GrnRequired.Yes;

        // No variants
        if (normalized == "NO" ||
            normalized == "N" ||
            normalized == "N0" || // Common typo (zero instead of O)
            normalized == "FALSE" ||
            normalized == "0")
            return GrnRequired.No;

        return GrnRequired.Unknown;
    }

    public static decimal ToDecimal(this string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return 0m;

        var cleaned = value.Trim().Replace(",", "");
        if (decimal.TryParse(cleaned, out var result))
            return result;

        return 0m;
    }

    public static decimal? ToNullableDecimal(this string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var cleaned = value.Trim().Replace(",", "");
        if (decimal.TryParse(cleaned, out var result))
            return result;

        return null;
    }

    public static bool IsEmpty(this string? value)
    {
        return string.IsNullOrWhiteSpace(value);
    }
}