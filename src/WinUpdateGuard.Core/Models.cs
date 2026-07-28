namespace WinUpdateGuard.Core;

public enum UpdateMode
{
    Enabled,
    Disabled,
    PartiallyDisabled,
    Unknown,
}

public enum OperationOutcome
{
    Succeeded,
    SucceededWithWarnings,
    Failed,
}

public enum SnapshotPhase
{
    Disabling,
    Disabled,
    Enabling,
    Failed,
}

public enum ServiceStartMode
{
    Automatic,
    Manual,
    Disabled,
    Unknown,
}

public enum ServiceRunState
{
    Stopped,
    StartPending,
    StopPending,
    Running,
    Unknown,
}

public sealed record OperationProgress(
    int Percentage,
    string Step,
    string Detail,
    bool IsWarning = false);

public sealed record OperationMessage(string Step, string Detail, bool IsWarning = false);

public sealed record OperationResult(
    OperationOutcome Outcome,
    string Summary,
    IReadOnlyList<OperationMessage> Messages)
{
    public bool IsSuccess => Outcome is not OperationOutcome.Failed;
}

public sealed record ServiceSnapshot(
    string Name,
    ServiceStartMode StartMode,
    ServiceRunState RunState);

public sealed record PathSnapshot(
    string Path,
    bool Existed,
    string? SecurityDescriptor,
    string Role,
    string? BackupPath = null);

public sealed class SystemSnapshot
{
    public int SchemaVersion { get; init; } = 1;

    public string ToolVersion { get; init; } = "1.0.0";

    public DateTimeOffset CreatedUtc { get; init; } = DateTimeOffset.UtcNow;

    public string WindowsVersion { get; init; } = Environment.OSVersion.VersionString;

    public SnapshotPhase Phase { get; set; } = SnapshotPhase.Disabling;

    public Dictionary<string, ServiceSnapshot> Services { get; init; } =
        new(StringComparer.OrdinalIgnoreCase);

    public List<PathSnapshot> Paths { get; init; } = [];
}

public sealed record SystemInspection(
    UpdateMode Mode,
    bool IsElevated,
    bool HasActiveSnapshot,
    bool IsLegacyState,
    ServiceSnapshot? WindowsUpdateService,
    bool DownloadExists,
    bool DownloadBackupExists,
    bool DownloadIsBlocked,
    int BlockedMoUsoFiles,
    IReadOnlyList<string> Details);
