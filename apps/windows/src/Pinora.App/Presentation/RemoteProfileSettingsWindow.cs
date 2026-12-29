using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Pinora.App.Workflows;

namespace Pinora.App.Presentation;

internal sealed class RemoteProfileSettingsWindow : Window
{
    private readonly ServiceKind kind;
    private readonly ProfileSlot slot;
    private readonly RemoteSettingsDraft settings;
    internal ProfileEntry? Draft { get; private set; }
    internal Func<string, bool>? ConfirmDelete { get; set; }
    internal TextBox? ProfileName { get; }
    internal TextBox Address { get; }
    internal TextBox ModelOrUser { get; }
    internal ComboBox Target { get; } = new() { Padding = new Thickness(6) };
    internal CheckBox AutoCopy { get; } = new() { Content = Ui.CopyVerifiedURLOnSuccess };
    internal Button FillProfile { get; } = new();
    internal ContextMenu FillMenu { get; } = new() { Placement = PlacementMode.Bottom };
    internal Button ApplyDraft { get; } = new() { IsDefault = true };
    internal Button DeleteProfile { get; } = new();
    internal TextBlock Status { get; } = new() { TextWrapping = TextWrapping.Wrap };

    internal RemoteProfileSettingsWindow(ProfileSlot slot, RemoteSettingsDraft settings)
    {
        this.slot = slot;
        this.settings = settings;
        kind = slot.Kind;
        var entry = settings.Entry(slot);
        var initial = entry?.Profile;
        Title = kind switch
        {
            ServiceKind.RemoteOcr => Ui.RemoteOCR,
            ServiceKind.RemoteTranslation => Ui.RemoteTranslation,
            ServiceKind.MicroBin => Ui.Chinese ? "MicroBin 图片分享" : "MicroBin sharing",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        if (!slot.IsDefault) Title += $" · {slot.Number}";
        AutomationProperties.SetAutomationId(this, "Profile-" + kind);
        SetResourceReference(StyleProperty, "Dialog");
        SetResourceReference(BackgroundProperty, "Surface");
        DialogLayout.Track(this);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Width = 510;
        Height = kind == ServiceKind.RemoteTranslation ? 470 : 420;
        if (!slot.IsDefault) Height += 70;
        MinWidth = 340;
        MinHeight = 260;

        var layout = new DockPanel { Margin = new Thickness(18) };
        Content = layout;
        var commands = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        DockPanel.SetDock(commands, Dock.Bottom);
        layout.Children.Add(commands);
        if (initial != null)
        {
            DeleteProfile.Content = Ui.Chinese ? "删除配置…" : "Delete profile…";
            DeleteProfile.SetResourceReference(ForegroundProperty, "Warning");
            DeleteProfile.Click += (_, _) => Delete();
            commands.Children.Add(DeleteProfile);
        }
        commands.Children.Add(new Button { Content = Ui.Close, IsCancel = true, MinWidth = 72 });
        ApplyDraft.Content = Ui.Chinese ? "应用到草稿" : "Apply to draft";
        ApplyDraft.SetResourceReference(StyleProperty, "Primary");
        ApplyDraft.Click += (_, _) => Apply();
        commands.Children.Add(ApplyDraft);

        AutomationProperties.SetLiveSetting(Status, AutomationLiveSetting.Polite);
        Status.SetResourceReference(TextBlock.ForegroundProperty, "Warning");
        DockPanel.SetDock(Status, Dock.Bottom);
        layout.Children.Add(Status);

        var panel = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        layout.Children.Add(new ScrollViewer
        {
            Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false
        });
        string scope = kind switch
        {
            ServiceKind.RemoteOcr => Ui.Chinese
                ? "确认后发送当前整张图片。选中文字框不会缩小发送范围。"
                : "After confirmation the entire image is sent, even if you select only some words.",
            ServiceKind.RemoteTranslation => Ui.Chinese
                ? "确认后仅发送输入框中的全部文字和翻译指令，不发送图片。"
                : "After confirmation only the full input text and translation instructions are sent. No image is sent.",
            _ => Ui.ReviewTheEntireImageBeforeSharing
        };
        panel.Children.Add(new TextBlock { Text = scope, TextWrapping = TextWrapping.Wrap });
        if (!slot.IsDefault)
            ProfileName = AddField(panel, Ui.Chinese ? "配置名称（1–32 个字符）" : "Profile name (1–32 characters)",
                entry?.Name, "ProfileName");
        int fillPosition = panel.Children.Count;
        Address = AddField(panel, Ui.HTTPSBaseURL, initial?.Address, "ProfileAddress");
        bool upload = kind == ServiceKind.MicroBin;
        string modelLabel = kind == ServiceKind.RemoteOcr
            ? (Ui.Chinese ? "视觉模型" : "Vision model") : (Ui.Chinese ? "文本模型" : "Text model");
        ModelOrUser = AddField(panel, upload ? Ui.AdminUsernameOptional : modelLabel,
            upload ? initial?.User : initial?.Model, upload ? "ProfileUser" : "ProfileModel");
        if (kind == ServiceKind.RemoteTranslation)
        {
            Target.ItemsSource = ModelClient.Targets.Select(Ui.Choice).ToArray();
            Target.SelectedIndex = initial?.Target ?? 0;
            AddControl(panel, Target, Ui.Chinese ? "目标语言" : "Target language", "ProfileTarget");
        }
        if (upload)
        {
            AutoCopy.Margin = new Thickness(0, 12, 0, 0);
            AutoCopy.IsChecked = initial?.AutoCopy ?? false;
            panel.Children.Add(AutoCopy);
        }
        if (Choices().Count > 0)
        {
            FillProfile.Content = Ui.Chinese ? "从已有配置填入…" : "Fill from another profile…";
            FillProfile.HorizontalAlignment = HorizontalAlignment.Left;
            FillProfile.Margin = new Thickness(0, 10, 0, 0);
            AutomationProperties.SetAutomationId(FillProfile, "FillFromProfile");
            string helpText = Ui.Chinese ? "只填空白字段。同一用途和地址才会填入模型，不读取密钥。"
                : "Fills empty fields only. Models must match the service and address. No keys are read.";
            FillProfile.ToolTip = helpText;
            ToolTipService.SetShowOnDisabled(FillProfile, true);
            AutomationProperties.SetHelpText(FillProfile, helpText);
            panel.Children.Insert(fillPosition, FillProfile);
            FillProfile.Click += (_, _) => ShowChoices();
            Address.TextChanged += (_, _) => FillProfile.IsEnabled = Choices().Count > 0;
            ModelOrUser.TextChanged += (_, _) => FillProfile.IsEnabled = Choices().Count > 0;
            Closed += (_, _) => FillMenu.IsOpen = false;
        }
        var help = new TextBlock
        {
            Text = Ui.Chinese
                ? "返回设置并保存后生效。更换地址或账户会保留原凭据。如需删除，请在对应窗口使用原地址和账户选择“忘记”。"
                : "Save in Settings to apply. Changing the address or account keeps the old credentials. To remove them, choose Forget in the service window with the original address and account.",
            Margin = new Thickness(0, 14, 0, 0), TextWrapping = TextWrapping.Wrap
        };
        help.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        panel.Children.Add(help);
        Loaded += (_, _) => (ProfileName ?? Address).Focus();
    }

    private IReadOnlyList<ProfileFill> Choices() => ProfileFill.Choices(settings, slot, Address.Text, ModelOrUser.Text);

    private void ShowChoices()
    {
        FillMenu.Items.Clear();
        foreach (var choice in Choices())
        {
            string service = choice.Source.Kind == ServiceKind.RemoteOcr ? Ui.RemoteOCR : Ui.RemoteTranslation;
            string fields = choice.Model == null ? (Ui.Chinese ? "地址" : "Address")
                : choice.Address == null ? (Ui.Chinese ? "模型" : "Model")
                : (Ui.Chinese ? "地址和模型" : "Address and model");
            string label = $"{service} · {ProfileLabels.Title(choice.Source, choice.Name)}\n{fields}" +
                (choice.Model == null ? "" : $" · {choice.Model}");
            var item = new MenuItem
            {
                Header = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, MaxWidth = 260 }
            };
            AutomationProperties.SetName(item, label);
            item.Click += (_, _) =>
            {
                if (!IsVisible || !Choices().Contains(choice)) return;
                if (choice.Address != null) Address.Text = choice.Address;
                if (choice.Model != null) ModelOrUser.Text = choice.Model;
            };
            FillMenu.Items.Add(item);
        }
        FillMenu.PlacementTarget = FillProfile;
        FillMenu.IsOpen = FillMenu.HasItems;
    }

