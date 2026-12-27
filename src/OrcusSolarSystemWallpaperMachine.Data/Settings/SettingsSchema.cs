using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OrcusSolarSystemWallpaperMachine.Data.Migrations;

namespace OrcusSolarSystemWallpaperMachine.Data.Settings;

/// <summary>
/// 내장된 <c>contracts/settings.schema.json</c>. 기본값과 범위를 코드에 다시 적지 않는다.
/// 이 파일이 쓰는 JSON Schema 키워드만 해석하며, 모르는 키워드가 있으면 시작할 때 실패한다.
/// </summary>
internal sealed class SettingsSchema
{
    private static readonly HashSet<string> Keywords =
        ["type", "enum", "minimum", "maximum", "pattern", "properties", "required", "additionalProperties", "default", "description"];

    private readonly Dictionary<string, JsonObject> _rules;

    private SettingsSchema(JsonObject root)
    {
        _rules = root["properties"]!.AsObject().ToDictionary(p => p.Key, p => p.Value!.AsObject());
        foreach ((string key, JsonObject rule) in _rules)
        {
            RejectUnknownKeywords(key, rule);
            if (Accept(rule, rule["default"]) is null)
                throw new InvalidDataException($"기본값이 규칙에 맞지 않습니다: {key}");
        }
    }

    public static SettingsSchema Instance { get; } = new(JsonNode.Parse(MigrationRunner.ReadScript("settings.schema.json"))!.AsObject());

    public IEnumerable<string> Keys => _rules.Keys;

    public bool Contains(string key) => _rules.ContainsKey(key);

    public JsonNode Default(string key) => _rules[key]["default"]!.DeepClone();

    /// <returns>저장할 값의 사본. 규칙에 맞지 않으면 null.</returns>
    public JsonNode? Accept(string key, JsonNode? value) => Accept(_rules[key], value);

    private static JsonNode? Accept(JsonObject rule, JsonNode? value)
    {
        if (value is null)
            return null;
        // 60과 60.0은 같은 값이지만 정수로 읽을 수 있는 것은 앞쪽뿐이므로 스키마에 적힌 표기로 저장한다.
        if (rule["enum"] is JsonArray options)
            return options.FirstOrDefault(o => JsonNode.DeepEquals(o, value))?.DeepClone();

        JsonValueKind kind = value.GetValueKind();
        switch (rule["type"]!.GetValue<string>())
        {
            case "boolean":
                return kind is JsonValueKind.True or JsonValueKind.False ? value.DeepClone() : null;
            case "string":
                return kind == JsonValueKind.String && Regex.IsMatch(value.GetValue<string>(), rule["pattern"]!.GetValue<string>(), RegexOptions.CultureInvariant)
                    ? value.DeepClone()
                    : null;
            case "object":
                JsonObject rules = rule["properties"]!.AsObject();
                return value is JsonObject members &&
                    members.All(m => rules[m.Key] is JsonObject r && Accept(r, m.Value) is not null) &&
                    rule["required"]!.AsArray().All(name => members.ContainsKey(name!.GetValue<string>()))
                    ? value.DeepClone()
                    : null;
            case "number" or "integer":
                if (kind != JsonValueKind.Number)
                    return null;
                double number = Number(value);
                bool whole = number == Math.Floor(number);
                if (number < Number(rule["minimum"]!) || number > Number(rule["maximum"]!))
                    return null;
                if (rule["type"]!.GetValue<string>() == "number")
                    return value.DeepClone();
                return whole ? JsonValue.Create((int)number) : null;
            default:
                throw new InvalidDataException($"해석할 수 없는 형식입니다: {rule["type"]}");
        }
    }

    // 호출자가 만든 int·double 노드와 파싱한 노드를 같은 방식으로 읽는다.
    private static double Number(JsonNode value) => value.Deserialize<double>();

    private static void RejectUnknownKeywords(string path, JsonObject rule)
    {
        if (rule.Select(p => p.Key).FirstOrDefault(k => !Keywords.Contains(k)) is { } unknown)
            throw new InvalidDataException($"settings.schema.json에 해석할 수 없는 키워드가 있습니다: {path}.{unknown}");
        if (rule["properties"] is JsonObject members)
        {
            foreach ((string name, JsonNode? member) in members)
                RejectUnknownKeywords($"{path}.{name}", member!.AsObject());
        }
    }
}
