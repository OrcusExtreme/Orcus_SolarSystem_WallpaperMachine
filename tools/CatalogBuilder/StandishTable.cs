using System.Globalization;
using System.Text.RegularExpressions;
using SystemBG.Ephemeris.Kepler;

namespace SystemBG.CatalogBuilder;

/// <summary>JPL "Approximate Positions of the Planets" 표 1 원문 파서와 코드 상수 대조.</summary>
public static class StandishTable
{
    public static IReadOnlyList<StandishRow> Parse(string text)
    {
        var rows = new List<StandishRow>();
        string[] lines = text.Split('\n');
        for (int i = 0; i + 1 < lines.Length; i++)
        {
            // 각주 "EM Bary = Earth/Moon Barycenter"와 구분하기 위해 이름 뒤에 숫자가 와야 한다.
            Match m = Regex.Match(lines[i], @"^(Mercury|Venus|EM Bary|Mars|Jupiter|Saturn|Uranus|Neptune)\s+(\d.+)$");
            if (!m.Success)
                continue;
            double[] v = Numbers(m.Groups[2].Value), d = Numbers(lines[i + 1]);
            if (v.Length != 6 || d.Length != 6)
                throw new FormatException($"표의 행을 읽을 수 없습니다: {lines[i]}");
            string id = m.Groups[1].Value == "EM Bary" ? StandishPlanets.EarthMoonBarycenter : m.Groups[1].Value.ToLowerInvariant();
            rows.Add(new StandishRow(id, v[0], d[0], v[1], d[1], v[2], d[2], v[3], d[3], v[4], d[4], v[5], d[5]));
        }

        return rows;
    }

    /// <returns>코드 상수와 원문이 다른 행의 설명. 비어 있으면 일치.</returns>
    public static IReadOnlyList<string> Compare(string text)
    {
        Dictionary<string, StandishRow> published = Parse(text).ToDictionary(r => r.BodyId);
        var differences = new List<string>();
        if (published.Count != StandishPlanets.Rows.Count)
            differences.Add($"행 수가 다릅니다: 원문 {published.Count}, 코드 {StandishPlanets.Rows.Count}");
        foreach (StandishRow row in StandishPlanets.Rows)
        {
            if (!published.TryGetValue(row.BodyId, out StandishRow expected) || expected != row)
                differences.Add($"{row.BodyId}: 원문 {expected} / 코드 {row}");
        }

        return differences;
    }

    private static double[] Numbers(string line) =>
        [.. line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture))];
}
