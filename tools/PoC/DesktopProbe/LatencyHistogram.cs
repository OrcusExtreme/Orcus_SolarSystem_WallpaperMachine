using System.Diagnostics;

namespace DesktopProbe;

/// <summary>1µs 간격의 지연 분포. 콜백 안에서 쓰므로 기록할 때 메모리를 할당하지 않는다.</summary>
internal sealed class LatencyHistogram
{
    private readonly long[] _buckets = new long[20_001]; // 마지막 칸은 20ms 이상

    public long Count { get; private set; }

    public double MaxMicroseconds { get; private set; }

    public void Add(long startTimestamp) => AddMicroseconds(Stopwatch.GetElapsedTime(startTimestamp).TotalMicroseconds);

    public void AddMicroseconds(double microseconds)
    {
        Count++;
        if (microseconds > MaxMicroseconds)
            MaxMicroseconds = microseconds;
        _buckets[(int)Math.Clamp(microseconds, 0, _buckets.Length - 1)]++;
    }

    /// <summary>해당 백분위가 속한 칸의 상한(µs). 표본이 없으면 null.</summary>
    public int? Percentile(double percent)
    {
        if (Count == 0)
            return null;
        long rank = Math.Max(1, (long)Math.Ceiling(Count * percent / 100)), seen = 0;
        for (int i = 0; i < _buckets.Length; i++)
            if ((seen += _buckets[i]) >= rank)
                return i + 1;
        return _buckets.Length;
    }

    public override string ToString() =>
        Count == 0 ? "표본 없음" : $"{Count}건, p50 ≤ {Percentile(50)}µs, p99 ≤ {Percentile(99)}µs, 최악 {MaxMicroseconds:F1}µs";
}
