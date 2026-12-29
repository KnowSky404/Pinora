# Windows Preview · 跨屏裁剪的临时内存 v2

首轮分工基线 f63590e，第二轮 f297701，复杂度 C2，风险 R2。截图与原位标注的跨屏选区目前先合成完整 BGRX 数组，再创建 WPF 位图。7680 × 2160 的中间像素占 66,355,200 字节。优化只针对冻结后的选区裁剪，指标不代表系统采集、原生像素存储或用户操作的端到端耗时。滚动拼接继续持有独立帧。

| 验收项 | 核心裁剪 | WPF 写入 | 对照测试 |
|---|---|---|---|
| D1 选区像素一致 | X | X | X |
| D2 限制中间缓冲大小 | X | X | X |
| D3 空选区、超限与取消 | X | X | 0 |

- D1 物理坐标、Bgr32、96 DPI 和冻结语义保持一致。直接按可见范围从原始帧写入目标位图，对照 FrameCrop.Compose。负原点、空白区、纵横屏、重叠、不同步幅、末尾残块逐字节对照，重叠处后屏覆盖，空隙全零，不带入上一块像素。单屏直写与整屏复用保留。
- D2 单次写入至多 512 KiB 的跨屏像素，通常按完整行处理，单行过宽也分块。相邻双屏直接使用源数组。FrameCrop.PossibleGaps 只从四边裁去完全覆盖的条带，剩余矩形包含全部空洞。仅有可能存在空洞时，先用同一个至多 512 KiB 的零块清空该矩形。复杂布局允许多清零，不能漏清零。测试预填非零位图再验证。Windows 托管 x64 验证 7680 × 2160 的当前线程托管分配低于 1 MiB，基线为 Create(Compose(...))。用合成画面预热并测 40 次中位数、P95 和分配，记录时延，避免将一次 CI 时间当作性能保障。明显回退需复查。无 unsafe、自建池、长期像素缓存或新包。
- D3 无交集或超过 4800 万像素的整体选区在创建输出位图前拒绝，分块可全在空洞中。FrameBitmap.Crop(CapturedFrame[] frames, PixelRect area, CancellationToken token = default) 在写入前、块间及返回前检查取消。取消不交付部分图像。

Magician 在 pinora-transport 的 task/crop-tiles 和 task/crop-gaps 先后独占 Core 的 FrameCrop.cs、FrameCropTests.cs。v1 逐块合成需要中间复制，v2 只新增 public static PixelRect FrameCrop.PossibleGaps(IReadOnlyList<CapturedFrame> frames, PixelRect area) 供直接写入，保持 Compose 原行为。Chariot 在 pinora-settings 的 task/crop-windows-tests 独占新建 Windows 测试 DisplayCropTests.cs，验证 D1–D3。Emperor 在 pinora-crop 的 feature/bounded-display-crop 负责 WPF、调用方、基准、文档、集成及验收。各自仅本地交接，Justice 只读核对本地与 GitHub。分工失败由 Emperor 串行接续。
