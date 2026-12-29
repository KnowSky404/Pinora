# Windows Preview · WebP 分段导出 v1

基线 3f3475f，C2 / R2。原先在编码前完整复制 BGRA。单张 3840 × 2160 的托管中间图占 33,177,600 字节。只改变读取与编码，不新增文件格式、选项、依赖或共享像素池。保留 PNG、JPEG、导出样式、路径与原子发布。

| 验收项 | 分段读取 | 编码器 | 文件提交 |
| --- | --- | --- | --- |
| W1 输出字节一致 | X | X | 0 |
| W2 限制中间像素 | X | X | 0 |
| W3 取消和失败 | X | X | X |

- W1 保留 WebpLossless.Write(Stream, int width, int height, ReadOnlySpan<byte> bgra, CancellationToken token)。新增 WebpLossless.WriteRows(Stream target, int width, int height, CancellationToken token, Action<int, int, byte[]> readRows)。参数依次为首行、行数和缓冲。回调每次从缓冲起点提供连续 BGRA，允许重读同一冻结源。旧格式、字节、常量通道判定、透明度、最大边长与总像素上限保持一致。
- W2 复用一个不超过 1 MiB 的缓冲，无整图 BGRA 中转，最多两遍读取。用 4K 合成画面对照时延和当前线程托管分配，包含实际 WPF 读取。独立核对 libwebp 解码和旧实现输出。计时只按需启用。
- W3 检查参数、尺寸、既有的可定位目标约束与取消，非法输入不取像素。读前后与编码期间响应取消，不再取下一段。错误和取消沿用原临时文件清理与同名文件保护。无路径或像素日志。

Magician 在 pinora-transport 的 task/webp-rows 负责 Core 的 WebpLossless.cs 和基础单测。Chariot 在 pinora-settings 的 task/webp-coverage 负责独立新测试 WebpStripTests.cs。Emperor 在 pinora-webp 的 feature/webp-strips 独占 CaptureOutput、Windows 测试、独立外部解码、性能对照与文档集成。各自按本地提交交接，受阻时由 Emperor 串行处理。Justice 只读复核本地与 GitHub。
