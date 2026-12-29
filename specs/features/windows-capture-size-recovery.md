# Windows Preview · 输出尺寸不适用时留在选区 v1

分工基线 5631073，C2 / R2，关联 B19 与 B21。当前滚动尺寸检查晚于选区关闭。两屏实际像素合计可在上限内，但跨越屏幕空隙的框选矩形可能大于 4800 万像素。保留同一次冻结画面供改选。不得放宽下游裁剪、图像上限、滚动窗口归属或回放限制。

| 验收项 | 提交前检查 | 选区会话 | 临时提示 |
| --- | --- | --- | --- |
| Z1 滚动尺寸不适用 | X | X | X |
| Z2 跨屏矩形超限 | X | X | X |
| Z3 修正后继续 | 0 | X | X |
| Z4 回放与下游检查不变 | X | 0 | 0 |

- Z1 未满 32 行或无追加空间时，按 L 或选滚动截图均沿用 ScrollStitcher.CanStart 和 Ui.ScrollSelectionSize。停留在原选区，可改大小后重试，仍可改用普通截图。有效滚动入口保留。
- Z2 跨屏拖选总面积超过 CapturedFrame.MaxPixels 时，普通完成、复制、贴图、标注和其他输出不关闭会话。提示缩小选区。不能开始裁剪、编辑、外发或提交到控制器。有效范围含等于上限的矩形。
- Z3 不扩大或截断选区，不移动焦点。改变选区、重新选择或清空时移除过期的尺寸提示。保留既有回放提醒或新通知。保持普通输入框、Ctrl 微调、Esc、刷新等语义。提示中英文可见，小窗口可换行。
- Z4 回放禁止滚动优先于尺寸提示。原有控制器、裁剪和滚动阶段的限制仍保留。尺寸符合不代表窗口归属有效。不更改图像、设置或持久化。

Magician 在 pinora-transport 的 task/selection-size-guard 负责 SelectionSession.cs 的 Confirm 路由和 Ui.cs 中英文提示，调用 OverlayWindow.WarnSelection(string text)。Chariot 在 pinora-settings 的 task/selection-size-tests 负责 CaptureToolbarTests.cs 的 Z1、Z3 常规滚动按键和改选回归。Emperor 在 pinora-selection-limits 的 fix/preserve-invalid-capture 负责 OverlayWindow.cs 里的临时提示、Z2 跨屏大矩形和 Z4 回放回归、文档和集成。各方分别本地提交，依赖缺失时由 Emperor 顺序接续，Justice 只读独立复核最终远端和本地补丁。
