using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using OrcusSolarSystemWallpaperMachine.Core;

namespace OrcusSolarSystemWallpaperMachine.Data.Catalog;

public static class CatalogLoader
{
    public const int SchemaVersion = 1;
    public const int MaxFileBytes = 1024 * 1024;

    /// <summary>파일을 읽어 형식만 확인한다. 값 검증은 <see cref="CatalogValidator"/>가 한다.</summary>
    public static Result<CatalogFile> Load(string path)
    {
        try
        {
            if (new FileInfo(path).Length > MaxFileBytes)
                return new Error("file_too_large", $"파일이 {MaxFileBytes / 1024 / 1024}MB를 넘습니다.");
            byte[] bytes = File.ReadAllBytes(path);
            if (JsonNode.Parse(bytes, null, CatalogJson.Document) is not JsonObject root)
                return new Error("bad_json", "최상위 값이 JSON 객체가 아닙니다.");
            if (root["schemaVersion"] is not JsonValue version || !version.TryGetValue(out int schema) || schema != SchemaVersion)
                return new Error("unsupported_schema", $"schemaVersion이 {SchemaVersion}이어야 합니다.");
            if (root["catalogVersion"] is not JsonValue catalog || !catalog.TryGetValue(out int catalogVersion))
                return new Error("bad_json", "catalogVersion이 필요합니다.");
            if (root["bodies"] is not JsonArray { Count: > 0 } bodies)
                return new Error("bad_json", "bodies 배열이 비어 있거나 없습니다.");

            var entries = new List<CatalogEntry>(bodies.Count);
            foreach (JsonNode? node in bodies)
            {
                if (node is not JsonObject raw || raw.Deserialize<CatalogBody>(CatalogJson.Options) is not { } body)
                    return new Error("bad_json", "bodies의 항목은 JSON 객체여야 합니다.");
                entries.Add(new CatalogEntry(body, raw));
            }

            return new CatalogFile(catalogVersion, Convert.ToHexStringLower(SHA256.HashData(bytes)), entries);
        }
        catch (JsonException ex)
        {
            return new Error("bad_json", $"JSON 형식 오류: {ex.Path} (줄 {ex.LineNumber + 1})");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new Error("unreadable", "파일을 읽을 수 없습니다.");
        }
    }
}
