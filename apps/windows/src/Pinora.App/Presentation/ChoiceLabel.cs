using System;
using System.Globalization;
using System.Windows.Data;

namespace Pinora.App.Presentation;

// Localize the display only. SelectedItem remains the original enum or model language.
public sealed class ChoiceLabel : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        Ui.Choice(value?.ToString() ?? "");

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
