# Windows Preview · 限制贴图变换的临时像素内存 v1

基线 36e9fa8，C2 / R2，B20。当前从原图分段读取到约 1 MiB 的源缓冲，再为目标整图申请托管字节数组并复制到 WPF。4K 额外分配 33,177,600 字节。目标是在不扩大复杂度的前提下移除这一份中间图。保留实际显示位图和原图，不引入共享像素池、额外线程或非安全代码。

| 验收项 | 块坐标 | 像素变换 | WPF 写入 |
| --- | --- | --- | --- |
| T1 旋转与镜像定位 | X | X | 0 |
| T2 四通道和尺寸 | X | X | X |
| T3 内存与取消 | 0 | X | X |

- T1 先水平镜像再旋转。Core 的 PinAppearance.TransformBounds(PixelRect region, int width, int height) 返回块在输出图上的半开矩形，验证原图和区域，覆盖四种方向、镜像、边角、整图和裁切后的末块。局部变换复用 TransformRows。
- T2 旧整图结果为对照。奇数宽高与非方形、横竖末块、透明与不透明、灰度与反色组合逐字节相同。仍是冻结的 96 DPI Bgra32，输入不变，后台构建的结果可由另一线程读回。缩略、贴图内容、原图复制和历史规则不变。
- T3 上限不变。使用当前操作独占的源、目标两个像素缓冲，每个至多 1 MiB，按块复用。不同尺寸与方向遇到取消不得展示部分结果。用预热后交替顺序的 4K 合成图比对当前线程托管分配、读回、耗时和 p95，区分 WPF 原生内存与进程峰值。

Magician 在 pinora-transport 的 task/transform-bounds 只写 Core 的 PinAppearance.cs 和 PinAppearanceTests.cs，负责 T1。Chariot 在 pinora-settings 的 task/transform-tiles-tests 只新增 PinTransformTileTests.cs，使用不变的 PinWindow.Transform 签名和原始 Core 对照验证 T2、取消。Emperor 在 pinora-transform 的 perf/pin-transform-tiles 负责 WPF 读写、4K 计量、文档和集成。以本地提交交接，受阻时由 Emperor 顺序接续。Justice 独立复核本地与 GitHub 实际差异。
