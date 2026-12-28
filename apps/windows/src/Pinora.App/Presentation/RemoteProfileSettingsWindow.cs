using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Pinora.App.Workflows;

namespace Pinora.App.Presentation;

internal sealed class RemoteProfileSettingsWindow : Window
{
    public RemoteProfileSettingsWindow(ServiceKind initial = ServiceKind.RemoteOcr)
    {
        SetResourceReference(StyleProperty, "Dialog");
        SetResourceReference(BackgroundProperty, "Surface");
        DialogLayout.Track(this);
        Title = Ui.Chinese ? "远程服务配置" : "Remote service profiles";
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Width = 530;
        SizeToContent = SizeToContent.Height;

        var content = new StackPanel { Margin = new Thickness(16) };
        Content = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        content.Children.Add(new TextBlock
        {
            Text = Ui.Chinese
                ? "这里仅管理端点配置，不发送图片。密钥和密码仍在各服务的工作窗口单独管理。"
                : "Manage endpoints without sending images. API keys and passwords stay in their service windows.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12)
        });
        var tabs = new TabControl();
        content.Children.Add(tabs);
        foreach (var kind in new[] { ServiceKind.RemoteOcr, ServiceKind.MicroBin })
        {
            var tab = BuildProfile(kind, kind == ServiceKind.RemoteOcr ? Ui.RemoteOCR : "MicroBin");
            AutomationProperties.SetAutomationId(tab, "Profile-" + kind);
            tabs.Items.Add(tab);
            if (initial == kind) tabs.SelectedItem = tab;
        }
        content.Children.Add(new Button
        {
            Content = Ui.Close, IsCancel = true, MinWidth = 84, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        });
        Loaded += (_, _) => ((TabItem)tabs.SelectedItem).Focus();
    }

    private TabItem BuildProfile(ServiceKind kind, string title)
    {
        bool upload = kind == ServiceKind.MicroBin;
        var panel = new StackPanel { Margin = new Thickness(12) };
        var address = AddField(panel, Ui.Chinese ? "HTTPS 基础地址" : "HTTPS base URL");
        var modelOrUser = AddField(panel, upload
            ? (Ui.Chinese ? "用户名（可选）" : "Username (optional)")
            : (Ui.Chinese ? "模型" : "Model"));
        var autoCopy = new CheckBox
        {
            Content = Ui.Chinese ? "上传成功后自动复制回执" : "Copy receipt after successful upload",
            Visibility = upload ? Visibility.Visible : Visibility.Collapsed,
            Margin = new Thickness(0, 6, 0, 6)
        };
        panel.Children.Add(autoCopy);
        var commands = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        panel.Children.Add(commands);
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        panel.Children.Add(status);
        ProfileCommands.Add(this, commands, status, kind,
            () => upload ? new(kind, address.Text.Trim(), User: modelOrUser.Text.Trim(), AutoCopy: autoCopy.IsChecked == true)
                : new(kind, address.Text.Trim(), modelOrUser.Text.Trim()),
            profile =>
            {
                address.Text = profile.Address;
                modelOrUser.Text = upload ? profile.User : profile.Model;
                autoCopy.IsChecked = profile.AutoCopy;
            });
        return new TabItem { Header = title, Content = panel };
    }

    private static TextBox AddField(Panel panel, string caption)
    {
        var field = new TextBox { Padding = new Thickness(6) };
        panel.Children.Add(new Label { Content = caption, Target = field });
        panel.Children.Add(field);
        return field;
    }
}
