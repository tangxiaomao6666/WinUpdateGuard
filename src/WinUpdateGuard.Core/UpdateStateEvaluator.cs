namespace WinUpdateGuard.Core;

public static class UpdateStateEvaluator
{
    public static UpdateMode Determine(
        ServiceRunState? windowsUpdateState,
        bool downloadBlocked,
        int blockedMoUsoFiles,
        bool hasDownloadBackup)
    {
        var hasBlockers = downloadBlocked || blockedMoUsoFiles > 0 || hasDownloadBackup;
        if (!hasBlockers)
        {
            return UpdateMode.Enabled;
        }

        return downloadBlocked && windowsUpdateState == ServiceRunState.Stopped
            ? UpdateMode.Disabled
            : UpdateMode.PartiallyDisabled;
    }
}
