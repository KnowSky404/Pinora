# Windows · 最大化贴图隐藏后的恢复 v1

以 main 453ea4b 为基线，C2 / R2，B08、B24。Preview 恢复测试发现 WPF 在 ShowActivated=false 时拒绝直接显示隐藏的最大化窗口。截图在交付选区之前还原贴图，此时异常会丢弃未交付的画面。只修复主线同样存在的窗口兼容性问题。

| 验收项 | 系统最大化 | 重新显示 | 焦点与顺序 |
| --- | --- | --- | --- |
| M1 截图后还原 | X | X | X |
| M2 托盘与分组找回 | X | X | 0 |
| M3 不抢输入焦点 | 0 | X | X |

- M1 只隐藏截图前可见的贴图。恢复时最大化贴图不抛异常，保留最大化、置顶、窗口边界和层叠顺序。不恢复已经关闭的贴图。原选区可继续交付。
- M2 托盘隐藏与全部显示、按编号找回和分组切换均可恢复。按编号主动找回仍可激活选中的贴图。普通、最小化与重新排列的规则不变。
- M3 截图还原和全部显示不能抢走其他窗口输入焦点，检查贴图和标注工具栏的激活事件、原窗口键盘焦点、最大化及还原边界。主动开始标注仍可激活工具栏。使用真实 WPF 窗口和合成像素，不操作用户按键或光标。Win+↑、跨屏和不同缩放由 Windows 11 设备验证。

High Priestess 对两线风险和 WPF 显示约束做只读复核。起点为 Preview 的隔离试验，Chariot 在 pinora-settings / task/maximized-pin-recovery 独占 PinLifecycleTests.cs 的 M1、M3 对照，基于 5200727 提交 4fedd21 后交接。Emperor 在 pinora-maximized-pins / fix/maximized-pins 将测试移至 RC9 基线，补 M2 系统入口，负责 PinWindows.cs、文档、版本和双线集成。Justice 独立验收最终差异。主线先验证，单独同步 Preview。
