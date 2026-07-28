using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using WinUpdateGuard.Core;
using WinUpdateGuard.Windows;

namespace WinUpdateGuard.App;

public partial class MainWindow : Window, IDisposable
{
    private readonly WindowsUpdateController controller = new();
    private readonly ObservableCollection<OperationProgress> activity = [];
    private bool isBusy;

    public MainWindow()
    {
        InitializeComponent();
        ActivityList.ItemsSource = activity;
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        await RefreshStatusAsync();
    }

    public void Dispose()
    {
        controller.Dispose();
        GC.SuppressFinalize(this);
    }

    private void Window_Closed(object? sender, EventArgs e) => Dispose();

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        if (!isBusy)
        {
            await RefreshStatusAsync();
        }
    }

    private async void DisableButton_Click(object sender, RoutedEventArgs e) =>
        await RunOperationAsync(disable: true);

    private async void EnableButton_Click(object sender, RoutedEventArgs e) =>
        await RunOperationAsync(disable: false);

    private void OpenStateFolder_Click(object sender, RoutedEventArgs e)
    {
        var path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "WinUpdateGuard");
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo("explorer.exe", path) { UseShellExecute = true });
    }

    private async Task RunOperationAsync(bool disable)
    {
        if (isBusy)
        {
            return;
        }

        SetBusy(true);
        activity.Clear();
        OperationProgressBar.Value = 0;

        try
        {
            var progress = new Progress<OperationProgress>(item =>
            {
                OperationProgressBar.Value = item.Percentage;
                activity.Add(item);
                ActivityList.ScrollIntoView(item);
            });

            var result = disable
                ? await controller.DisableAsync(progress)
                : await controller.EnableAsync(progress);

            var displayed = activity
                .Select(item => (item.Step, item.Detail))
                .ToHashSet();
            foreach (var message in result.Messages)
            {
                if (displayed.Add((message.Step, message.Detail)))
                {
                    activity.Add(new OperationProgress(
                        (int)OperationProgressBar.Value,
                        message.Step,
                        message.Detail,
                        message.IsWarning));
                }
            }

            activity.Add(new OperationProgress(
                result.IsSuccess ? 100 : (int)OperationProgressBar.Value,
                result.Outcome == OperationOutcome.Failed ? "操作失败" : "操作完成",
                result.Summary,
                result.Outcome != OperationOutcome.Succeeded));

            if (result.IsSuccess)
            {
                OperationProgressBar.Value = 100;
            }
        }
        catch (Exception exception)
        {
            activity.Add(new OperationProgress(
                (int)OperationProgressBar.Value,
                "未处理错误",
                exception.Message,
                true));
        }
        finally
        {
            SetBusy(false);
            await RefreshStatusAsync();
        }
    }

    private async Task RefreshStatusAsync()
    {
        try
        {
            var inspection = await controller.InspectAsync();
            ApplyInspection(inspection);
        }
        catch (Exception exception)
        {
            StatusTitle.Text = "无法读取系统状态";
            StatusDescription.Text = exception.Message;
            StatusDot.Background = BrushFrom("#E2A640");
        }
    }

    private void ApplyInspection(SystemInspection inspection)
    {
        var service = inspection.WindowsUpdateService;
        var serviceText = service is null
            ? "wuauserv 状态未知"
            : $"wuauserv：{service.RunState} / {service.StartMode}";

        switch (inspection.Mode)
        {
            case UpdateMode.Enabled:
                StatusTitle.Text = "自动更新已开启";
                StatusDescription.Text = $"未检测到本工具管理的阻断规则。{serviceText}";
                StatusDot.Background = BrushFrom("#AFCF54");
                break;
            case UpdateMode.Disabled:
                StatusTitle.Text = inspection.IsLegacyState ? "自动更新已关闭 · 旧版状态" : "自动更新已关闭";
                StatusDescription.Text = inspection.IsLegacyState
                    ? "检测到旧版工具的拒绝 ACL；可以点击开启执行兼容修复。"
                    : $"恢复快照有效，Download 与 {inspection.BlockedMoUsoFiles} 个协调文件已受控。";
                StatusDot.Background = BrushFrom("#E45C43");
                break;
            case UpdateMode.PartiallyDisabled:
                StatusTitle.Text = "更新配置不完整";
                StatusDescription.Text = "只检测到部分阻断状态，建议点击开启恢复后再重新关闭。";
                StatusDot.Background = BrushFrom("#F0B649");
                break;
            default:
                StatusTitle.Text = "更新状态未知";
                StatusDescription.Text = string.Join("  ", inspection.Details);
                StatusDot.Background = BrushFrom("#95A3A6");
                break;
        }

        if (activity.Count == 0)
        {
            activity.Add(new OperationProgress(
                0,
                "状态检测",
                inspection.Details.Count == 0
                    ? $"检测完成。{serviceText}"
                    : string.Join(" ", inspection.Details),
                inspection.Mode is UpdateMode.PartiallyDisabled or UpdateMode.Unknown));
        }
    }

    private void SetBusy(bool busy)
    {
        isBusy = busy;
        DisableButton.IsEnabled = !busy;
        EnableButton.IsEnabled = !busy;
    }

    private static SolidColorBrush BrushFrom(string color) =>
        new((Color)ColorConverter.ConvertFromString(color));
}
