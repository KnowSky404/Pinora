# Windows · 历史图片回放按键 v1

维护基线 main `bacf23c`，C2 / R2。Page Up 从最近图片回放，默认使用整张历史图片。0.9.0 和 RC.3 中，带 Ctrl 或 Shift 的其他组合也可能触发快存、复制和贴图。只允许这里明确支持的动作。

| 验收项 | 按键与修饰键 | 按钮焦点与长按 | 原图和裁剪 | 选区会话 |
| --- | --- | --- | --- | --- |
| H1 非约定组合不得快存、复制、贴图、另存或接受旧图 | X | X | 0 | 0 |
| H2 允许单键操作和 Ctrl+C、Ctrl+S、Ctrl+Shift+S、Ctrl+T，保持当前图和裁剪范围 | X | 0 | X | 0 |
| H3 Enter 和空格尊重按钮焦点，组合和重复不激活，保留 Tab 与反向导航 | X | X | 0 | 0 |
| H4 拖选中禁止输出，切图才重置裁剪，Ctrl+A 恢复整图，Esc 返回原选区 | X | 0 | X | X |

先处理默认键、焦点和重复，再按回放自身的键位触发动作。在未聚焦按钮时，Enter 仍复制当前范围。逗号与句号翻页，E 编辑，O 本地识别，B 扫码。普通截图的 Enter 偏好、滚动截图和 F7 快照与这里的回放各自独立。保持历史、文件、剪贴板、安装与系统热键路径不变。

High Priestess 只读核对现有路径。Magician 在 pinora-replay-keys 的 task/replay-output-keys 独占 HistoryReplay 和 HistoryReplayShortcutTests。先提交旧版对照测试，再交接最小修复。Emperor 在 pinora-main 负责版本、文档、集成和验证，合入后向 develop 单独同步。Justice 独立只读核对本地及远端最终 HEAD。测试只用合成图片和测试线程的修饰键状态，检查窗口动作及裁剪。实际文件、剪贴板、键盘和设备另验。
