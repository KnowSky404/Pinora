using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Pinora.App.Workflows;

namespace Pinora.App.Presentation;

internal sealed class ProfilePicker : Window
{
    internal ProfileChoice? Selected { get; private set; }

    private static string LabelFor(ProfileSlot slot, string? name) =>
        slot.IsDefault ? (Ui.Chinese ? "默认" : "Default") : $"{slot.Number} · {name}";

    internal ProfilePicker(Window owner, IReadOnlyList<ProfileChoice> choices)
    {
        Owner = owner;
        Title = Ui.Chinese ? "载入配置" : "Load profile";
        AutomationProperties.SetAutomationId(this, "ProfilePicker");
        SetResourceReference(StyleProperty, "Dialog");
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SizeToContent = SizeToContent.Height;
        Width = 390;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        DialogLayout.Track(this);

        var panel = new StackPanel { Margin = new Thickness(16) };
        Content = panel;
        panel.Children.Add(new TextBlock
        {
            Text = Ui.Chinese ? "选择要载入的配置。不会读取密钥或发送内容。"
                : "Choose a profile. No key will be read and nothing will be sent.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(3, 0, 3, 8)
        });
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool needsReview = false;
        Button? first = null;
        foreach (var choice in choices)
        {
            string unavailable = Ui.Chinese ? "无法读取" : "Unavailable";
            string name = LabelFor(choice.Slot, choice.Name ?? unavailable);
            if (!choice.Available && choice.Slot.IsDefault) name += " · " + unavailable;
            if (choice.Name == null || !names.Add(choice.Name)) needsReview = true;
            var button = new Button
            {
                Content = new TextBlock { Text = name, TextWrapping = TextWrapping.Wrap },
                HorizontalContentAlignment = HorizontalAlignment.Left, IsEnabled = choice.Available
            };
            AutomationProperties.SetAutomationId(button, "LoadProfile" + choice.Slot.Number);
            AutomationProperties.SetName(button, name);
            button.Click += (_, _) => { Selected = choice; DialogResult = true; };
            panel.Children.Add(button);
            if (choice.Available) first ??= button;
        }
        if (needsReview)
            panel.Children.Add(new TextBlock
            {
                Text = Ui.Chinese ? "请在「设置 → 远程服务」中检查无法读取或重名的配置。"
                    : "Review unavailable or duplicate profiles in Settings → Remote services.",
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(3, 8, 3, 0)
            });
        var cancel = new Button { IsCancel = true, Content = Ui.Cancel, HorizontalAlignment = HorizontalAlignment.Right };
        panel.Children.Add(cancel);
        Loaded += (_, _) => (first ?? cancel).Focus();
    }
}
