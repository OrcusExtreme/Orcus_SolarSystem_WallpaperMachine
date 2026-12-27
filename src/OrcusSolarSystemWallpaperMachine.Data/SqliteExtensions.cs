using System.Globalization;
using Microsoft.Data.Sqlite;

namespace OrcusSolarSystemWallpaperMachine.Data;

internal static class SqliteExtensions
{
    public static SqliteCommand Command(this SqliteConnection connection, string sql, params (string Name, object? Value)[] args)
    {
        SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        foreach ((string name, object? value) in args)
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command;
    }

    public static int Execute(this SqliteConnection connection, string sql, params (string Name, object? Value)[] args)
    {
        using SqliteCommand command = connection.Command(sql, args);
        return command.ExecuteNonQuery();
    }

    public static T? Scalar<T>(this SqliteConnection connection, string sql, params (string Name, object? Value)[] args)
    {
        using SqliteCommand command = connection.Command(sql, args);
        return command.ExecuteScalar() is { } value and not DBNull
            ? (T)Convert.ChangeType(value, typeof(T), CultureInfo.InvariantCulture)
            : default;
    }

    public static List<T> Query<T>(
        this SqliteConnection connection, string sql, Func<SqliteDataReader, T> map, params (string Name, object? Value)[] args)
    {
        using SqliteCommand command = connection.Command(sql, args);
        using SqliteDataReader reader = command.ExecuteReader();
        var rows = new List<T>();
        while (reader.Read())
            rows.Add(map(reader));
        return rows;
    }

    /// <summary>app.db의 settings 표에 값을 넣거나 바꾼다.</summary>
    public static void PutSetting(this SqliteConnection connection, string key, string valueJson, DateTimeOffset now) => connection.Execute(
        """
        INSERT INTO settings(key, value_json, updated_utc) VALUES ($k, $v, $now)
        ON CONFLICT(key) DO UPDATE SET value_json = $v, updated_utc = $now
        """,
        ("$k", key), ("$v", valueJson), ("$now", now.ToDbUtc()));

    public static string? StringOrNull(this SqliteDataReader reader, int i) => reader.IsDBNull(i) ? null : reader.GetString(i);

    public static double? DoubleOrNull(this SqliteDataReader reader, int i) => reader.IsDBNull(i) ? null : reader.GetDouble(i);

    /// <summary>고정 폭 UTC 문자열. 사전순 비교가 시간순과 같다.</summary>
    public static string ToDbUtc(this DateTimeOffset value) =>
        value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    public static DateTimeOffset FromDbUtc(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
}
