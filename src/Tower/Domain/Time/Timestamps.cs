using System.Globalization;

namespace MeOwVERsE.Tower.Domain.Time;

/// <summary>
/// The formatting of the instants the tower writes.
/// The tower writes every instant in the ISO 8601 UTC form with milliseconds: 2026-12-14T00:00:00.000Z.
/// The same form is written into the ledger, into the leases and into the responses, so that a
/// client of the tower and a client of the PHP tower read the same strings.
/// </summary>
public static class Timestamps
{
    /// <summary>The format of an instant: ISO 8601 UTC with milliseconds.</summary>
    public const string InstantFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";

    /// <summary>Writes an instant in the form the tower uses.</summary>
    public static string Format(DateTimeOffset instant) =>
        instant.ToUniversalTime().ToString(InstantFormat, CultureInfo.InvariantCulture);

    /// <summary>Reads an instant the tower wrote.</summary>
    public static DateTimeOffset Parse(string text) =>
        DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal
            | DateTimeStyles.AdjustToUniversal);

    /// <summary>
    /// The identity of an entry the tower creates on its own. The identity is a version 4 UUID
    /// in the canonical lowercase hyphenated form.
    /// </summary>
    public static string NewUuid() => Guid.NewGuid().ToString("D");
}
