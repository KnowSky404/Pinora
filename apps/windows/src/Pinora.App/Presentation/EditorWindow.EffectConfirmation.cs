using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Pinora.App.Presentation;

public partial class EditorWindow
{
    private bool ConfirmEffectChanges()
    {
        // The toolbar may be reparented to an overlay while this editor has no HWND.
        var dialog = new EffectConfirmation { Owner = Window.GetWindow(Workspace) };
        void Dismiss(object? sender, EventArgs args)
        {
            if (dialog.IsVisible) dialog.Close();
        }
        Closed += Dismiss;
        try { return dialog.ShowDialog() == true; }
        finally { Closed -= Dismiss; }
    }

    internal sealed class EffectConfirmation : Window
    {
        internal readonly Button Apply = new() { Content = Ui.Chinese ? "应用并继续" : "Apply and continue" };
        internal readonly Button Back = new() { Content = Ui.Chinese ? "返回编辑" : "Return to editing", IsCancel = true };

        internal EffectConfirmation()
        {
            Title = Ui.Chinese ? "效果修改尚未应用" : "Unapplied effect changes";
            SetResourceReference(StyleProperty, "Dialog");
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            SizeToContent = SizeToContent.Height;
            Width = 400;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            AutomationProperties.SetAutomationId(Apply, "ApplyEffectAndContinue");
            AutomationProperties.SetAutomationId(Back, "ReturnToEffectEditing");
            Apply.Click += (_, _) => DialogResult = true;
            Back.Click += (_, _) => DialogResult = false;
            Loaded += (_, _) => Back.Focus();
            Content = new StackPanel
            {
                Margin = new Thickness(18),
                Children =
                {
                    new TextBlock
                    {
                        Text = Ui.Chinese ? "应用当前效果的修改后继续？敏感信息请使用纯色遮盖。" :
                            "Apply the current effect changes before continuing? Use solid redaction for sensitive information.",
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(3, 0, 3, 16)
                    },
                    new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Children = { Back, Apply } }
                }
            };
            DialogLayout.Track(this);
        }
    }
}
