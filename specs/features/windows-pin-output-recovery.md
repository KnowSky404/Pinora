# Windows Preview · 贴图失败后保留刚截取的画面 v1

分工基线 81fb4f6，B08、B24，C2 / R2。直接贴图与复制、快存、另存一样可能在选区关闭后失败。现有恢复编辑器可让用户选择下一步。维持 12 个窗口、贴图总像素以及现有文件与历史限制。

| 验收项 | 输出失败 | 恢复编辑器 | 样式与历史 |
| --- | --- | --- | --- |
| F1 满额保留原图 | X | X | 0 |
| F2 改用另存 | 0 | X | X |
| F3 关闭和取消 | X | X | X |
| F4 记忆开关 | 0 | X | X |

- F1 直接贴图在选区结束后失败时进入同一个恢复编辑器。保留源像素、已有窗口和历史。提示贴图失败，可检查数量和图像大小、改用复制或保存。中英文均不暴露原始异常。不自动关闭旧贴图。恢复期间原可见贴图不能挡住编辑器或保存对话框，退出恢复窗口后还原原先可见的贴图和顺序。停止应用时不再显示。最大化贴图在截图和托盘隐藏后都能恢复，保留窗口状态、边界、顺序及其他窗口的键盘焦点。
- F2 确认另存一次，文件、尺寸与颜色正确，仅成功的输出记入已启用的近期列表。正常贴图仍按原位置规则完成。贴图编辑复制不进入此路径。
- F3 关闭恢复窗口或取消尚未输出的任务不自动复制、另存或记录。进入编辑器后失败留在当前窗口，不嵌套恢复窗口。直接另存取消沿用原编辑入口。停止应用不再打开新窗口。
- F4 恢复和普通独立编辑器在同一处完成样式回写。按开关决定是否调用 StylesChanged，取消编辑也遵守，最多一次，停止后不回写。直接输出后的样式保存失败不应再次输出图像。没有设置格式变更。

High Priestess 只读核对容量和样式路径。Magician 在 pinora-transport / task/pin-output-recovery 独占 Workflows/CaptureController.cs，保留既有 Deliver、ShowSaveDialog、StylesChanged、RecoveryEditor 入口。Chariot 在 pinora-settings / task/pin-recovery-styles 只新增 PinRecoveryStyleTests.cs 验证 F4 与取消。Emperor 在 pinora-capacity / fix/pin-capacity-recovery 覆盖 12 窗、另存、关闭、原图回归、文档和集成。各自提交，无法并行由 Emperor 接续。Justice 独立只读审核最终本地和远端补丁。

F1 恢复补充以 5200727 为对照。Chariot 在 pinora-settings / task/maximized-pin-recovery 仅补充 PinLifecycleTests.cs 的最大化与焦点回归。Emperor 负责 PinWindows.cs 和恢复场景集成。
