using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using WinUpdateGuard.Core;

namespace WinUpdateGuard.Windows;

internal static class ServiceManager
{
    private const uint ScManagerConnect = 0x0001;
    private const uint ServiceQueryConfig = 0x0001;
    private const uint ServiceChangeConfig = 0x0002;
    private const uint ServiceQueryStatus = 0x0004;
    private const uint ServiceStart = 0x0010;
    private const uint ServiceStop = 0x0020;
    private const uint ServiceControlStop = 0x00000001;
    private const uint ScStatusProcessInfo = 0;
    private const uint ServiceNoChange = 0xFFFFFFFF;
    private const int ErrorInsufficientBuffer = 122;

    public static ServiceSnapshot Query(string serviceName)
    {
        using var service = Open(serviceName, ServiceQueryConfig | ServiceQueryStatus);
        return new ServiceSnapshot(serviceName, QueryStartMode(service), QueryState(service));
    }

    public static void SetStartMode(string serviceName, ServiceStartMode startMode)
    {
        var nativeMode = startMode switch
        {
            ServiceStartMode.Automatic => 2U,
            ServiceStartMode.Manual => 3U,
            ServiceStartMode.Disabled => 4U,
            _ => throw new ArgumentOutOfRangeException(nameof(startMode)),
        };

        using var service = Open(serviceName, ServiceChangeConfig);
        if (!ChangeServiceConfig(
                service,
                ServiceNoChange,
                nativeMode,
                ServiceNoChange,
                null,
                null,
                IntPtr.Zero,
                null,
                null,
                null,
                null))
        {
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                $"修改服务启动类型失败：{serviceName}");
        }
    }

    public static async Task StopAsync(
        string serviceName,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        using var service = Open(serviceName, ServiceStop | ServiceQueryStatus);
        var state = QueryState(service);
        if (state == ServiceRunState.Stopped)
        {
            return;
        }

        if (state != ServiceRunState.StopPending
            && !ControlService(service, ServiceControlStop, out _))
        {
            var error = Marshal.GetLastWin32Error();
            if (error != 1062)
            {
                throw new Win32Exception(error, $"停止服务失败：{serviceName}");
            }
        }

        await WaitForStateAsync(
            service,
            ServiceRunState.Stopped,
            timeout,
            cancellationToken).ConfigureAwait(false);
    }

    public static async Task StartAsync(
        string serviceName,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        using var service = Open(serviceName, ServiceStart | ServiceQueryStatus);
        var state = QueryState(service);
        if (state == ServiceRunState.Running)
        {
            return;
        }

        if (state != ServiceRunState.StartPending
            && !StartService(service, 0, null))
        {
            var error = Marshal.GetLastWin32Error();
            if (error != 1056)
            {
                throw new Win32Exception(error, $"启动服务失败：{serviceName}");
            }
        }

        await WaitForStateAsync(
            service,
            ServiceRunState.Running,
            timeout,
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task WaitForStateAsync(
        SafeServiceHandle service,
        ServiceRunState expected,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (QueryState(service) == expected)
            {
                return;
            }

            await Task.Delay(250, cancellationToken).ConfigureAwait(false);
        }

        throw new TimeoutException($"等待服务进入 {expected} 状态超时。");
    }

    private static SafeServiceHandle Open(string serviceName, uint access)
    {
        using var manager = OpenSCManager(null, null, ScManagerConnect);
        if (manager.IsInvalid)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        var service = OpenService(manager, serviceName, access);
        if (service.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            service.Dispose();
            throw new Win32Exception(error, $"打开服务失败：{serviceName}");
        }

        return service;
    }

    private static ServiceStartMode QueryStartMode(SafeServiceHandle service)
    {
        _ = QueryServiceConfig(service, IntPtr.Zero, 0, out var bytesNeeded);
        var error = Marshal.GetLastWin32Error();
        if (error != ErrorInsufficientBuffer)
        {
            throw new Win32Exception(error);
        }

        var buffer = Marshal.AllocHGlobal((int)bytesNeeded);
        try
        {
            if (!QueryServiceConfig(service, buffer, bytesNeeded, out _))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }

            var config = Marshal.PtrToStructure<QueryServiceConfigData>(buffer);
            return config.StartType switch
            {
                2 => ServiceStartMode.Automatic,
                3 => ServiceStartMode.Manual,
                4 => ServiceStartMode.Disabled,
                _ => ServiceStartMode.Unknown,
            };
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static ServiceRunState QueryState(SafeServiceHandle service)
    {
        var size = Marshal.SizeOf<ServiceStatusProcess>();
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (!QueryServiceStatusEx(
                    service,
                    ScStatusProcessInfo,
                    buffer,
                    (uint)size,
                    out _))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }

            return Marshal.PtrToStructure<ServiceStatusProcess>(buffer).CurrentState switch
            {
                1 => ServiceRunState.Stopped,
                2 => ServiceRunState.StartPending,
                3 => ServiceRunState.StopPending,
                4 => ServiceRunState.Running,
                _ => ServiceRunState.Unknown,
            };
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct QueryServiceConfigData
    {
        public uint ServiceType;
        public uint StartType;
        public uint ErrorControl;
        public IntPtr BinaryPathName;
        public IntPtr LoadOrderGroup;
        public uint TagId;
        public IntPtr Dependencies;
        public IntPtr ServiceStartName;
        public IntPtr DisplayName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus
    {
        public uint ServiceType;
        public uint CurrentState;
        public uint ControlsAccepted;
        public uint Win32ExitCode;
        public uint ServiceSpecificExitCode;
        public uint CheckPoint;
        public uint WaitHint;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatusProcess
    {
        public uint ServiceType;
        public uint CurrentState;
        public uint ControlsAccepted;
        public uint Win32ExitCode;
        public uint ServiceSpecificExitCode;
        public uint CheckPoint;
        public uint WaitHint;
        public uint ProcessId;
        public uint ServiceFlags;
    }

    private sealed class SafeServiceHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        private SafeServiceHandle()
            : base(true)
        {
        }

        protected override bool ReleaseHandle() => CloseServiceHandle(handle);
    }

    [DllImport("advapi32.dll", EntryPoint = "OpenSCManagerW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeServiceHandle OpenSCManager(
        string? machineName,
        string? databaseName,
        uint desiredAccess);

    [DllImport("advapi32.dll", EntryPoint = "OpenServiceW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeServiceHandle OpenService(
        SafeServiceHandle serviceManager,
        string serviceName,
        uint desiredAccess);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseServiceHandle(IntPtr serviceHandle);

    [DllImport("advapi32.dll", EntryPoint = "QueryServiceConfigW", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryServiceConfig(
        SafeServiceHandle service,
        IntPtr serviceConfig,
        uint bufferSize,
        out uint bytesNeeded);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryServiceStatusEx(
        SafeServiceHandle service,
        uint infoLevel,
        IntPtr buffer,
        uint bufferSize,
        out uint bytesNeeded);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ControlService(
        SafeServiceHandle service,
        uint control,
        out ServiceStatus serviceStatus);

    [DllImport("advapi32.dll", EntryPoint = "StartServiceW", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool StartService(
        SafeServiceHandle service,
        uint argumentCount,
        string[]? arguments);

    [DllImport("advapi32.dll", EntryPoint = "ChangeServiceConfigW", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChangeServiceConfig(
        SafeServiceHandle service,
        uint serviceType,
        uint startType,
        uint errorControl,
        string? binaryPathName,
        string? loadOrderGroup,
        IntPtr tagId,
        string? dependencies,
        string? serviceStartName,
        string? password,
        string? displayName);
}
