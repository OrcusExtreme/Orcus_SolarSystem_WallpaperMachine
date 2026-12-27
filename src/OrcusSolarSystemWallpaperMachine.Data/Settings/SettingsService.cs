using System.Text.Json;
using System.Text.Json.Nodes;
using OrcusSolarSystemWallpaperMachine.Core;
using OrcusSolarSystemWallpaperMachine.Core.Events;

namespace OrcusSolarSystemWallpaperMachine.Data.Settings;

/// <summary>코드가 직접 읽는 설정 키. 전체 목록은 <c>contracts/settings.schema.json</c>에 있다.</summary>
public static class SettingKeys
{
    public const string Language = "general.language";
    public const string Autostart = "general.autostart";
    public const string Preset = "view.preset";
    public const string Camera = "view.camera";
    public const string ScaleLaw = "view.scaleLaw";
    public const string FetchEnabled = "data.fetchEnabled";
    public const string MeteredFetch = "data.meteredFetch";
    public const string Monitors = "layout.monitors";
    public const string IconAvoidance = "layout.iconAvoidance";
    public const string Interaction = "interaction.enabled";
    public const string HoverDelay = "interaction.hoverDelayMs";
    public const string HoverNeedsDesktop = "interaction.hoverRequiresDesktopForeground";
    public const string ModifierKey = "interaction.modifierKey";
    public const string IconGuard = "interaction.iconGuard";
    public const string InputBackend = "interaction.inputBackend";
    public const string DesktopZoom = "interaction.desktopZoom";
    public const string ViewAdjust = "interaction.viewAdjust";
    public const string AdjustHotkey = "interaction.adjustHotkey";
    public const string SimAutoReturn = "time.simAutoReturn";
    public const string FullscreenSuspend = "policy.fullscreenSuspend";
    public const string DeepSleepMinutes = "policy.deepSleepMinutes";
    public const string BatteryFpsCap = "policy.batteryFpsCap";
    public const string TextScale = "a11y.textScale";
}

/// <summary>값이 실제로 바뀐 설정 키.</summary>
public sealed record SettingsChanged(IReadOnlyList<string> Keys);

/// <summary>
/// app.db의 설정 읽기·쓰기. 스키마에 있는 키만 다루므로 같은 표에 있는 내부 키(<c>catalog.*</c> 등)는 보이지도 바뀌지도 않는다.
/// </summary>
public sealed class SettingsService
{
    private readonly SystemDatabase _db;
    private readonly IEventBus? _bus;
    private readonly TimeProvider _time;
    private readonly SettingsSchema _schema = SettingsSchema.Instance;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, JsonNode> _values;

    public SettingsService(SystemDatabase db, IEventBus? bus = null, TimeProvider? time = null)
    {
        (_db, _bus, _time) = (db, bus, time ?? TimeProvider.System);
        (_values, Corrected) = Load();
    }

    /// <summary>저장된 값이 규칙에 맞지 않아 기본값으로 되돌린 키. 로그로 남길 대상이다.</summary>
    public IReadOnlyList<string> Corrected { get; }

    public T Get<T>(string key)
    {
        lock (_gate)
            return _values[key].Deserialize<T>()!;
    }

    /// <summary>전체 설정의 사본(기본값 포함).</summary>
    public JsonObject Snapshot()
    {
        lock (_gate)
            return new JsonObject(_values.Select(v => KeyValuePair.Create(v.Key, (JsonNode?)v.Value.DeepClone())));
    }

    /// <summary>여러 값을 한 번에 바꾼다. 하나라도 잘못되면 아무것도 바꾸지 않는다.</summary>
    /// <returns>실제로 바뀐 키.</returns>
    public Result<IReadOnlyList<string>> Patch(JsonObject patch)
    {
        var accepted = new Dictionary<string, JsonNode>();
        foreach ((string key, JsonNode? value) in patch)
        {
            if (!_schema.Contains(key))
                return new Error("unknown_setting", $"알 수 없는 설정입니다: {key}");
            if (_schema.Accept(key, value) is not { } valid)
                return new Error("invalid_setting", $"설정값이 허용 범위를 벗어났습니다: {key}");
            accepted[key] = valid;
        }

        return Apply(accepted, remove: false);
    }

    /// <summary>기본값으로 되돌린다. 키를 생략하면 전부 되돌린다.</summary>
    public Result<IReadOnlyList<string>> Reset(params IReadOnlyCollection<string> keys)
    {
        if (keys.FirstOrDefault(k => !_schema.Contains(k)) is { } unknown)
            return new Error("unknown_setting", $"알 수 없는 설정입니다: {unknown}");
        return Apply((keys.Count == 0 ? _schema.Keys : keys).Distinct().ToDictionary(k => k, _schema.Default), remove: true);
    }

    private List<string> Apply(Dictionary<string, JsonNode> values, bool remove)
    {
        List<string> changed;
        lock (_gate)
        {
            DateTimeOffset now = _time.GetUtcNow();
            _db.InTransaction(c =>
            {
                foreach ((string key, JsonNode value) in values)
                {
                    if (remove)
                        c.Execute("DELETE FROM settings WHERE key = $k", ("$k", key));
                    else
                        c.PutSetting(key, value.ToJsonString(), now);
                }
            });

            // 저장에 성공한 뒤에만 메모리 값을 바꾼다.
            changed = [.. values.Where(v => !JsonNode.DeepEquals(_values[v.Key], v.Value)).Select(v => v.Key)];
            foreach ((string key, JsonNode value) in values)
                _values[key] = value;
        }

        if (changed.Count > 0)
            _bus?.Publish(new SettingsChanged(changed));
        return changed;
    }

    private (Dictionary<string, JsonNode> Values, IReadOnlyList<string> Corrected) Load()
    {
        Dictionary<string, JsonNode> values = _schema.Keys.ToDictionary(k => k, _schema.Default);
        var corrected = new List<string>();
        foreach ((string key, string json) in _db.Use(c => c.Query("SELECT key, value_json FROM settings", r => (r.GetString(0), r.GetString(1)))))
        {
            // 모르는 키는 새 버전에서 만든 값일 수 있으므로 건드리지 않는다.
            if (!_schema.Contains(key))
                continue;
            if (_schema.Accept(key, JsonNode.Parse(json)) is { } value)
                values[key] = value;
            else
                corrected.Add(key);
        }

        if (corrected.Count > 0)
        {
            _db.InTransaction(c =>
            {
                foreach (string key in corrected)
                    c.Execute("DELETE FROM settings WHERE key = $k", ("$k", key));
            });
        }

        return (values, corrected);
    }
}
