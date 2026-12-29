using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Pinora.App.Presentation;

public partial class PreferencesWindow
{
    private object?[]? initialDraft;

    // Only values committed by Save. Exclude navigation, preview controls
    // and the independent login-startup operation, including its async status refresh.
    private object?[] DraftValues() =>
    [
        Shortcut.SelectedItem, PinKey.SelectedItem,
        Delay.Text, AlignmentChoice.SelectedIndex, Smart.IsChecked, DoubleCopy.IsChecked, EditDone.IsChecked,
        SelectionColorBox.Text, SelectionWidthBox.Text, LoupeMode.SelectedIndex, ReadLoupe(), toolbarLayout,
        Format.SelectedIndex, Quality.Text, NamePattern.Text, DirectoryField.Text,
        PathAsText.IsChecked, Above.IsChecked, Edges.IsChecked, FreezePin.IsChecked, Actual.IsChecked,
        Alpha.Value, FrameWidthBox.Text, DashFrame.IsChecked, FrameColor.Text, ThumbSize.Text, HistoryCount.Text,
        new string(palette), DefaultColor.SelectedIndex, DefaultWidth.Value, DefaultPattern.SelectedIndex,
        StartTool.SelectedIndex, ShowOptions.IsChecked, KeepStyles.IsChecked, clearStyles && current.ToolStyles?.Count > 0,
        ThemeChoice.SelectedIndex, ChannelChoice.SelectedIndex
    ];

    private void WatchDraft()
    {
        Unsaved.Text = Ui.Chinese ? "有未保存的更改" : "Unsaved changes";
        initialDraft = DraftValues();
        AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => UpdateDraft()), true);
        AddHandler(Selector.SelectionChangedEvent, new SelectionChangedEventHandler((_, e) =>
        {
            if (e.OriginalSource is ComboBox) UpdateDraft();
        }), true);
        AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler((_, _) => UpdateDraft()), true);
        AddHandler(ToggleButton.UncheckedEvent, new RoutedEventHandler((_, _) => UpdateDraft()), true);
        foreach (var slider in new[] { LoupeScale, Alpha, DefaultWidth })
            slider.ValueChanged += (_, _) => UpdateDraft();
    }

    private void UpdateDraft()
    {
        if (initialDraft == null) return;
        Unsaved.Visibility = !RemoteChanged && initialDraft.SequenceEqual(DraftValues()) ? Visibility.Collapsed : Visibility.Visible;
    }
}
