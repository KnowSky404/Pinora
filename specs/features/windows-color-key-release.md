# Windows · 按住 F2 时的取色与重试 v1

集成基线 develop `d4dafbdf`，C2 / R2。补齐 Preview [忙状态 B4](windows-pin-busy-title.md)和[当前像素 C1–C3](windows-current-pin-color.md)的重试行为。按下再松开 Ctrl 会使 WPF 忘记动作键仍在连发。用户只按了一次 F2，贴图不应在任务完成后再写入颜色。

| 验收项 | 按键与焦点 | 贴图操作与忙状态 | 选区取色与工具 | 图库 |
| --- | --- | --- | --- | --- |
| FC1 贴图正常取色后按住 F2 并切换 Ctrl，一次只写入一个色值 | X | X | 0 | 0 |
| FC2 贴图忙时按住 F2，结束后不补写。松开重按可写一次 | X | X | 0 | 0 |
| FC3 贴图 Ctrl+F2 先松 Ctrl 不复制，松开后单按 F2 可用 | X | X | 0 | 0 |
| FC4 选区正常取色、剪贴板不可用、带 Ctrl 三种情况下，持续按住 F2 不重试 | X | 0 | X | 0 |
| FC5 Ctrl+M 先松 Ctrl 不切换选区、菜单和贴图的放大镜，Ctrl+退格不误清选区。松开后新按可用 | X | X | X | 0 |
| FC6 图库 Shift+F2 先松 Shift 不改名，重新按 F2 可聚焦名称且不改动记录 | X | 0 | 0 | X |

复用[窗口与菜单的动作键记录](windows-command-key-release.md)。记录仅在当前交互中生效。窗口重新激活时检查已放开的键。保留指针命中、格式、图像处理、连续方向键和重试提示。不增加钩子、定时器或剪贴板读取。测试以合成色块、STA 线程的临时按键状态、内存写入回调和可控等待任务为准。

本批是 Preview 取色体验的日常优化。主线的贴图取色未引入 Preview 的 B4 忙状态约定。此处不调整 0.9.1 维护候选。旧版取色请轻按 F2 并立即松开，不要长按切换修饰键。此次验证与 [#325](https://github.com/KnowSky404/Pinora/pull/325) 曾经出现的静止指针反色少一次写入分开记录，原用例保留。

测试和实现从 develop `7059ed3c` 开始，合入 [#349](https://github.com/KnowSky404/Pinora/pull/349) 后复核 Esc 防护。Magician 在 pinora-pin-f2 的 task/preview-pin-color-press 只写 PinFrameColorTests，负责 FC1–FC3。Emperor 在 pinora-picker-press 的 task/preview-color-copy 负责 FC4–FC6、四个生产文件及两条补充的菜单和贴图 M 键测试，在 pinora-preview 的 fix/preview-color-press 跑对照并整合。Justice 独立只读核对本地和远端最终 HEAD。
