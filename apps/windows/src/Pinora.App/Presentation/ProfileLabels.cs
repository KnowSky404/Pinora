using Pinora.App.Workflows;

namespace Pinora.App.Presentation;

internal static class ProfileLabels
{
    internal static string Title(ProfileSlot slot, string? name) => slot.IsDefault
        ? Ui.Chinese ? "默认" : "Default"
        : $"{slot.Number} · {name ?? (Ui.Chinese ? "空" : "Empty")}";
}