    private void Apply()
    {
        string name = ProfileName?.Text.Trim() ?? "";
        if (ProfileName != null)
        {
            if (!ProfileSlot.ValidName(name))
            {
                Invalid(ProfileName, Ui.Chinese ? "名称须为 1–32 个可见字符，不能使用“默认”、“默认配置”或 Default。"
                    : "Use 1–32 visible characters. Default, 默认 and 默认配置 are reserved.");
                return;
            }
            switch (settings.CheckName(slot, name))
            {
                case ProfileNameConflict.Duplicate:
                    Invalid(ProfileName, Ui.Chinese ? "此服务已有同名配置。" : "This service already has a profile with that name.");
                    return;
                case ProfileNameConflict.Unreadable:
                    Invalid(ProfileName, Ui.Chinese ? "无法核对其他配置名称。请检查 Windows 凭据管理器后重新打开设置。"
                        : "Cannot check the other profile names. Check Windows Credential Manager and reopen Settings.");
                    return;
            }
        }
        var profile = kind == ServiceKind.MicroBin
            ? new ServiceProfile(kind, Address.Text.Trim(), User: ModelOrUser.Text, AutoCopy: AutoCopy.IsChecked == true)
            : new ServiceProfile(kind, Address.Text.Trim(), ModelOrUser.Text.Trim(),
                Target: kind == ServiceKind.RemoteTranslation ? Target.SelectedIndex : 0);
        try
        {
            profile.Validate(kind);
        }
        catch (ArgumentException)
        {
            try { _ = new RemoteEndpoint(profile.Address); }
            catch (ArgumentException)
            {
                Invalid(Address, Ui.Chinese ? "请填写 HTTPS 基础地址，不含凭据、查询参数或 /chat/completions。"
                    : "Enter an HTTPS base URL without credentials, a query or /chat/completions.");
                return;
            }
            Invalid(ModelOrUser, kind == ServiceKind.MicroBin
                ? (Ui.Chinese ? "用户名不能含冒号或控制字符，最多 256 字节。" : "Use up to 256 bytes without colons or control characters.")
                : (Ui.Chinese ? "请输入模型名称，最多 192 字节，不能含控制字符。" : "Enter a model name of up to 192 bytes without control characters."));
            return;
        }
        var entry = new ProfileEntry(name, profile);
        try { slot.Encode(entry); }
        catch (ArgumentException)
        {
            Invalid(Address, Ui.Chinese ? "配置过长，请缩短地址或其他字段。" : "Profile too long. Shorten the address or other fields.");
            return;
        }
        Draft = entry;
        DialogResult = true;
    }

    private void Invalid(TextBox field, string message)
    {
        Status.Text = message;
        field.Focus();
        field.SelectAll();
        field.BringIntoView();
    }

    private void Delete()
    {
        string prompt = Ui.Chinese
            ? $"从草稿中删除“{Title}”配置？在设置中保存后生效。已存的密钥和密码会保留。"
            : $"Remove the {Title} profile from this draft? Save in Settings to apply. Stored keys and passwords will be kept.";
        bool confirmed = ConfirmDelete?.Invoke(prompt) ??
            MessageBox.Show(this, prompt, Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
        if (confirmed && IsVisible) DialogResult = true;
    }

    private static TextBox AddField(Panel panel, string caption, string? value, string id)
    {
        var field = new TextBox { Text = value ?? "", Padding = new Thickness(6) };
        AddControl(panel, field, caption, id);
        return field;
    }

    private static void AddControl(Panel panel, Control field, string caption, string id)
    {
        AutomationProperties.SetName(field, caption);
        AutomationProperties.SetAutomationId(field, id);
        panel.Children.Add(new Label { Content = caption, Target = field, Padding = new Thickness(0, 12, 0, 5) });
        panel.Children.Add(field);
    }
}
