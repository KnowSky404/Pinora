# Windows · 先松修饰键时的输出和删除 v1

维护基线 main `c9c8c334`，C2 / R3。普通框选、标注画布、桌面贴图和最近图片可能响应意外的快存、复制、贴图或删除。问题发生在动作键仍被按住、先释放修饰键或中途更换组合时。

| 验收项 | 窗口内按键状态 | 遮罩共享状态 | 编辑与贴图 | 列表命令 |
| --- | --- | --- | --- | --- |
| O1 框选时 Ctrl+Q、Ctrl+P、Shift+C 先松修饰键，不快存、贴图或复制 | X | X | 0 | 0 |
| O2 Enter、空格不误触按钮。按住 S 切换 Ctrl+S 和 Ctrl+Shift+S，只接受首次动作 | X | X | 0 | 0 |
| O3 换选区和切屏时保留仍按着的动作键，重新激活后已松开的键可用 | X | X | 0 | 0 |
| O4 标注中先松 Shift 不复制、贴图或删除选中的遮盖，重试须先松开动作键 | X | X | X | 0 |
| O5 桌面贴图及其独立工具栏切换焦点，不重复复制。文本框和方向键仍可连续输入 | X | 0 | X | 0 |
| O6 最近图片中先松 Shift 不移除当前项。松开 Delete 后重新按下仍可正常移除 | X | 0 | 0 | X |

[WPF 的 KeyboardDevice](https://github.com/dotnet/wpf/blob/v10.0.16/src/Microsoft.DotNet.Wpf/src/PresentationCore/System/Windows/Input/KeyboardDevice.cs#L752-L785) 在任一键抬起后清除重复判断。仅检查 IsRepeat 会把后续自动重复当作全新命令。只为相关窗口跟踪实际按下的动作键，动作键自身抬起才解除。窗口重新激活时，清除在其他窗口松开的键。只在现有命令处使用此判断，保留文本输入、方向键、系统路由、画布工具和历史文件。无全局键盘钩子，不保存按键内容。

High Priestess 只读定位影响面。Magician 在 pinora-overlay-keys 的 task/overlay-modifier-release 负责 OverlayWindow、SelectionSession、CommandKeyInput、OverlayCommandReleaseTests。Emperor 在 pinora-key-lifetime 的 task/safe-command-release 提供 CommandKeyState，负责标注、贴图、图库、回放与 CommandReleaseTests，收到窗口代码后接通原位标注，在 pinora-main 集成、验证与交付。Justice 独立只读核对本地与远端最终 HEAD。主线先行，另开 PR 回移至 develop。

[旧版动作对照](https://github.com/KnowSky404/Pinora/actions/runs/52962774541) 只在 RC.4 加入测试。使用合成帧、临时的线程按键状态与内存回调。核对 WPF 事件顺序、一次动作、遮盖像素对象和会话记录。未调用系统级按键发送，未写入真实文件或剪贴板。实机验收另测不同键盘布局、长按、跨屏切换与辅助功能。
