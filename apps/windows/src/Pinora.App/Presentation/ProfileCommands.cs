using System;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Pinora.App.Workflows;

namespace Pinora.App.Presentation;

internal static class ProfileCommands
{
    private enum Operation { Load, Save, Delete }

    internal static void Add(Window window, Panel panel, TextBlock status, ServiceKind kind,
        Func<ServiceProfile> read, Action<ServiceProfile> apply, IRemoteSlots? slots = null)
    {
        bool remote = kind != ServiceKind.LocalTranslation;
        bool presets = kind is ServiceKind.RemoteOcr or ServiceKind.RemoteTranslation;
        var bar = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        bar.Children.Add(new TextBlock { Text = Ui.Chinese ? "服务配置" : "Profile",
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) });
        panel.Children.Add(bar);
        void AddButton(Operation operation, string icon, string label)
        {
            var button = new Button();
            CommandIcon.Apply(button, icon, label);
            AutomationProperties.SetAutomationId(button, operation + "Profile");
            button.Click += async (_, _) => await Execute(operation);
            bar.Children.Add(button);
        }
        AddButton(Operation.Load, "\uE8E5", Ui.Chinese ? "载入配置（不发送）" : "Load profile without sending");
        AddButton(Operation.Save, "\uE74E", presets
            ? (Ui.Chinese ? "保存为默认配置（不含密钥）" : "Save as default profile without the key")
            : (Ui.Chinese ? "保存配置（不含密钥）" : "Save profile without secrets"));
        AddButton(Operation.Delete, "\uE74D", presets
            ? (Ui.Chinese ? "删除默认配置（保留密钥）" : "Delete default profile and keep the key")
            : (Ui.Chinese ? "删除配置（保留密钥）" : "Delete profile and keep credentials"));

        async Task Execute(Operation operation)
        {
            if (!panel.IsEnabled || !window.IsEnabled || !window.IsVisible) return;
            try
            {
                string? json = operation == Operation.Save ? read().Encode(kind) : null;
                var store = slots ?? RemoteProxyStore.Slots;
                window.IsEnabled = false;
                ProfileChoice? current = remote && operation != Operation.Load
                    ? await Task.Run(() => ProfileChoice.ReadDefault(kind, store)) : null;
                if (!window.IsVisible) return;
                if (operation != Operation.Load)
                {
                    string prompt = Prompt(operation, presets);
                    if (MessageBox.Show(window, prompt, window.Title, MessageBoxButton.YesNo, MessageBoxImage.Question,
                        MessageBoxResult.No) != MessageBoxResult.Yes || !window.IsVisible) return;
                }
                ServiceProfile? profile = null;
                if (current != null) await Task.Run(() => current.WriteDefault(json, store));
                else if (remote)
                {
                    profile = await Load(window, status, kind, store);
                    if (profile == null) return;
                }
                else profile = await Task.Run(() =>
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
                    Operation.Save when presets => Ui.Chinese ? "已保存为默认配置，不含密钥。" : "Default profile saved without the key.",
                    Operation.Delete when presets => Ui.Chinese ? "已删除默认配置，保留密钥。" : "Default profile deleted. Key retained.",
                    Operation.Save => Ui.Chinese ? "已保存配置，不含密钥或密码。" : "Profile saved without secrets.",
                    _ => Ui.Chinese ? "已删除配置，未删除密钥或密码。" : "Profile deleted. Credentials unchanged."
                };
            }
            catch (Win32Exception error) when (!remote && error.NativeErrorCode == 1168)
            {
                if (window.IsVisible) status.Text = Ui.Chinese ? "尚未保存配置。" : "No saved profile.";
            }
            catch (Exception)
            {
                if (!window.IsVisible) return;
                status.Text = remote
                    ? (Ui.Chinese ? "配置已变更或不可用。请检查「设置 → 远程服务」和 Windows 凭据管理器后重试。"
                        : "Profile changed or unavailable. Review Settings → Remote services and Windows Credential Manager, then retry.")
                    : (Ui.Chinese ? "配置操作失败，请检查字段或 Windows 凭据管理器。"
                        : "Profile operation failed. Check the fields and Windows Credential Manager.");
            }
            finally { window.IsEnabled = true; }
        }
    }

    private static async Task<ServiceProfile?> Load(Window window, TextBlock status, ServiceKind kind, IRemoteSlots slots)
    {
        var choices = await Task.Run(() => ProfileChoice.Read(kind, slots));
        if (!window.IsVisible) return null;
        if (choices.Count == 0)
        {
            status.Text = Ui.Chinese ? "尚未保存配置。" : "No saved profile.";
            return null;
        }

        var selected = choices[0];
        if (choices.Count != 1 || !selected.Slot.IsDefault || !selected.Available)
        {
            if (kind == ServiceKind.MicroBin) throw new InvalidOperationException();
            var picker = new ProfilePicker(window, choices);
            if (picker.ShowDialog() != true || !window.IsVisible || picker.Selected == null) return null;
            selected = picker.Selected;
        }
        return await Task.Run(() => selected.Verify(slots));
    }

    private static string Prompt(Operation operation, bool presets)
    {
        if (presets)
            return operation == Operation.Save
                ? (Ui.Chinese ? "将当前配置保存为此用途的默认配置？仅替换默认项，不保存密钥、原文或截图。"
                    : "Save as the default profile for this task? Only the default will be replaced. Keys, input text and images are excluded.")
                : (Ui.Chinese ? "仅删除此用途的默认配置？命名配置和密钥将保留。"
                    : "Delete only the default profile for this task? Named profiles and keys will be kept.");
        return operation == Operation.Save
            ? (Ui.Chinese ? "将当前服务配置保存到本机 Windows 凭据管理器并替换同类配置？不保存截图、原文、密钥或密码。" :
                "Replace this profile in Windows Credential Manager? Images, input text, keys and passwords are excluded.")
            : (Ui.Chinese ? "删除此类服务配置？已保存的密钥或密码需另外删除。" :
                "Delete this profile? Stored keys and passwords must be removed separately.");
    }
}
