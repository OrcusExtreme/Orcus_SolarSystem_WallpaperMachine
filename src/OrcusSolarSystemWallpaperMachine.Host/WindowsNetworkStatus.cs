using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using OrcusSolarSystemWallpaperMachine.Ephemeris;

namespace OrcusSolarSystemWallpaperMachine.Host;

/// <summary>Windows의 연결 상태와 종량제 여부. 운영체제에 묻기만 하고 네트워크 요청은 보내지 않는다.</summary>
internal sealed class WindowsNetworkStatus : INetworkStatus
{
    // NLM_CONNECTION_COST
    private const uint Unrestricted = 0x1;
    private const uint Limited = 0x2 | 0x4 | 0x10000 | 0x40000; // 고정, 변동, 한도 초과, 로밍

    private static readonly Guid NetworkListManager = new("DCB00C01-570F-4A9B-8D69-199FDBA5723B");

    public bool IsOnline => NetworkInterface.GetIsNetworkAvailable();

    public bool? IsMetered
    {
        get
        {
            object? manager = null;
            try
            {
                manager = Activator.CreateInstance(Type.GetTypeFromCLSID(NetworkListManager, throwOnError: true)!);
                if (((INetworkCostManager)manager!).GetCost(out uint cost, 0) != 0)
                    return null;
                return (cost & Limited) != 0 ? true : (cost & Unrestricted) != 0 ? false : null;
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException)
            {
                return null;
            }
            finally
            {
                if (manager is not null)
                    Marshal.ReleaseComObject(manager);
            }
        }
    }

    [ComImport]
    [Guid("DCB00008-570F-4A9B-8D69-199FDBA5723B")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface INetworkCostManager
    {
        [PreserveSig]
        int GetCost(out uint cost, nint destination);
    }
}
