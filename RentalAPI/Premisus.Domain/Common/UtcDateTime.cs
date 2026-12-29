using System;

namespace Premisus.Domain.Common;

/// <summary>
/// Normalizes PostgreSQL <c>timestamp without time zone</c> values to <see cref="DateTimeKind.Utc"/>
/// without shifting the stored clock time.
/// </summary>
public static class UtcDateTime
{
    public static DateTime SpecifyUtc(DateTime value) =>
        value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc);

    public static DateTime? SpecifyUtc(DateTime? value) =>
        value.HasValue ? SpecifyUtc(value.Value) : null;
}
