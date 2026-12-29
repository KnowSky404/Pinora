using System.Windows.Controls;

namespace Pinora.App.Presentation;

internal static class TextCopy
{
    internal static string Value(TextBox box) => box.SelectionLength > 0 ? box.SelectedText : box.Text;
}
