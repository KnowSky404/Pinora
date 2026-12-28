using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using Windows.UI.ViewManagement;

namespace Pinora.App.Presentation;

internal sealed class Appearance : IDisposable
{
    private readonly Application app;
    private readonly Action<bool> updateTray;
    private readonly UISettings system = new();
    private string mode = "light";
    private bool disposed;

    internal Appearance(Application app, Action<bool> updateTray)
    {
        this.app = app;
        this.updateTray = updateTray;
        system.ColorValuesChanged += ColorsChanged;
        SystemParameters.StaticPropertyChanged += SystemChanged;
    }

    private void SystemChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.HighContrast)) Refresh(true);
    }

    private void ColorsChanged(UISettings sender, object args) => Refresh(false);

    private void Refresh(bool force) => app.Dispatcher.InvokeAsync(() =>
    {
        if (!disposed && (force || mode == "system" || SystemParameters.HighContrast)) Apply(mode);
    });

    internal static bool IsDark(string mode, byte background) =>
        mode == "dark" || mode == "system" && background < 128;

    internal static Dictionary<string, string> Palette(bool dark) => new()
    {
        ["ToolbarSurface"] = dark ? "#25272B" : "#FFFFFF",
        ["ToolbarInk"] = dark ? "#F2F4F6" : "#252A30",
        ["ToolbarRule"] = dark ? "#53565D" : "#D8DCE0",
        ["ToolbarHover"] = dark ? "#393D43" : "#EFF1F4",
        ["ToolbarSelected"] = dark ? "#164C3D" : "#DFF6EC",
        ["ToolbarEmphasis"] = dark ? "#7EF2BC" : "#006847",
        ["ToolbarActiveEdge"] = dark ? "#31715B" : "#B4E6D1",
        ["ToolbarAccent"] = dark ? "#007351" : "#007B55",
        ["Accent"] = "#286447",
        ["OnAccent"] = "#FFFFFF",
        ["Ink"] = dark ? "#E2F1E8" : "#20382F",
        ["Surface"] = dark ? "#24312C" : "#FCFDFC",
        ["EditorCanvas"] = dark ? "#111A16" : "#E1E9E4",
        ["EditorMat"] = dark ? "#59645F" : "#C8CBD0",
        ["CanvasBrush"] = dark ? "#17211D" : "#F5F7F5",
        ["Outline"] = dark ? "#4A6156" : "#CBD8CF",
        ["Sidebar"] = dark ? "#1C2923" : "#EDF2EF",
        ["Hover"] = dark ? "#32483D" : "#EDF3EE",
        ["Selected"] = dark ? "#375745" : "#D4E7DA",
        ["Muted"] = dark ? "#B6CCBF" : "#50685A",
        ["Emphasis"] = dark ? "#99E9BB" : "#205138",
        ["Warning"] = dark ? "#FFC292" : "#874B14"
    };

    internal static Brush ContrastBrush(string key) => key switch
    {
        "Accent" or "ToolbarAccent" => SystemColors.HighlightBrush,
        "OnAccent" => SystemColors.HighlightTextBrush,
        "ToolbarSurface" or "ToolbarHover" or "ToolbarSelected" => SystemColors.WindowBrush,
        "EditorCanvas" or "EditorMat" or "Surface" or "Sidebar" or "CanvasBrush" or "Hover" or "Selected" => SystemColors.WindowBrush,
        _ => SystemColors.WindowTextBrush
    };

    internal void Apply(string theme)
    {
        mode = theme;
        bool dark = IsDark(mode, mode == "system" ? system.GetColorValue(UIColorType.Background).R : (byte)255);
#pragma warning disable WPF0001
        app.ThemeMode = mode switch
        {
            "system" => ThemeMode.System,
            "dark" => ThemeMode.Dark,
            _ => ThemeMode.Light
        };
#pragma warning restore WPF0001
        foreach (var (key, value) in Palette(dark))
        {
            if (SystemParameters.HighContrast)
            {
                app.Resources[key] = ContrastBrush(key);
                continue;
            }
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
            brush.Freeze();
            app.Resources[key] = brush;
        }
        updateTray(dark);
    }

    public void Dispose()
    {
        disposed = true;
        SystemParameters.StaticPropertyChanged -= SystemChanged;
        system.ColorValuesChanged -= ColorsChanged;
    }
}
