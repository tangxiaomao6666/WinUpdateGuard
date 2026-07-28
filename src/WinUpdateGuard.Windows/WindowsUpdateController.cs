using System.Diagnostics;
using WinUpdateGuard.Core;

namespace WinUpdateGuard.Windows;

public sealed class WindowsUpdateController : IUpdateController, IDisposable
{
    private const string WindowsUpdateService = "wuauserv";
    private const string TrustedInstallerService = "TrustedInstaller";
    private static readonly TimeSpan ServiceTimeout = TimeSpan.FromSeconds(30);

    private readonly SemaphoreSlim operationGate = new(1, 1);
    private readonly StateStore stateStore = new();

    public void Dispose() => operationGate.Dispose();

    public Task<SystemInspection> InspectAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Inspect());
    }

    public async Task<OperationResult> DisableAsync(
        IProgress<OperationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        await operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        var messages = new List<OperationMessage>();
        SystemSnapshot? snapshot = null;

        try
        {
            EnsureElevated();
            Report(progress, 3, "检查当前状态", "正在识别服务、下载目录和 MoUso 文件。", messages);
            var inspection = Inspect();

            if (inspection.HasActiveSnapshot && inspection.Mode == UpdateMode.Disabled)
            {
                Add(messages, "检查当前状态", "系统已经由本工具关闭，无需重复修改。", true);
                return Result(OperationOutcome.SucceededWithWarnings, "自动更新已经处于关闭状态。", messages);
            }

            if (inspection.IsLegacyState)
            {
                Add(
                    messages,
                    "检查当前状态",
                    "检测到旧版工具留下的关闭状态。请先执行“开启更新”完成兼容修复，再由本工具重新关闭。",
                    true);
                return Result(
                    OperationOutcome.SucceededWithWarnings,
                    "检测到旧版关闭状态，本次没有重复修改系统。",
                    messages);
            }

            if (stateStore.Exists)
            {
                throw new InvalidOperationException("存在未完成的状态快照，请先执行开启或恢复操作。");
            }

            Report(progress, 10, "创建恢复快照", "保存服务配置和目标安全描述符。", messages);
            snapshot = CreateSnapshot();
            await stateStore.SaveAsync(snapshot, cancellationToken).ConfigureAwait(false);
            await SecureStateDirectoryAsync(messages, cancellationToken).ConfigureAwait(false);

            Report(progress, 22, "停止更新服务", "设置 TrustedInstaller 并停止 wuauserv。", messages);
            ServiceManager.SetStartMode(TrustedInstallerService, ServiceStartMode.Automatic);
            await ServiceManager.StopAsync(
                WindowsUpdateService,
                ServiceTimeout,
                cancellationToken).ConfigureAwait(false);

            Report(progress, 38, "保护下载缓存", "保存原 Download 并创建受控阻断目录。", messages);
            await BlockDownloadDirectoryAsync(snapshot, cancellationToken).ConfigureAwait(false);

            Report(progress, 52, "停止更新协调进程", "终止受信任系统路径下的 MoUsoCoreWorker。", messages);
            await StopMoUsoProcessesAsync(messages, cancellationToken).ConfigureAwait(false);

            var moUsoSnapshots = snapshot.Paths
                .Where(path => path.Role == "MoUsoExecutable" && path.Existed)
                .ToArray();

            for (var index = 0; index < moUsoSnapshots.Length; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var item = moUsoSnapshots[index];
                var percentage = 58 + ((index + 1) * 25 / Math.Max(1, moUsoSnapshots.Length));
                Report(
                    progress,
                    percentage,
                    "封锁更新协调程序",
                    item.Path,
                    messages);
                await ApplyWorldDenyAsync(item.Path, false, cancellationToken).ConfigureAwait(false);
            }

            Report(progress, 88, "验证关闭结果", "核对服务、下载目录和文件拒绝规则。", messages);
            VerifyDisabled(snapshot);

            snapshot.Phase = SnapshotPhase.Disabled;
            await stateStore.SaveAsync(snapshot, cancellationToken).ConfigureAwait(false);
            Report(progress, 100, "关闭完成", "恢复快照已保存在 ProgramData。", messages);

            return Result(OperationOutcome.Succeeded, "Windows 11 自动更新已关闭。", messages);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Add(messages, "关闭失败", exception.Message, true);
            if (snapshot is not null)
            {
                try
                {
                    Report(progress, 92, "自动回滚", "正在撤销本次已完成的修改。", messages, true);
                    await RestoreSnapshotAsync(
                        snapshot,
                        restoreOriginalServiceState: true,
                        cancellationToken).ConfigureAwait(false);
                    snapshot.Phase = SnapshotPhase.Failed;
                    await stateStore.SaveAsync(snapshot, cancellationToken).ConfigureAwait(false);
                    Add(messages, "自动回滚", "已恢复可确认的修改；失败快照保留用于排查。", true);
                }
                catch (Exception rollbackException)
                {
                    Add(messages, "自动回滚失败", rollbackException.Message, true);
                }
            }

            return Result(OperationOutcome.Failed, "关闭自动更新失败。", messages);
        }
        finally
        {
            operationGate.Release();
        }
    }

    public async Task<OperationResult> EnableAsync(
        IProgress<OperationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        await operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        var messages = new List<OperationMessage>();

        try
        {
            EnsureElevated();
            Report(progress, 5, "读取恢复信息", "检查本工具快照和旧版工具状态。", messages);
            var snapshot = await stateStore.LoadAsync(cancellationToken).ConfigureAwait(false);

            if (snapshot is null)
            {
                var inspection = Inspect();
                if (!inspection.IsLegacyState && inspection.Mode == UpdateMode.Enabled)
                {
                    Add(messages, "检查当前状态", "未发现更新阻断规则。", true);
                    return Result(OperationOutcome.SucceededWithWarnings, "自动更新已经处于开启状态。", messages);
                }

                return await RepairLegacyStateAsync(progress, messages, cancellationToken)
                    .ConfigureAwait(false);
            }

            snapshot.Phase = SnapshotPhase.Enabling;
            await stateStore.SaveAsync(snapshot, cancellationToken).ConfigureAwait(false);

            Report(progress, 18, "停止更新服务", "恢复文件前暂时停止 wuauserv。", messages);
            await ServiceManager.StopAsync(
                WindowsUpdateService,
                ServiceTimeout,
                cancellationToken).ConfigureAwait(false);

            Report(progress, 35, "恢复文件权限", "恢复 MoUso 文件的原所有者和完整 SDDL。", messages);
            await RestoreMoUsoSecurityAsync(snapshot, messages, cancellationToken).ConfigureAwait(false);

            Report(progress, 58, "恢复下载目录", "移除阻断目录并还原原 Download。", messages);
            await RestoreDownloadDirectoryAsync(snapshot, messages, cancellationToken).ConfigureAwait(false);

            Report(progress, 76, "恢复服务配置", "恢复服务启动类型并启动 Windows Update。", messages);
            RestoreServiceStartModes(snapshot, messages);
            await ServiceManager.StartAsync(
                WindowsUpdateService,
                ServiceTimeout,
                cancellationToken).ConfigureAwait(false);

            if (snapshot.Services.TryGetValue(TrustedInstallerService, out var trustedInstaller)
                && trustedInstaller.RunState == ServiceRunState.Running)
            {
                await ServiceManager.StartAsync(
                    TrustedInstallerService,
                    ServiceTimeout,
                    cancellationToken).ConfigureAwait(false);
            }

            Report(progress, 92, "验证开启结果", "检查拒绝规则和服务配置。", messages);
            VerifyEnabled();
            stateStore.Archive();
            Report(progress, 100, "开启完成", "恢复快照已归档。", messages);

            return Result(OperationOutcome.Succeeded, "Windows 11 自动更新已开启。", messages);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Add(messages, "开启失败", exception.Message, true);
            return Result(OperationOutcome.Failed, "开启自动更新失败，状态快照已保留。", messages);
        }
        finally
        {
            operationGate.Release();
        }
    }

    private SystemInspection Inspect()
    {
        var details = new List<string>();
        ServiceSnapshot? windowsUpdate = null;
        try
        {
            windowsUpdate = ServiceManager.Query(WindowsUpdateService);
        }
        catch (Exception exception)
        {
            details.Add($"无法读取 wuauserv：{exception.Message}");
        }

        var downloadExists = Directory.Exists(WindowsUpdatePaths.Download);
        var legacyBackupExists = Directory.Exists(WindowsUpdatePaths.LegacyDownloadBackup);
        var toolBackupExists = Directory.Exists(WindowsUpdatePaths.ToolDownloadBackup);
        var previousToolBackupExists = Directory.Exists(WindowsUpdatePaths.PreviousToolDownloadBackup);
        var downloadBlocked = TryHasWorldDeny(WindowsUpdatePaths.Download, details);

        var blockedMoUso = WindowsUpdatePaths.DiscoverMoUsoFiles()
            .Where(File.Exists)
            .Count(path => TryHasWorldDeny(path, details));

        var mode = UpdateStateEvaluator.Determine(
            windowsUpdate?.RunState,
            downloadBlocked,
            blockedMoUso,
            legacyBackupExists || toolBackupExists || previousToolBackupExists);

        var legacyState = !stateStore.Exists
            && (downloadBlocked
                || legacyBackupExists
                || toolBackupExists
                || previousToolBackupExists
                || blockedMoUso > 0);

        if (downloadBlocked)
        {
            details.Add("Download 目录包含 Everyone 拒绝规则。");
        }

        if (blockedMoUso > 0)
        {
            details.Add($"发现 {blockedMoUso} 个被封锁的 MoUsoCoreWorker 文件。");
        }

        if (legacyState)
        {
            details.Add("检测到没有恢复快照的旧版工具状态。");
        }

        return new SystemInspection(
            mode,
            SecurityDescriptorService.IsElevated(),
            stateStore.Exists,
            legacyState,
            windowsUpdate,
            downloadExists,
            legacyBackupExists || toolBackupExists || previousToolBackupExists,
            downloadBlocked,
            blockedMoUso,
            details);
    }

    private static SystemSnapshot CreateSnapshot()
    {
        if (Directory.Exists(WindowsUpdatePaths.ToolDownloadBackup))
        {
            throw new IOException($"备份目录已存在：{WindowsUpdatePaths.ToolDownloadBackup}");
        }

        var snapshot = new SystemSnapshot();
        var trustedInstaller = ServiceManager.Query(TrustedInstallerService);
        var windowsUpdate = ServiceManager.Query(WindowsUpdateService);
        snapshot.Services[trustedInstaller.Name] = trustedInstaller;
        snapshot.Services[windowsUpdate.Name] = windowsUpdate;

        var downloadExists = Directory.Exists(WindowsUpdatePaths.Download);
        snapshot.Paths.Add(new PathSnapshot(
            WindowsUpdatePaths.Download,
            downloadExists,
            downloadExists ? SecurityDescriptorService.Capture(WindowsUpdatePaths.Download) : null,
            "DownloadDirectory",
            WindowsUpdatePaths.ToolDownloadBackup));

        foreach (var path in WindowsUpdatePaths.DiscoverMoUsoFiles().Where(File.Exists))
        {
            snapshot.Paths.Add(new PathSnapshot(
                path,
                true,
                SecurityDescriptorService.Capture(path),
                "MoUsoExecutable"));
        }

        return snapshot;
    }

    private static async Task BlockDownloadDirectoryAsync(
        SystemSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        var item = snapshot.Paths.Single(path => path.Role == "DownloadDirectory");
        if (item.Existed)
        {
            Directory.Move(item.Path, item.BackupPath!);
        }

        Directory.CreateDirectory(item.Path);
        await ApplyWorldDenyAsync(item.Path, false, cancellationToken).ConfigureAwait(false);

        if (!SecurityDescriptorService.HasWorldDeny(item.Path))
        {
            throw new InvalidOperationException("Download 目录拒绝规则验证失败。");
        }
    }

    private static async Task RestoreDownloadDirectoryAsync(
        SystemSnapshot snapshot,
        List<OperationMessage> messages,
        CancellationToken cancellationToken)
    {
        var item = snapshot.Paths.Single(path => path.Role == "DownloadDirectory");

        // If the backup does not exist, the original directory was never moved.
        // Restoring its captured SDDL is safe; deleting it would destroy user data.
        if (item.Existed
            && (string.IsNullOrWhiteSpace(item.BackupPath)
                || !Directory.Exists(item.BackupPath)))
        {
            if (!Directory.Exists(item.Path))
            {
                throw new DirectoryNotFoundException(
                    $"原目录和备份均不存在：{item.Path}");
            }

            if (!string.IsNullOrWhiteSpace(item.SecurityDescriptor))
            {
                SecurityDescriptorService.Restore(item.Path, item.SecurityDescriptor);
            }

            Add(messages, "恢复下载目录", "备份尚未创建，保留原 Download 目录。", true);
            return;
        }

        if (item.Existed)
        {
            if (Directory.Exists(item.Path))
            {
                if (!SecurityDescriptorService.HasWorldDeny(item.Path))
                {
                    throw new IOException(
                        "Download 已被其他程序替换且不含本工具拒绝规则，为避免丢失数据已停止恢复。");
                }

                await RemoveWorldDenyAsync(item.Path, true, cancellationToken).ConfigureAwait(false);
                Directory.Delete(item.Path, true);
            }

            Directory.Move(item.BackupPath!, item.Path);
            if (!string.IsNullOrWhiteSpace(item.SecurityDescriptor))
            {
                SecurityDescriptorService.Restore(item.Path, item.SecurityDescriptor);
            }
        }
        else
        {
            if (Directory.Exists(item.Path)
                && SecurityDescriptorService.HasWorldDeny(item.Path))
            {
                await RemoveWorldDenyAsync(item.Path, true, cancellationToken).ConfigureAwait(false);
                Directory.Delete(item.Path, true);
            }

            Directory.CreateDirectory(item.Path);
            Add(messages, "恢复下载目录", "关闭前 Download 不存在，已创建新的空目录。", true);
        }
    }

    private static async Task RestoreMoUsoSecurityAsync(
        SystemSnapshot snapshot,
        List<OperationMessage> messages,
        CancellationToken cancellationToken)
    {
        foreach (var item in snapshot.Paths.Where(path => path.Role == "MoUsoExecutable"))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!File.Exists(item.Path))
            {
                Add(messages, "恢复文件权限", $"目标已不存在，跳过：{item.Path}", true);
                continue;
            }

            await RemoveWorldDenyAsync(item.Path, false, cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(item.SecurityDescriptor))
            {
                SecurityDescriptorService.Restore(item.Path, item.SecurityDescriptor);
            }
        }
    }

    private static async Task RestoreSnapshotAsync(
        SystemSnapshot snapshot,
        bool restoreOriginalServiceState,
        CancellationToken cancellationToken)
    {
        await RestoreMoUsoSecurityAsync(snapshot, [], cancellationToken).ConfigureAwait(false);
        await RestoreDownloadDirectoryAsync(snapshot, [], cancellationToken).ConfigureAwait(false);
        RestoreServiceStartModes(snapshot, []);

        if (restoreOriginalServiceState
            && snapshot.Services.TryGetValue(WindowsUpdateService, out var windowsUpdate))
        {
            if (windowsUpdate.RunState == ServiceRunState.Running)
            {
                await ServiceManager.StartAsync(
                    WindowsUpdateService,
                    ServiceTimeout,
                    cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await ServiceManager.StopAsync(
                    WindowsUpdateService,
                    ServiceTimeout,
                    cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static void RestoreServiceStartModes(
        SystemSnapshot snapshot,
        List<OperationMessage> messages)
    {
        foreach (var item in snapshot.Services.Values)
        {
            if (item.StartMode == ServiceStartMode.Unknown)
            {
                Add(messages, "恢复服务配置", $"{item.Name} 原启动类型未知，未修改。", true);
                continue;
            }

            ServiceManager.SetStartMode(item.Name, item.StartMode);
        }
    }

    private static async Task<OperationResult> RepairLegacyStateAsync(
        IProgress<OperationProgress>? progress,
        List<OperationMessage> messages,
        CancellationToken cancellationToken)
    {
        Report(
            progress,
            15,
            "兼容旧版状态",
            "没有原始快照，将只清理可以确认的拒绝规则。",
            messages,
            true);

        await ServiceManager.StopAsync(
            WindowsUpdateService,
            ServiceTimeout,
            cancellationToken).ConfigureAwait(false);

        Report(progress, 35, "恢复下载目录", "清理旧版 Download 拒绝规则。", messages);
        var backupCandidates = new[]
            {
                WindowsUpdatePaths.LegacyDownloadBackup,
                WindowsUpdatePaths.PreviousToolDownloadBackup,
                WindowsUpdatePaths.ToolDownloadBackup,
            }
            .Where(Directory.Exists)
            .ToArray();
        if (backupCandidates.Length > 1)
        {
            throw new IOException(
                "发现多个 Download 备份目录，无法安全判断恢复来源，请先人工检查。\n"
                + string.Join(Environment.NewLine, backupCandidates));
        }

        var backupPath = backupCandidates.SingleOrDefault();
        if (Directory.Exists(WindowsUpdatePaths.Download))
        {
            var wasBlocked = TryHasWorldDeny(WindowsUpdatePaths.Download, messages);
            await RemoveWorldDenyAsync(
                WindowsUpdatePaths.Download,
                true,
                cancellationToken).ConfigureAwait(false);

            if (backupPath is not null && wasBlocked)
            {
                Directory.Delete(WindowsUpdatePaths.Download, true);
                Directory.Move(backupPath, WindowsUpdatePaths.Download);
            }
        }
        else if (backupPath is not null)
        {
            Directory.Move(backupPath, WindowsUpdatePaths.Download);
        }
        else
        {
            Directory.CreateDirectory(WindowsUpdatePaths.Download);
        }

        Report(progress, 58, "恢复协调程序", "移除旧版 Everyone 拒绝 ACE。", messages);
        foreach (var path in WindowsUpdatePaths.DiscoverMoUsoFiles().Where(File.Exists))
        {
            if (TryHasWorldDeny(path, messages))
            {
                await RemoveWorldDenyAsync(path, false, cancellationToken).ConfigureAwait(false);
            }
        }

        foreach (var path in new[] { WindowsUpdatePaths.DataStore, WindowsUpdatePaths.Sls })
        {
            if ((Directory.Exists(path) || File.Exists(path)) && TryHasWorldDeny(path, messages))
            {
                await RemoveWorldDenyAsync(path, true, cancellationToken).ConfigureAwait(false);
            }
        }

        Report(progress, 82, "启动更新服务", "确保 wuauserv 可启动并进入 Running。", messages);
        var service = ServiceManager.Query(WindowsUpdateService);
        if (service.StartMode == ServiceStartMode.Disabled)
        {
            ServiceManager.SetStartMode(WindowsUpdateService, ServiceStartMode.Manual);
            Add(messages, "启动更新服务", "wuauserv 原为 Disabled，已调整为 Manual。", true);
        }

        await ServiceManager.StartAsync(
            WindowsUpdateService,
            ServiceTimeout,
            cancellationToken).ConfigureAwait(false);

        Add(
            messages,
            "兼容旧版状态",
            "旧版没有保存原所有者和 SDDL，已完成可确认恢复，但无法还原未知的历史权限。",
            true);
        Report(progress, 100, "兼容修复完成", "Windows Update 服务已启动。", messages, true);

        return Result(
            OperationOutcome.SucceededWithWarnings,
            "自动更新已开启；旧版权限只能进行保守恢复。",
            messages);
    }

    private static async Task ApplyWorldDenyAsync(
        string path,
        bool recursive,
        CancellationToken cancellationToken)
    {
        await TakeOwnershipAsync(path, recursive, cancellationToken).ConfigureAwait(false);
        var arguments = new List<string> { path, "/deny", "*S-1-1-0:(F)", "/C", "/Q" };
        if (recursive)
        {
            arguments.Add("/T");
        }

        var result = await CommandRunner.RunAsync(
            Path.Combine(Environment.SystemDirectory, "icacls.exe"),
            arguments,
            cancellationToken).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException($"添加拒绝规则失败：{path}（{result.ExitCode}）");
        }
    }

    private static async Task RemoveWorldDenyAsync(
        string path,
        bool recursive,
        CancellationToken cancellationToken)
    {
        await TakeOwnershipAsync(path, recursive, cancellationToken).ConfigureAwait(false);
        var arguments = new List<string> { path, "/remove:d", "*S-1-1-0", "/C", "/Q" };
        if (recursive)
        {
            arguments.Add("/T");
        }

        var result = await CommandRunner.RunAsync(
            Path.Combine(Environment.SystemDirectory, "icacls.exe"),
            arguments,
            cancellationToken).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException($"移除拒绝规则失败：{path}（{result.ExitCode}）");
        }
    }

    private static async Task TakeOwnershipAsync(
        string path,
        bool recursive,
        CancellationToken cancellationToken)
    {
        var arguments = new List<string> { "/F", path, "/A" };
        if (recursive)
        {
            arguments.AddRange(["/R", "/D", "Y"]);
        }

        var result = await CommandRunner.RunAsync(
            Path.Combine(Environment.SystemDirectory, "takeown.exe"),
            arguments,
            cancellationToken).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException($"取得所有权失败：{path}（{result.ExitCode}）");
        }
    }

    private static async Task StopMoUsoProcessesAsync(
        List<OperationMessage> messages,
        CancellationToken cancellationToken)
    {
        var trustedRoots = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "UUS"),
            WindowsUpdatePaths.ProgramDataUus,
        };

        foreach (var process in Process.GetProcessesByName("MoUsoCoreWorker"))
        {
            using (process)
            {
                try
                {
                    var fileName = process.MainModule?.FileName;
                    if (string.IsNullOrWhiteSpace(fileName)
                        || !trustedRoots.Any(root => IsPathUnder(fileName, root)))
                    {
                        Add(messages, "停止更新协调进程", $"跳过无法确认路径的进程 {process.Id}。", true);
                        continue;
                    }

                    process.Kill(false);
                    await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (InvalidOperationException)
                {
                    // The process exited between enumeration and inspection.
                }
            }
        }
    }

    private async Task SecureStateDirectoryAsync(
        List<OperationMessage> messages,
        CancellationToken cancellationToken)
    {
        var result = await CommandRunner.RunAsync(
            Path.Combine(Environment.SystemDirectory, "icacls.exe"),
            [
                stateStore.RootPath,
                "/inheritance:r",
                "/grant:r",
                "*S-1-5-18:(OI)(CI)(F)",
                "*S-1-5-32-544:(OI)(CI)(F)",
                "/Q",
            ],
            cancellationToken).ConfigureAwait(false);

        if (!result.Succeeded)
        {
            Add(messages, "保护恢复快照", "无法收紧状态目录 ACL，操作继续但应检查 ProgramData 权限。", true);
        }
    }

    private static void VerifyDisabled(SystemSnapshot snapshot)
    {
        if (ServiceManager.Query(WindowsUpdateService).RunState != ServiceRunState.Stopped)
        {
            throw new InvalidOperationException("wuauserv 未进入 Stopped 状态。");
        }

        if (!SecurityDescriptorService.HasWorldDeny(WindowsUpdatePaths.Download))
        {
            throw new InvalidOperationException("Download 目录没有生效的 Everyone 拒绝规则。");
        }

        foreach (var item in snapshot.Paths.Where(path => path.Role == "MoUsoExecutable" && File.Exists(path.Path)))
        {
            if (!SecurityDescriptorService.HasWorldDeny(item.Path))
            {
                throw new InvalidOperationException($"文件拒绝规则未生效：{item.Path}");
            }
        }
    }

    private static void VerifyEnabled()
    {
        if (!Directory.Exists(WindowsUpdatePaths.Download))
        {
            throw new DirectoryNotFoundException("Download 目录没有恢复。");
        }

        if (SecurityDescriptorService.HasWorldDeny(WindowsUpdatePaths.Download))
        {
            throw new InvalidOperationException("Download 目录仍包含 Everyone 拒绝规则。");
        }

        if (ServiceManager.Query(WindowsUpdateService).StartMode == ServiceStartMode.Disabled)
        {
            throw new InvalidOperationException("wuauserv 仍处于 Disabled 启动类型。");
        }
    }

    private static bool TryHasWorldDeny(string path, List<string> details)
    {
        try
        {
            return SecurityDescriptorService.HasWorldDeny(path);
        }
        catch (Exception exception)
        {
            details.Add($"无法读取 ACL：{path}；{exception.Message}");
            return false;
        }
    }

    private static bool TryHasWorldDeny(string path, List<OperationMessage> messages)
    {
        try
        {
            return SecurityDescriptorService.HasWorldDeny(path);
        }
        catch (Exception exception)
        {
            Add(messages, "读取文件权限", $"{path}：{exception.Message}", true);
            return false;
        }
    }

    private static bool IsPathUnder(string candidate, string root)
    {
        var fullCandidate = Path.GetFullPath(candidate);
        var fullRoot = Path.GetFullPath(root)
            .TrimEnd(Path.DirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        return fullCandidate.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase);
    }

    private static void EnsureElevated()
    {
        if (!SecurityDescriptorService.IsElevated())
        {
            throw new UnauthorizedAccessException("需要管理员权限才能修改 Windows Update 配置。");
        }
    }

    private static void Report(
        IProgress<OperationProgress>? progress,
        int percentage,
        string step,
        string detail,
        List<OperationMessage> messages,
        bool warning = false)
    {
        Add(messages, step, detail, warning);
        progress?.Report(new OperationProgress(percentage, step, detail, warning));
    }

    private static void Add(
        List<OperationMessage> messages,
        string step,
        string detail,
        bool warning = false) => messages.Add(new OperationMessage(step, detail, warning));

    private static OperationResult Result(
        OperationOutcome outcome,
        string summary,
        List<OperationMessage> messages) => new(outcome, summary, messages.ToArray());
}
