# Windows · 首次截图与入镜范围 v1

集成基线 develop `fe4eb196ada9b018ad6f6746932b2c44a92246ee`，C2 / R1。接续[设置速查](windows-capture-guide.md)和[版本标识](windows-settings-edition.md)。在 540 × 360 的快捷键页，按钮排在两组配置之后。控件处于可见状态也可能只有一部分出现在滚动视口中。用户点「开始截图」之前应能判断设置窗口是否入镜。

| 验收项 | 应用样式 | 首屏排序与布局 | 生效偏好与说明 | 控件顺序 | 命令与草稿 |
| --- | --- | --- | --- | --- | --- |
| S2 设置和关于页样图使用应用定义的按钮与焦点模板。主按钮按主题显示，保留辅助名称 | X | 0 | 0 | 0 | 0 |
| S1 540 × 360 首次打开时，不滚动即可看全按钮与入镜、延时及取消说明。中英文，立即和 5 秒 | X | X | X | 0 | 0 |
| S3 首次不自动聚焦和截图。Tab 从按钮到截图组合，Shift+Tab 返回。点击一次，保留草稿，不保存 | 0 | X | 0 | X | X |
| S4 没有截图回调时隐藏按钮与范围说明，快捷键配置和键盘速查仍可用 | 0 | X | 0 | X | X |

按钮和入镜说明放在快捷键页开头，保留现有操作提示，分隔线下方再配置和互换快捷键。窄窗口查看下方配置可能需要滚动。标签和组合框的关联不变。两行组合均按先字段、后录制的顺序参与焦点移动。保存仍是默认按钮。沿用启动、安装、已保存延时、录制暂停和托盘隐藏设置的逻辑。

WPF 测试线程各自创建窗口。只从测试程序集内随构建嵌入的 App.xaml 读取样式，不启动全局 Application 或加载用户文件。用同一套颜色和按钮模板检查实际边界、焦点环和 UI Automation 帮助。测试为合成设置、内存凭据槽和可控回调。真实安装、读屏、系统高对比度及多屏缩放仍待[设备验收](../../docs/verification.md)。

基础实现从 [#350](https://github.com/KnowSky404/Pinora/pull/350) 同树提交 `a08e149e` 开始。High Priestess 独立只读核对四张图和控件树。Magician 在 pinora-entry-tests 的 task/preview-entry-tests 只写 CaptureGuideTests，负责 S3、S4。Emperor 在 pinora-entry 的 task/preview-first-capture 独占设置页、视觉测试与测试工程，负责 S1、S2，在 pinora-preview 的 fix/preview-capture-entry 做对照、补验辅助名称、整合文档和测试。Justice 独立复核本地与远端最终提交。
