using OrcusSolarSystemWallpaperMachine.Ephemeris;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Samples;

namespace OrcusSolarSystemWallpaperMachine.Data.Repositories;

/// <summary>seed.db 세그먼트 BLOB에서 격자 구간을 잘라 읽는다. 해시가 맞지 않는 세그먼트는 없는 것으로 본다.</summary>
public sealed class SeedReader(SystemDatabase db) : ISampleStore
{
    private readonly HashSet<(string Body, string Center, double Start)> _verified = [];

    public StoredSamples? TryRead(string bodyId, string center, SampleGrid grid)
    {
        if (!db.HasSeed)
            return null;
        return db.Use(c =>
        {
            var segments = c.Query(
                """
                SELECT jd_start, step_days, n, data, sha256, solution_id FROM seed.seed_segments
                WHERE body_id = $body AND center = $center
                  AND jd_start <= $to + step_days / 2 AND jd_start + (n - 1) * step_days >= $from - step_days / 2
                ORDER BY jd_start
                """,
                r => (Start: r.GetDouble(0), Step: r.GetDouble(1), N: r.GetInt32(2), Blob: (byte[])r.GetValue(3),
                      Sha: r.GetString(4), Solution: r.StringOrNull(5)),
                ("$body", bodyId), ("$center", center), ("$from", grid.JdStart), ("$to", grid.JdEnd));

            var data = new double[grid.Count * 6];
            int filled = 0;
            string? solution = null;
            foreach (var s in segments)
            {
                if (Math.Abs(s.Step - grid.StepDays) > 1e-9 || s.Blob.Length != s.N * 6 * sizeof(double))
                    return null;
                if (!_verified.Contains((bodyId, center, s.Start)))
                {
                    if (SeedSchema.Hash(s.Blob) != s.Sha)
                        return null;
                    _verified.Add((bodyId, center, s.Start));
                }

                int offset = (int)Math.Round((grid.JdAt(filled) - s.Start) / s.Step);
                int count = Math.Min(s.N - offset, grid.Count - filled);
                if (offset < 0)
                    return null; // 세그먼트 사이에 빈 구간이 있다.
                if (count <= 0)
                    continue;
                SegmentEncoder.FromBytes(s.Blob.AsSpan(offset * 48, count * 48)).CopyTo(data, filled * 6);
                filled += count;
                solution = s.Solution;
                if (filled == grid.Count)
                    return new StoredSamples(data, solution);
            }

            return null;
        });
    }
}
