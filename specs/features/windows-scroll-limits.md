# Windows Preview · 滚动方向与容量 v1

设计基线 32f1535，集成基线 2d7f33d，C2 / R2。自动向下时遇到向上的页面移动，原先会在检查方向前接收第一段反向像素。首帧刚好占满上限或最后一次拼接填满容量时，自动模式还可能多滚一次。

| 验收项 | 方向约束 | 行和帧容量 | 采样与预览 |
| --- | --- | --- | --- |
| R1 拒绝反向首移 | X | 0 | X |
| R2 首帧留有空间 | 0 | X | X |
| R3 达到上限及时停止 | 0 | X | X |
| R4 撤销和继续 | X | X | X |

- R1 手动首次移动可向上或向下。自动选定方向后，严格匹配和小幅变化匹配都必须先核对方向。反向返回 Unmatched，图像、高度、方向、帧数、撤销与接缝不变。已有方向始终生效。
- R2 维持单边 16384、总计 1600 万像素、至少 32 行的几何上限。开始滚动时需另有至少一行余量。无法扩展时提示缩小选区，禁止进入采样或发送滚轮。普通截图不受影响。
- R3 计入固定栏。达到 128 帧、最大高度或不够一整行时终止当前段，不再发滚轮。允许查看和裁剪已接受的长图。单次移动过大、仍有容量时可减小步幅重试。
- R4 保留 15 段、每段 8 秒的上限。在仍有段数时，撤销可恢复容量，再次开始时重检方向。无剩余段数时至少保留两帧供导出。沿用原有目标验证与取消。

Magician 在 pinora-transport 的 task/scroll-budget 负责 ScrollStitcher.cs。新增静态 CanStart(PixelRect)、实例属性 CanAppend 与 Append 的可选参数 int expectedDirection = 0，保持 Fits 与默认调用方式。Chariot 在 pinora-settings 的 task/scroll-limit-tests 负责 ScrollTests.cs 与 ScrollToleranceTests.cs。Emperor 在 pinora-scroll-limits 的 fix/scroll-direction-and-budget 负责采样、首段、预览测试、文案、验证和集成。按本地提交交接，失败由 Emperor 依次接续。Justice 独立只读复核。
