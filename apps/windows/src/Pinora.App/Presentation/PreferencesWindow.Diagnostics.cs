using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using Microsoft.Win32;

namespace Pinora.App.Presentation;

public partial class PreferencesWindow
{
    private static readonly CaptureDiagnostics Diagnostics = CaptureDiagnostics.Session;

    private void InitializeDiagnostics()
    {
        LogTitle.Text = Ui.Chinese ? "诊断日志" : "Diagnostic log";
        RecordLog.Content = Ui.Chinese ? "记录本次运行的截图与远程服务事件" : "Record capture and remote service events for this session";
        RecordLog.IsChecked = Diagnostics.Recording;
        LogHint.Text = Ui.Chinese
            ? "开启后复现问题，再导出日志。开关立即生效，停止后仍可导出。仅在内存中保留最近 500 条记录，退出即清空。包含版本、时间、操作耗时、显示器数量、错误码、远程操作阶段、耗时区间和响应状态，不含截图、文本、地址或凭据，不会自动上传。"
            : "Enable, reproduce the issue, then export. Changes are immediate. Stopping keeps the last 500 events in memory until exit. Includes versions, times, durations, display counts, error codes, remote stages, duration ranges and status codes. No content, addresses, credentials or automatic uploads.";
        AutomationProperties.SetHelpText(RecordLog, LogHint.Text);
        ExportLog.Content = Ui.Chinese ? "导出日志…" : "Export log…";
        ClearLog.Content = Ui.Chinese ? "清空记录" : "Clear log";
        RecordLog.Click += (_, _) =>
        {
            Diagnostics.Recording = RecordLog.IsChecked == true;
            LogStatus.Text = Diagnostics.Recording ? (Ui.Chinese ? "正在记录" : "Recording")
                : (Ui.Chinese ? "已停止记录" : "Recording stopped");
        };
    }

    private void ClearDiagnostics(object sender, RoutedEventArgs e)
    {
        Diagnostics.Clear();
        LogStatus.Text = Ui.Chinese ? "已清空内存中的记录。" : "In-memory log cleared.";
    }

    private async void ExportDiagnostics(object sender, RoutedEventArgs e)
    {
        var snapshot = Diagnostics.Snapshot();
        if (snapshot.Length == 0)
        {
            LogStatus.Text = Ui.Chinese ? "暂无记录。请开启记录后复现问题，再导出。" : "No events yet. Enable recording and reproduce the issue.";
            return;
        }
        var dialog = new SaveFileDialog
        {
            FileName = $"Pinora-{DateTime.Now:yyyyMMdd-HHmmss}.txt",
            Filter = Ui.Chinese ? "文本文件 (*.txt)|*.txt" : "Text file (*.txt)|*.txt",
            DefaultExt = ".txt"
        };
        using var request = new CancellationTokenSource();
        void CancelExport(object? sender, EventArgs args) => request.Cancel();
        Closed += CancelExport;
        ExportLog.IsEnabled = ClearLog.IsEnabled = false;
        try
        {
            var destination = await SaveDialog.Choose(dialog, d => d.ShowDialog(this), request.Token);
            if (destination == null || closed) return;
            await Task.Run(() => CaptureDiagnostics.Export(destination, RunningVersion, snapshot, request.Token), request.Token);
            if (closed) return;
            LogStatus.Text = Ui.Chinese ? $"已导出 {snapshot.Length} 条记录。分享前请检查文件。"
                : $"Exported {snapshot.Length} events. Review the file before sharing.";
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException
            or ArgumentException or NotSupportedException or System.Runtime.InteropServices.COMException)
        {
            if (!closed) LogStatus.Text = Ui.Chinese ? "无法导出日志。请尝试其他保存位置。" : "Export failed. Try another location.";
        }
        finally
        {
            Closed -= CancelExport;
            if (!closed) ExportLog.IsEnabled = ClearLog.IsEnabled = true;
        }
    }
}
