using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using OrcusSolarSystemWallpaperMachine.Data.Repositories;

namespace OrcusSolarSystemWallpaperMachine.Data.Catalog;

/// <summary><c>catalog/missions.json</c>을 app.db로 옮긴다. 형식은 <c>contracts/missions.schema.json</c>.</summary>
public sealed class MissionImporter(SystemDatabase db, TimeProvider? time = null)
{
    private const string HashKey = "catalog.missions.sha256";

    /// <summary>같은 파일에서 다른 내용을 뽑게 됐을 때 올린다. 이미 임포트한 사용자도 다시 읽는다.</summary>
    private const int Revision = 2;
    private static readonly string[] DateFormats = ["yyyy", "yyyy-MM", "yyyy-MM-dd"];

    private sealed record MissionEvent(string? Body, string? Event, string? Date, string? Source);

    private sealed record Mission(
        string? Id, LocalizedText? Name, string? Agency, string? LaunchDate, string? Status, string? EndDate,
        IReadOnlyList<string>? Sources, IReadOnlyList<MissionEvent>? Events);

    private sealed record MissionFile(int SchemaVersion, IReadOnlyList<Mission>? Missions);

    /// <summary>코어 카탈로그를 임포트한 뒤에 부른다. 사건이 가리키는 천체가 있어야 한다.</summary>
    /// <exception cref="InvalidDataException">앱과 함께 배포되는 파일이 잘못된 경우. 기존 데이터는 그대로 남는다.</exception>
    public CatalogImportResult Import(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        string name = Path.GetFileName(path);

        // 천체가 지워졌다 돌아오면 사건도 연쇄 삭제되므로 코어 카탈로그가 바뀌었을 때도 다시 넣는다.
        string? core = Setting(CatalogImporter.CoreKey)?.Trim('"');
        string stamp = $"\"{Convert.ToHexStringLower(SHA256.HashData(bytes))}:{core}:{Revision}\"";
        if (Setting(HashKey) == stamp)
            return new CatalogImportResult(name, CatalogImportStatus.Unchanged, []);

        try
        {
            if (JsonSerializer.Deserialize<MissionFile>(bytes, CatalogJson.Options) is not
                { SchemaVersion: CatalogLoader.SchemaVersion, Missions: { Count: > 0 } missions })
                throw new InvalidDataException($"{name}: schemaVersion이 {CatalogLoader.SchemaVersion}이고 missions가 있어야 합니다.");
            db.InTransaction(c =>
            {
                c.Execute("DELETE FROM missions");
                foreach (Mission mission in missions)
                    Insert(c, mission);
                c.PutSetting(HashKey, stamp, (time ?? TimeProvider.System).GetUtcNow());
            });
        }
        catch (Exception ex) when (ex is JsonException or SqliteException { SqliteErrorCode: 19 }) // 19: 없는 천체, 모르는 사건 종류 등
        {
            throw new InvalidDataException($"{name}: {ex.Message}", ex);
        }

        return new CatalogImportResult(name, CatalogImportStatus.Imported, []);
    }

    private string? Setting(string key) =>
        db.Use(c => c.Scalar<string>("SELECT value_json FROM settings WHERE key = $k", ("$k", key)));

    private static void Insert(SqliteConnection c, Mission m)
    {
        var meta = new JsonObject { ["sources"] = JsonSerializer.SerializeToNode(m.Sources) };
        if (Date(m.EndDate) is { } end)
            meta["endDate"] = end;
        // 방문 사건의 출처가 그 임무의 소개 쪽이다. 없으면 임무 전체의 출처를 쓴다.
        string? link = m.Events?.Select(e => e.Source).FirstOrDefault(s => s is not null) ?? m.Sources?.FirstOrDefault();
        meta["link"] = link;
        c.Execute(
            """
            INSERT INTO missions(mission_id, name_en, name_ko, agency, launch_date, status, link_id, meta_json)
            VALUES ($id, $en, $ko, $agency, $launch, $status, $link, $meta)
            """,
            ("$id", m.Id), ("$en", m.Name?.En), ("$ko", m.Name?.Ko), ("$agency", m.Agency), ("$launch", Date(m.LaunchDate)),
            ("$status", m.Status), ("$link", link is null ? null : MissionLinks.Prefix + m.Id), ("$meta", meta.ToJsonString()));
        foreach (MissionEvent e in m.Events ?? [])
        {
            c.Execute(
                "INSERT INTO body_missions(body_id, mission_id, event_type, event_date) VALUES ($body, $id, $event, $date)",
                ("$body", e.Body), ("$id", m.Id), ("$event", e.Event), ("$date", Date(e.Date)));
        }
    }

    private static string? Date(string? text) =>
        text is null || DateOnly.TryParseExact(text, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
            ? text
            : throw new InvalidDataException($"날짜는 YYYY, YYYY-MM, YYYY-MM-DD 중 하나여야 합니다: {text}");
}
