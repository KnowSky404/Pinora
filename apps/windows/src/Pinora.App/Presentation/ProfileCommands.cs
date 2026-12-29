using System;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Pinora.App.Workflows;

namespace Pinora.App.Presentation;

internal static class ProfileCommands
{
    private enum Operation { Load, Save, Delete }

    internal static void Add(Window window, Panel panel, TextBlock status, ServiceKind kind,
        Func<ServiceProfile> read, Action<ServiceProfile> apply)
    {
        var bar = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        bar.Children.Add(new TextBlock { Text = Ui.Chinese ? "服务配置" : "Profile",
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) });
        panel.Children.Add(bar);
        void AddButton(Operation operation, string icon, string label)
        {
            var button = new Button();
            CommandIcon.Apply(button, icon, label);
            button.Click += async (_, _) => await Execute(operation);
            bar.Children.Add(button);
        }
        AddButton(Operation.Load, "\uE8E5", Ui.Chinese ? "载入配置（不发送）" : "Load profile without sending");
        AddButton(Operation.Save, "\uE74E", Ui.Chinese ? "保存配置（不含密钥）" : "Save profile without secrets");
        AddButton(Operation.Delete, "\uE74D", Ui.Chinese ? "删除配置（保留密钥）" : "Delete profile and keep credentials");

        async Task Execute(Operation operation)
        {
            if (!window.IsEnabled || !window.IsVisible) return;
            try
            {
                string? json = operation == Operation.Save ? read().Encode(kind) : null;
                if (operation != Operation.Load)
                {
                    string prompt = operation == Operation.Save
                        ? (Ui.Chinese ? "将当前服务配置保存到本机 Windows 凭据管理器并替换同类配置？不保存截图、原文、密钥或密码。" :
                            "Replace this profile in Windows Credential Manager? Images, input text, keys and passwords are excluded.")
                        : (Ui.Chinese ? "删除此类服务配置？已保存的密钥或密码需另外删除。" :
                            "Delete this profile? Stored keys and passwords must be removed separately.");
                    if (MessageBox.Show(window, prompt, window.Title, MessageBoxButton.YesNo, MessageBoxImage.Question,
                        MessageBoxResult.No) != MessageBoxResult.Yes || !window.IsVisible) return;
                }
                window.IsEnabled = false;
                var profile = await Task.Run(() =>
                {
                    lock (RemoteProxyStore.Gate)
                    {
                        var slot = ServiceProfile.Slot(kind);
                        if (operation == Operation.Load) return ServiceProfile.Decode(kind, slot.Read());
                        if (operation == Operation.Save) slot.Store(json!);
                        else slot.Forget();
                        return null;
                    }
                });
                if (!window.IsVisible) return;
                if (profile != null) apply(profile);
                status.Text = operation switch
                {
                    Operation.Load => Ui.Chinese ? "已载入，请核对服务配置。尚未发送。" : "Profile loaded. Review before sending.",
                    Operation.Save => Ui.Chinese ? "已保存配置，不含密钥或密码。" : "Profile saved without secrets.",
                    _ => Ui.Chinese ? "已删除配置，未删除密钥或密码。" : "Profile deleted. Credentials unchanged."
                };
            }
            catch (Win32Exception error) when (error.NativeErrorCode == 1168)
            {
                status.Text = Ui.Chinese ? "尚未保存配置。" : "No saved profile.";
            }
            catch (Exception)
            {
                status.Text = Ui.Chinese ? "配置操作失败，请检查字段或 Windows 凭据管理器。" :
                    "Profile operation failed. Check the fields and Windows Credential Manager.";
            }
            finally { window.IsEnabled = true; }
        }
    }
}
