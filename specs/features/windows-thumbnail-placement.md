# Windows Preview · 恢复完整贴图 v3

基线 3f3475f，C2 / R2。当前区域缩略保留窗口左上角。拖到另一屏后恢复会跳回旧 DIP 坐标，原屏拔下时还要通过托盘找回。改为使用当前物理左上角，不更改原图、输出范围、托盘重排或系统显示布局。

| 验收项 | 原窗口状态 | 当前屏工作区 | 显示与输出 |
| --- | --- | --- | --- |
| P1 恢复尺寸与倍率 | X | 0 | X |
| P2 当前位置可达 | X | X | 0 |
| P3 锁定与最大化 | X | X | 0 |
| P4 输出范围 | 0 | 0 | X |

- P1 只在第一次切为缩略图时保存完整显示内容、普通窗口物理尺寸、倍率和最大化状态。连续缩略不覆盖原值。恢复时保留缩略图当前左上角和原倍率。
- P2 保留可操作的物理位置。顶部不可达时复用托盘取回规则，适配与缩略图相交最多的屏幕工作区。屏幕枚举或定位失败仍恢复完整内容。不得移动其他贴图或抢焦点。
- P3 位置锁定时只切换内容和倍率，不移动或缩放窗口。未锁定时从最大化进入普通缩略。缩略前或恢复时已最大化，前台贴图恢复普通尺寸后重新最大化，后台贴图保持普通窗口。第一次缩略时从 RestoreBounds 取普通窗口尺寸，按当时的缩放换算物理像素。退出贴图后不另排队移动窗口。
- P4 缩略时默认复制、保存、识别和扫码只处理当前裁剪区。完整另存使用第一次缩略前的显示图。显式恢复、变换和编辑通过同一入口恢复完整图。取消标注不改变原图。

Magician 在 pinora-transport 的 task/thumbnail-bounds 独占 PinWindows.cs 和 PinLifecycleTests.cs，提供 FullPinBounds(thumbnail, original, monitors)。Chariot 在 pinora-settings 的 task/thumbnail-anchoring 独占 PinThumbnailPlacementTests.cs，按既有菜单验证移动和锁定。Emperor 在 pinora-position 的 feature/thumbnail-position 负责 PinWindow.Controls、PinEditing、编辑恢复测试、文档与集成。各自按本地提交交接，失败时由 Emperor 依次接续。Justice 只读审查本地与 GitHub 实际提交。
