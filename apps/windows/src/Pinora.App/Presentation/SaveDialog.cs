using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;

namespace Pinora.App.Presentation;

internal static class SaveDialog
{
    internal static Task<SaveTarget?> Choose(SaveFileDialog dialog, Func<SaveFileDialog, bool?> show,
        CancellationToken token)
    {
        // The native result alone doesn't say whether the user approved a replacement.
        dialog.OverwritePrompt = false;
        dialog.AddToRecent = false;
        return SaveTarget.Choose(() => show(dialog) == true ? dialog.FileName : null, Confirm, token);
    }

    private static bool Confirm(string path) =>
        MessageBox.Show(Ui.Chinese ? $"文件已存在。要替换它吗？\n\n{path}" : $"This file already exists. Replace it?\n\n{path}",
            "Pinora", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
}
