using System.Text.Json;
using System.Text.Json.Serialization;
using WinUpdateGuard.Core;

namespace WinUpdateGuard.Windows;

internal sealed class StateStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string RootPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "WinUpdateGuard");

    public string StatePath => Path.Combine(RootPath, "state.json");

    private static string PreviousRootPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "Win11UpdateTool");

    private static string PreviousStatePath => Path.Combine(PreviousRootPath, "state.json");

    public bool Exists => File.Exists(StatePath) || File.Exists(PreviousStatePath);

    public async Task<SystemSnapshot?> LoadAsync(CancellationToken cancellationToken)
    {
        if (!Exists)
        {
            return null;
        }

        var sourcePath = File.Exists(StatePath) ? StatePath : PreviousStatePath;
        SystemSnapshot? snapshot;
        await using (var stream = File.OpenRead(sourcePath))
        {
            snapshot = await JsonSerializer.DeserializeAsync<SystemSnapshot>(
                stream,
                JsonOptions,
                cancellationToken).ConfigureAwait(false);
        }

        if (sourcePath == PreviousStatePath && snapshot is not null)
        {
            await SaveAsync(snapshot, cancellationToken).ConfigureAwait(false);
            ArchiveFile(PreviousStatePath, "pre-rename-state");
        }

        return snapshot;
    }

    public async Task SaveAsync(
        SystemSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(RootPath);
        var temporaryPath = Path.Combine(RootPath, $"state.{Guid.NewGuid():N}.tmp");

        try
        {
            await using (var stream = new FileStream(
                temporaryPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                4096,
                FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(
                    stream,
                    snapshot,
                    JsonOptions,
                    cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            File.Move(temporaryPath, StatePath, true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    public void Archive()
    {
        if (File.Exists(StatePath))
        {
            ArchiveFile(StatePath, "state");
        }

        if (File.Exists(PreviousStatePath))
        {
            ArchiveFile(PreviousStatePath, "pre-rename-state");
        }
    }

    private void ArchiveFile(string sourcePath, string prefix)
    {
        var history = Path.Combine(RootPath, "history");
        Directory.CreateDirectory(history);
        var destination = Path.Combine(
            history,
            $"{prefix}-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}.json");
        File.Move(sourcePath, destination, false);
    }
}
