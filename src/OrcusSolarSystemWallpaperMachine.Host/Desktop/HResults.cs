namespace OrcusSolarSystemWallpaperMachine.Host.Desktop;

internal static class HResults
{
    /// <summary>응답이 없는 COM 호출에 쓴다(RPC_E_TIMEOUT).</summary>
    internal const int Timeout = unchecked((int)0x8001011F);

    private static readonly Dictionary<uint, string> Names = new()
    {
        [0x00000000] = "S_OK",
        [0x00000001] = "S_FALSE",
        [0x80004001] = "E_NOTIMPL",
        [0x80004002] = "E_NOINTERFACE",
        [0x80004003] = "E_POINTER",
        [0x80004005] = "E_FAIL",
        [0x80010001] = "RPC_E_CALL_REJECTED",
        [0x80010108] = "RPC_E_DISCONNECTED",
        [0x8001010E] = "RPC_E_WRONG_THREAD",
        [0x8001011F] = "RPC_E_TIMEOUT",
        [0x80040154] = "REGDB_E_CLASSNOTREG",
        [0x80070002] = "ERROR_FILE_NOT_FOUND",
        [0x80070005] = "E_ACCESSDENIED",
        [0x80070057] = "E_INVALIDARG",
        [0x800706BA] = "RPC_S_SERVER_UNAVAILABLE",
        [0x80080005] = "CO_E_SERVER_EXEC_FAILURE",
    };

    /// <summary>값을 항상 16진수로 적고, 아는 이름만 덧붙인다.</summary>
    public static string Describe(int hresult)
    {
        uint value = unchecked((uint)hresult);
        return Names.TryGetValue(value, out string? name) ? $"0x{value:X8} {name}" : $"0x{value:X8}";
    }
}
