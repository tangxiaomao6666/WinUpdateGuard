namespace WinUpdateGuard.Core;

public interface IUpdateController
{
    Task<SystemInspection> InspectAsync(CancellationToken cancellationToken = default);

    Task<OperationResult> DisableAsync(
        IProgress<OperationProgress>? progress = null,
        CancellationToken cancellationToken = default);

    Task<OperationResult> EnableAsync(
        IProgress<OperationProgress>? progress = null,
        CancellationToken cancellationToken = default);
}
