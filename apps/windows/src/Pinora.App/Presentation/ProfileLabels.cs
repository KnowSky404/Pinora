using Pinora.App.Workflows;

namespace Pinora.App.Presentation;

internal static class ProfileLabels
{
    internal static string Title(ProfileSlot slot, string? name) => slot.IsDefault
        ? Ui.Chinese ? "默认" : "Default"
        : $"{slot.Number} · {name ?? (Ui.Chinese ? "空" : "Empty")}";

    internal static string Unavailable(ProfileSlot slot, bool damaged = false)
    {
        string number = slot.IsDefault ? Title(slot, null) : slot.Number.ToString();
        string state = damaged ? (Ui.Chinese ? "已损坏" : "Damaged") : (Ui.Chinese ? "读取失败" : "Unreadable");
        return $"{number} · {state}";
    }
}
