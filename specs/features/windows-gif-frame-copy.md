# Windows Preview · GIF 静态副本 v1

基于[体验候选 B25](../../docs/windows-beta.md)。分工树 b9791f1，develop 0.10.0-alpha.8。C2 涉及播放调度、菜单和贴图生命周期，R2 涉及不可逆的窗口转换和内存配额。已有保存当前帧、复制原 GIF 以及逐帧操作。用户打开菜单后，画面仍可能推进。原位标注只提示先固定当前帧，固定会丢失原窗口的动画。现有静态贴图与冻结帧可以直接复用，故纳入体验改进，不假设收到用户反馈。

| 验收项 | 播放调度 | 菜单与键盘 | 贴图管理 |
|---|---|---|---|
| G1 目标帧可确认且稳定 | X | X | 0 |
| G2 静态副本保留动画 | 0 | X | X |
| G3 转换需明确选择 | X | X | X |
| G4 限额和元数据隔离 | 0 | X | X |

- G1 右键菜单打开期间临时停表，显示从 1 开始的帧号和总数。关闭后保留原先的播放、暂停、结束、速率和可见状态。按 1/2 或菜单逐帧时暂停并显示帧号。空格仍可暂停、继续或重播。无需每帧重绘提示。
- G2 GIF 菜单首选「新建静态贴图」，用当前已合成的冻结位图创建普通贴图，保留 GIF 窗口、源文件和动画。新贴图可独立编辑。E 提示该入口。沿用当前分组、光标位置、资源配额和会话恢复规则。不访问剪贴板、文件系统或网络。
- G3 「将本窗口转为静态」需再选择明确标注无法恢复播放的命令，展开或取消不会改变贴图。确认后仅保留该帧，解除播放调度并移除 GIF 菜单，更新像素计费。原文件不变。
- G4 达到 12 窗或 2400 万源像素上限时拒绝新建并提示，不修改原窗口。忙碌、关闭或过期的命令不能转换。Ctrl+C 仍只复制显示像素，复制原 GIF 保留元数据提醒。首帧降级和无法导入的反馈沿用现有流程。

Magician 独占 pinora-transport 的 task/gif-menu-hold，改 PinPlayback.cs 及播放相关测试 PinLifecycleTests.cs，提供 Source（Animation）、Hold(bool) 和 Finished。Chariot 独占 pinora-settings 的 task/gif-frame-tests，改 PinWorkflowTests.cs 和新增 GifFrameTests.cs，按界面契约编写独立回归。Emperor 在 pinora-gif 的 feature/gif-frame-copy 负责其余文件、实现菜单和快捷键、集成与验证。Justice 独立只读核对本地与 GitHub。两位实现者仅本地提交，若受阻由 Emperor 串行接续。

界面契约为 ContextMenu 的 GIF 根项，Header 保持 GIF，InputGestureText 在打开时包含 n/m。首个子项自动化 ID 为 GifNewPin，另有 GifNext、GifPrevious、GifReplace、GifCopyOriginal，转换子菜单下是 GifConfirm。测试按稳定 ID 查找命令，原有测试从按序号查找切换到 ID。
