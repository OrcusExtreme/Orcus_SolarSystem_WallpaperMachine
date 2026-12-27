using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Horizons;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Kepler;

namespace OrcusSolarSystemWallpaperMachine.CatalogBuilder;

/// <summary>
/// sources/의 편집 데이터(bodies.json)와 기계 추출 수치(*.csv), 캡처한 Horizons 요소를 합쳐 catalog/를 만든다.
/// 출처가 없는 수치는 넣지 않는다.
/// </summary>
internal static class CatalogAssembler
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static void Build(string sources, string fixtures, string output)
    {
        JsonArray bodies = LoadBodies(sources);
        ILookup<string, string[]> physical = ReadRows(sources, "physical.csv", ',').ToLookup(r => r[0]);
        Dictionary<string, string[]> discovery = ReadRows(sources, "discovery.csv", '|').ToDictionary(r => r[0]);
        Dictionary<string, string[]> orbits = ReadRows(sources, "moon_orbits.csv", ',').ToDictionary(r => r[0]);

        foreach (JsonObject body in bodies.Select(b => b!.AsObject()))
        {
            string id = body["id"]!.GetValue<string>();
            if (Physical(physical[id]) is { } p)
                body["physical"] = p;
            if (discovery.TryGetValue(id, out string[]? d))
                body["discovery"] = Discovery(d);
            if (body["kind"]!.GetValue<string>() == "moon")
                AddMoonOrbit(body, orbits.GetValueOrDefault(id));
            string ladder = Path.Combine(fixtures, $"ladder_{id}.json");
            if (File.Exists(ladder))
                body["ephemeris"]!["fallbackElements"] = FallbackElements(id, HorizonsFixture.Load(ladder));
        }

        var catalog = new JsonObject
        {
            ["$schema"] = "../contracts/catalog.schema.json",
            ["schemaVersion"] = 1,
            ["catalogVersion"] = 1,
            ["generated"] = new JsonObject
            {
                ["tool"] = "CatalogBuilder build-catalog",
                ["sources"] = new JsonArray("JPL Horizons", "JPL SSD", "JPL SBDB", "NAIF generic kernels", "IAU WGCCRE 2015"),
            },
            ["bodies"] = bodies,
        };
        Directory.CreateDirectory(output);
        Write(Path.Combine(output, "core.catalog.json"), catalog);
        Write(Path.Combine(output, "leap_seconds.json"), LeapSeconds(Path.Combine(sources, "leap-seconds.list.txt")));
        Write(Path.Combine(output, "missions.json"), Missions(sources));
        File.WriteAllText(Path.Combine(output, "constellations_b1875.json"), Constellations(sources));
    }

    public static JsonArray LoadBodies(string sources) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(sources, "bodies.json")))!.AsArray();

    public static void Write(string path, JsonNode node) => File.WriteAllText(path, node.ToJsonString(Json) + "\n");

    private static JsonObject? Physical(IEnumerable<string[]> rows)
    {
        var result = new JsonObject();
        var used = new List<string>();
        foreach (string[] row in rows)
        {
            JsonObject target = result;
            string field = row[1];
            if (field.StartsWith("pole.", StringComparison.Ordinal))
            {
                target = (JsonObject)(result["pole"] ??= new JsonObject());
                field = field["pole.".Length..];
            }

            target[field] = Number(row[2]);
            if (!used.Contains(row[3]))
                used.Add(row[3]);
        }

        if (result.Count == 0)
            return null;
        result["sources"] = new JsonArray([.. used.Select(s => (JsonNode)s)]);
        return result;
    }

    private static JsonObject Discovery(string[] row)
    {
        var result = new JsonObject { ["year"] = int.Parse(row[1][..4], CultureInfo.InvariantCulture) };
        if (row[1].Length == 10)
            result["date"] = row[1];
        if (row[2].Length > 0)
            result["by"] = row[2];
        if (row[3].Length > 0)
            result["site"] = row[3];
        result["source"] = row[4];
        return result;
    }

    private static void AddMoonOrbit(JsonObject body, string[]? row)
    {
        var ephemeris = body["ephemeris"]!.AsObject();
        if (row is null)
        {
            // 궤도요소의 출처를 확보하지 못한 위성은 존재만 표시한다.
            body["moonOrbit"] = new JsonObject { ["mode"] = "schematic" };
            ephemeris["sampleStepDays"] = 1;
            return;
        }

        double period = double.Parse(row[7], CultureInfo.InvariantCulture);
        bool horizons = ephemeris["horizons"] is not null;
        var orbit = new JsonObject
        {
            ["mode"] = horizons ? "horizons" : "kepler",
            ["aKm"] = Number(row[1]),
            ["e"] = Number(row[2]),
            ["periodD"] = Number(row[7]),
            ["incDeg"] = Number(row[5]),
            ["nodeDeg"] = Number(row[6]),
            ["argpDeg"] = Number(row[3]),
            ["m0Deg"] = Number(row[4]),
            ["epochJdTdb"] = 2451545.0,
            ["refPlane"] = row[8],
        };
        if (row[9].Length > 0)
            orbit["refPole"] = new JsonObject { ["raDeg"] = Number(row[9]), ["decDeg"] = Number(row[10]) };
        orbit["source"] = row[11];
        body["moonOrbit"] = orbit;
        if (!horizons)
            ephemeris["sampleStepDays"] = Math.Round(period / 48, 4);
    }

    private static JsonObject FallbackElements(string id, HorizonsFixture fixture)
    {
        HorizonsTable<OrbitalElements> table = HorizonsElementsParser.Parse(fixture.Body, fixture.ToRequest()).Value;
        double epoch = ElementLadder.NearestEpoch(id, 2461400.5);
        OrbitalElements el = table.Rows.Single(r => Math.Abs(r.EpochJdTdb - epoch) < 1e-6);
        return new JsonObject
        {
            ["center"] = el.Center == ElementCenter.Ssb ? "ssb" : "sun",
            ["frame"] = "ECLIPJ2000",
            ["model"] = "osculating",
            ["epochJdTdb"] = el.EpochJdTdb,
            ["aAu"] = el.A,
            ["e"] = el.E,
            ["iDeg"] = el.IDeg,
            ["nodeDeg"] = el.NodeDeg,
            ["argpDeg"] = el.ArgpDeg,
            ["m0Deg"] = el.M0Deg,
            ["nDegPerDay"] = el.NDegPerDay,
            ["qAu"] = el.Q,
            ["tpJdTdb"] = el.TpJdTdb,
            ["source"] = "horizons_elements",
            ["solutionId"] = table.SolutionId,
        };
    }

    private static JsonObject Missions(string sources)
    {
        Dictionary<string, string[]> launches = ReadRows(sources, "mission_launches.csv", '|').ToDictionary(r => r[0]);
        ILookup<string, string[]> events = ReadRows(sources, "mission_events.csv", '|').ToLookup(r => r[0]);
        var missions = new JsonArray();
        foreach (string[] row in ReadRows(sources, "missions.csv", '|'))
        {
            string[] launch = launches[row[0]];
            var mission = new JsonObject
            {
                ["id"] = row[0],
                ["name"] = new JsonObject { ["en"] = row[2], ["ko"] = row[3] },
                ["agency"] = launch[2],
                ["launchDate"] = launch[1],
                ["status"] = row[4].Length > 0 ? row[4] : null,
            };
            if (row[5].Length > 0)
                mission["endDate"] = row[5];
            mission["sources"] = new JsonArray([.. new[] { launch[3], row[7] }.Where(s => s.Length > 0).Select(s => (JsonNode)s)]);
            mission["events"] = new JsonArray([.. events[row[0]].Select(e => new JsonObject
            {
                ["body"] = e[1], ["event"] = e[2], ["date"] = e[3], ["source"] = e[5],
            })]);
            missions.Add(mission);
        }

        return new JsonObject { ["$schema"] = "../contracts/missions.schema.json", ["schemaVersion"] = 1, ["missions"] = missions };
    }

    private static string Constellations(string sources)
    {
        var names = new JsonObject();
        foreach (string[] row in ReadRows(sources, "constellation_names.csv", '|'))
            names[row[0]] = new JsonObject { ["la"] = row[1], ["ko"] = row[2].Length > 0 ? row[2] : null };
        IEnumerable<string> boundaries = File.ReadLines(Path.Combine(sources, "constellation_boundaries.txt"))
            .Select(l => l.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Select(f => new JsonArray(Number(f[0]), Number(f[1]), Number(f[2]), f[3]).ToJsonString());
        const string placeholder = "\"@boundaries\"";
        var root = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["epoch"] = "B1875.0",
            ["source"] = "N. G. Roman (1987), CDS VI/42 (astropy에 실린 사본). 국문 이름: 한국천문연구원, 확인하지 못한 이름은 null",
            ["boundaryColumns"] = new JsonArray("적경 시작 [h]", "적경 끝 [h]", "적위 하한 [deg]", "약어"),
            ["names"] = names,
            ["boundaries"] = "@boundaries",
        };
        // 구간 하나를 한 줄에 둔다. 위에서부터 처음 맞는 구간이 답이므로 순서를 바꾸면 안 된다.
        return root.ToJsonString(Json).Replace(placeholder, "[\n    " + string.Join(",\n    ", boundaries) + "\n  ]", StringComparison.Ordinal) + "\n";
    }

    private static JsonObject LeapSeconds(string path)
    {
        var entries = new JsonArray();
        foreach (string line in File.ReadLines(path).Where(l => l.Length > 0 && l[0] != '#'))
        {
            string[] f = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            DateTime utc = new DateTime(1900, 1, 1).AddSeconds(double.Parse(f[0], CultureInfo.InvariantCulture));
            entries.Add(new JsonObject
            {
                ["utc"] = utc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["deltaAt"] = int.Parse(f[1], CultureInfo.InvariantCulture),
            });
        }

        return new JsonObject { ["schemaVersion"] = 1, ["source"] = "IERS Bulletin C (IANA leap-seconds.list)", ["entries"] = entries };
    }

    private static IEnumerable<string[]> ReadRows(string sources, string name, char separator) =>
        File.ReadLines(Path.Combine(sources, name)).Skip(1).Where(l => l.Length > 0).Select(l => l.Split(separator));

    private static JsonNode Number(string text) => JsonValue.Create(double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture));
}
