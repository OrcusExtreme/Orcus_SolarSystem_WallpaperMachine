using System.Buffers.Binary;

namespace OrcusSolarSystemWallpaperMachine.Ephemeris.Samples;

/// <summary>Float64 리틀 엔디언 직렬화. seed.db의 BLOB과 IPC(base64)가 같은 바이트 배열을 쓴다.</summary>
public static class SegmentEncoder
{
    public static byte[] ToBytes(ReadOnlySpan<double> values)
    {
        var bytes = new byte[values.Length * sizeof(double)];
        for (int i = 0; i < values.Length; i++)
            BinaryPrimitives.WriteDoubleLittleEndian(bytes.AsSpan(i * sizeof(double)), values[i]);
        return bytes;
    }

    public static double[] FromBytes(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length % sizeof(double) != 0)
            throw new ArgumentException("Float64 배열의 길이가 아닙니다.", nameof(bytes));
        var values = new double[bytes.Length / sizeof(double)];
        for (int i = 0; i < values.Length; i++)
            values[i] = BinaryPrimitives.ReadDoubleLittleEndian(bytes[(i * sizeof(double))..]);
        return values;
    }

    public static string ToBase64(ReadOnlySpan<double> values) => Convert.ToBase64String(ToBytes(values));

    public static double[] FromBase64(string text) => FromBytes(Convert.FromBase64String(text));
}
