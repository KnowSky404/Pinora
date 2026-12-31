# Windows · 主按钮的键盘焦点 v1

集成基线 develop `2958b3b02aa671773da2dbc715f91321c1a3ed79`，C2 / R1。接续[首次截图](windows-first-capture.md)。浅色主题的主按钮底色为 #286447，原焦点描边 #205138，按相对亮度计算的对比度为 1.31∶1。在指针移开时用空格按住，按下状态的底色会变浅，白色文字随之难以辨认。

| 验收项 | 主题画刷 | 按下状态 | 焦点边框 | 控件与布局 |
| --- | --- | --- | --- | --- |
| F1 浅色和深色主按钮上，焦点描边与按钮底色至少 3∶1，文字至少 4.5∶1 | X | 0 | X | 0 |
| F2 悬停与键盘按下都能读出标签和焦点，靠近滚动边缘时内圈完整 | X | X | X | 0 |
| F3 焦点随键盘移动，只有当前按钮突出。普通按钮、警告按钮、命令、默认操作和布局不变 | 0 | 0 | X | X |
| F4 切换高对比度资源后，主按钮、按下状态和普通按钮跟随系统颜色 | X | X | X | X |

共享按钮模板保留焦点框。主按钮用局部样式把宽度为 2 DIP 的边框内缩 2 DIP，在按钮底色上绘制。主按钮焦点颜色跟随前景色，键盘按下与悬停使用同样的强调色。普通按钮沿用原来的边框和颜色，截图工具栏保留独立样式。键盘焦点和默认按钮是不同状态，保存仍是默认命令。

用 WPF 实际画刷的线性 RGB 核对相对亮度，用设置与图库控件检查显示范围。合成按钮切换按下状态，不发送系统输入。配置草稿在内存中，不连接服务。测试期间排除真实指针悬停。实际鼠标、键盘、滚动裁边、混合缩放与高对比度方案仍待[设备验收](../../docs/verification.md)。

工作起点为 [#352](https://github.com/KnowSky404/Pinora/pull/352) 同树提交 `fa7fb6dc`。High Priestess 独立只读核对颜色和按下状态。Emperor 在 pinora-focus-style 的 task/preview-focus-style 负责应用样式、共享夹具和 ToolbarVisualTests，覆盖 F1、F2。Magician 基于夹具 `9b9e58d` 在 pinora-focus-cases 的 task/preview-focus-cases 只写 PrimaryFocusTests，负责 F3、F4。Emperor 在 pinora-preview 的 fix/preview-primary-focus 复现、整合并同步文档。Justice 独立复核本地和远端 HEAD。
