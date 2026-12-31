# Windows · 先松修饰键时的输出和删除 v1

维护基线 main `c9c8c334`，C2 / R3。普通框选、标注画布、桌面贴图和最近图片可能响应意外的快存、复制、贴图或删除。问题发生在动作键仍被按住、先释放修饰键或中途更换组合时。

| 验收项 | 窗口内按键状态 | 遮罩共享状态 | 编辑与贴图 | 列表命令 |
| --- | --- | --- | --- | --- |
| O1 框选时 Ctrl+Q、Ctrl+P、Shift+C 先松修饰键，不快存、贴图或复制 | X | X | 0 | 0 |
| O2 窗口和弹出菜单的 Enter、空格不误触按钮。按住 S 改变组合只执行一次，禁用期间已松开时可直接重试 | X | X | X | 0 |
| O3 换选区、切屏、退出精调、进入或退出历史图片回放时，仍按着的 Q 不会快存。抬起后新按生效 | X | X | 0 | 0 |
| O4 标注中先松 Shift 不复制、贴图或删除选中的遮盖，重试须先松开动作键 | X | X | X | 0 |
| O5 贴图与工具栏间移动焦点不重复复制。右键菜单不误快存或复制被遮盖的原文。保留文字和方向键连发 | X | 0 | X | 0 |
| O6 图库中先松 Shift 不删除。聚焦移除按钮时组合键和连发不激活，完全松开后新按生效 | X | 0 | 0 | X |

[WPF 的 KeyboardDevice](https://github.com/dotnet/wpf/blob/v10.0.16/src/Microsoft.DotNet.Wpf/src/PresentationCore/System/Windows/Input/KeyboardDevice.cs#L752-L785) 在任一键抬起后清除重复判断。仅检查 IsRepeat 会把后续自动重复当作全新命令。只为相关窗口跟踪实际按下的动作键，动作键自身抬起才解除。窗口重新激活或启用时，清除已松开的键。截图遮罩、回放、原位编辑器以及各自的弹出菜单共用本次会话的状态。只在现有命令处使用此判断，保留文本输入、方向键、系统路由、画布工具和历史文件。无全局键盘钩子，不保存按键内容。

High Priestess 只读定位影响面。Magician 在 pinora-overlay-keys 的 task/overlay-modifier-release 负责 OverlayWindow、SelectionSession、CommandKeyInput、OverlayCommandReleaseTests 及 PinMenuCommandTests。Emperor 在 pinora-key-lifetime 的 task/safe-command-release 提供 CommandKeyState，负责标注、贴图、图库、回放与 CommandReleaseTests，收到窗口代码后接通原位标注并修复复核发现的跨回放、精调、菜单和取消重试问题，在 pinora-main 集成、验证与交付。Justice 独立只读核对本地与远端最终 HEAD。主线先行，另开 PR 回移至 develop。

[旧版动作对照](https://github.com/KnowSky404/Pinora/actions/runs/52962774541) 只在 RC.4 加入测试。使用合成帧、临时的线程按键状态与内存回调。核对 WPF 事件顺序、一次动作、遮盖像素对象和会话记录。未调用系统级按键发送，未写入真实文件或剪贴板。实机验收另测不同键盘布局、长按、跨屏切换与辅助功能。

Justice 从会话边界独立推演长按风险。[跨回放对照](https://github.com/KnowSky404/Pinora/actions/runs/52964189812) 在仅修正单窗口的版本上保留 489 项通过，新增两个方向均出现意外快存请求。补测在精调框按 Ctrl+Q 后先松 Ctrl，按住 Q 用 Esc 收起精调。在截图和编辑菜单中先松 Ctrl，继续按住 Enter。另测异步输出时完全松开 Ctrl+S，取消后第一次按下直接重试。见[精调、菜单与重试对照](https://github.com/KnowSky404/Pinora/actions/runs/52964564050)。

[贴图菜单与图库按钮对照](https://github.com/KnowSky404/Pinora/actions/runs/52965084792) 使用已压平为全黑像素的合成文字贴图和模拟回调。确认有意复制原文仍提供原始文字。未更改手动复制原文的内容、警示或数据格式。

## Preview 回移

develop 集成主线 [#341](https://github.com/KnowSky404/Pinora/pull/341) 的维护修复，保持 Preview 独立的绘图焦点、菜单快捷键、图库识别和另存重试路径。O3 在 Preview 增加可编辑的预设名称框。在输入框按下的动作键即使先收起精调也必须等到抬起后才可输出。另验 O4 的空格放置，先松 Shift 不应在画布中央启动文字输入，完全松开后可再次按空格放置。只记录按键状态，文本、输入法和下拉列表继续交给预设控件处理。见[预设输入对照](https://github.com/KnowSky404/Pinora/actions/runs/52966665375)。Emperor 回移与补充验证，Justice 独立审查。
