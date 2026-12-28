using System.Globalization;

/// <summary>Small helpers for text on screen.</summary>
public static class Words
{
    /// <summary>A count with its noun: "1 delivery", "3 deliveries". Without a plural, an s is added.</summary>
    public static string Count(long n, string one, string many = null) => $"{n.ToString("N0", CultureInfo.InvariantCulture)} {(n == 1 ? one : many ?? one + "s")}";
}
