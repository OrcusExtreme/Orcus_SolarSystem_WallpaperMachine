using System.Globalization;
using System.Text.RegularExpressions;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Kepler;

namespace OrcusSolarSystemWallpaperMachine.CatalogBuilder;

/// <summary>JPL "Approximate Positions of the Planets" 표 1·2a·2b 원문 파서와 코드 상수 대조.</summary>
public static class StandishSource
{
    /// <summary>표 1과 2a는 형식이 같다.</summary>
    public static IReadOnlyList<StandishRow> ParseRows(string text)
    {
        var rows = new List<StandishRow>();
        string[] lines = text.Split('\n');
        for (int i = 0; i + 1 < lines.Length; i++)
        {
            // 각주 "EM Bary = Earth/Moon Barycenter"와 구분하기 위해 이름 뒤에 숫자가 와야 한다.
            Match m = Regex.Match(lines[i], @"^(Mercury|Venus|EM Bary|Mars|Jupiter|Saturn|Uranus|Neptune)\s+(\d.+)$");
            if (!m.Success)
                continue;
            double[] v = Numbers(m.Groups[2].Value, 6), d = Numbers(lines[i + 1], 6);
            string id = m.Groups[1].Value == "EM Bary" ? StandishPlanets.EarthMoonBarycenter : m.Groups[1].Value.ToLowerInvariant();
            rows.Add(new StandishRow(id, v[0], d[0], v[1], d[1], v[2], d[2], v[3], d[3], v[4], d[4], v[5], d[5]));
        }

        return rows;
    }

    public static IReadOnlyList<StandishTerm> ParseTerms(string text)
    {
        var terms = new List<StandishTerm>();
        foreach (Match m in Regex.Matches(text, @"^(Jupiter|Saturn|Uranus|Neptune)\s+([-\d].+)$", RegexOptions.Multiline))
        {
            double[] v = Numbers(m.Groups[2].Value, 4);
            terms.Add(new StandishTerm(m.Groups[1].Value.ToLowerInvariant(), v[0], v[1], v[2], v[3]));
        }

        return terms;
    }

    /// <returns>코드 상수와 원문이 다른 행의 설명. 비어 있으면 일치.</returns>
    public static IReadOnlyList<string> CompareAll(string sourceDir)
    {
        string Read(string name) => File.ReadAllText(Path.Combine(sourceDir, name));
        return
        [
            .. Compare("표 1", ParseRows(Read("standish_table1.txt")), StandishPlanets.Table1.Rows),
            .. Compare("표 2a", ParseRows(Read("standish_table2a.txt")), StandishPlanets.Table2.Rows),
            .. Compare("표 2b", ParseTerms(Read("standish_table2b.txt")), StandishPlanets.Table2.Terms),
        ];
    }

    public static IReadOnlyList<string> Compare<T>(string table, IReadOnlyList<T> published, IReadOnlyList<T> code)
        where T : struct
    {
        var differences = new List<string>();
        if (published.Count != code.Count)
            differences.Add($"{table}: 행 수가 다릅니다. 원문 {published.Count}, 코드 {code.Count}");
        for (int i = 0; i < Math.Min(published.Count, code.Count); i++)
        {
            if (!published[i].Equals(code[i]))
                differences.Add($"{table}: 원문 {published[i]} / 코드 {code[i]}");
        }

        return differences;
    }

    private static double[] Numbers(string line, int count)
    {
        double[] values = [.. line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture))];
        return values.Length == count ? values : throw new FormatException($"표의 행을 읽을 수 없습니다: {line}");
    }
}
