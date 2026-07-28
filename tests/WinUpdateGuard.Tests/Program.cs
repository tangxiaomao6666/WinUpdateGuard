using WinUpdateGuard.Core;

namespace WinUpdateGuard.Tests;

internal static class Program
{
    public static int Main()
    {
        var tests = new (string Name, Action Run)[]
        {
            ("No blockers means enabled", () => AssertMode(
                UpdateMode.Enabled,
                ServiceRunState.Stopped,
                downloadBlocked: false,
                blockedFiles: 0,
                hasBackup: false)),
            ("Blocked download and stopped service means disabled", () => AssertMode(
                UpdateMode.Disabled,
                ServiceRunState.Stopped,
                downloadBlocked: true,
                blockedFiles: 1,
                hasBackup: true)),
            ("Running service with blockers means partial", () => AssertMode(
                UpdateMode.PartiallyDisabled,
                ServiceRunState.Running,
                downloadBlocked: true,
                blockedFiles: 1,
                hasBackup: true)),
            ("Backup alone means partial", () => AssertMode(
                UpdateMode.PartiallyDisabled,
                ServiceRunState.Stopped,
                downloadBlocked: false,
                blockedFiles: 0,
                hasBackup: true)),
            ("Missing service with file blocker means partial", () => AssertMode(
                UpdateMode.PartiallyDisabled,
                null,
                downloadBlocked: false,
                blockedFiles: 1,
                hasBackup: false)),
            ("Failed result is not successful", () =>
            {
                var result = new OperationResult(OperationOutcome.Failed, "failed", []);
                Assert(!result.IsSuccess, "失败结果被标记为成功。");
            }),
            ("Warning result is successful", () =>
            {
                var result = new OperationResult(
                    OperationOutcome.SucceededWithWarnings,
                    "warning",
                    []);
                Assert(result.IsSuccess, "带警告的成功结果被标记为失败。");
            }),
            ("Snapshot defaults are recoverable", () =>
            {
                var snapshot = new SystemSnapshot();
                Assert(snapshot.SchemaVersion == 1, "快照格式版本不正确。");
                Assert(snapshot.Phase == SnapshotPhase.Disabling, "快照初始阶段不正确。");
                Assert(snapshot.Services.Comparer.Equals(
                    StringComparer.OrdinalIgnoreCase), "服务字典必须忽略大小写。");
            }),
        };

        var failed = 0;
        foreach (var test in tests)
        {
            try
            {
                test.Run();
                Console.WriteLine($"PASS  {test.Name}");
            }
            catch (Exception exception)
            {
                failed++;
                Console.Error.WriteLine($"FAIL  {test.Name}: {exception.Message}");
            }
        }

        Console.WriteLine($"{tests.Length - failed}/{tests.Length} checks passed.");
        return failed == 0 ? 0 : 1;
    }

    private static void AssertMode(
        UpdateMode expected,
        ServiceRunState? serviceState,
        bool downloadBlocked,
        int blockedFiles,
        bool hasBackup)
    {
        var actual = UpdateStateEvaluator.Determine(
            serviceState,
            downloadBlocked,
            blockedFiles,
            hasBackup);
        Assert(actual == expected, $"预期 {expected}，实际 {actual}。");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
