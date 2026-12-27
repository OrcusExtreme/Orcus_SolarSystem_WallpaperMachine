using System.Globalization;
using System.Text.Json;

namespace OrcusSolarSystemWallpaperMachine.Ephemeris.Time;

/// <summary>ΔAT = TAI − UTC 표. 마지막 항목 이후는 마지막 값을 유지한다.</summary>
public sealed class LeapSecondTable
{
    private readonly double[] _jdUtc;
    private readonly int[] _deltaAt;

    public LeapSecondTable(IEnumerable<(DateOnly Utc, int DeltaAt)> entries)
    {
        var sorted = entries.OrderBy(e => e.Utc).ToArray();
        if (sorted.Length == 0)
            throw new ArgumentException("윤초표가 비어 있습니다.", nameof(entries));
        _jdUtc = [.. sorted.Select(e => TimeScales.ToJulianDate(new DateTimeOffset(e.Utc, TimeOnly.MinValue, TimeSpan.Zero)))];
        _deltaAt = [.. sorted.Select(e => e.DeltaAt)];
    }

    /// <summary>표의 첫 항목(1972-01-01). 그 이전은 UTC가 현재 정의와 다르다.</summary>
    public double FirstJdUtc => _jdUtc[0];

    public int DeltaAt(double jdUtc)
    {
        int i = Array.BinarySearch(_jdUtc, jdUtc);
        if (i < 0)
            i = ~i - 1;
        return _deltaAt[Math.Max(i, 0)];
    }

    public static LeapSecondTable Parse(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        return new LeapSecondTable(doc.RootElement.GetProperty("entries").EnumerateArray().Select(e => (
            DateOnly.ParseExact(e.GetProperty("utc").GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture),
            e.GetProperty("deltaAt").GetInt32())));
    }
}
