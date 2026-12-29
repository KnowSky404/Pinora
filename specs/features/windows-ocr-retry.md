# Windows Preview · 重试本机识别与扫码 v1

基线 f9bb8d3，沿用 TextCopy.Value。B16，C2 / R2。窗口始终对应同一张本机图像。重试过程中原结果只读，重试失败不破坏已有工作。成功返回的空结果仍为有效替换。

| 验收项 | 请求状态 | 选段与词框 | 输出按钮 |
| --- | --- | --- | --- |
| O1 重试期间 | X | 0 | X |
| O2 取消或失败 | X | X | X |
| O3 成功替换 | X | X | X |
| O4 迟到响应 | X | 0 | 0 |

- O1 只有一个本机请求可用。重试期间不清空文字、词框和布局。暂停操作旧结果，包括按钮、快捷键、文本框、译文入口、恢复全文和布局切换。保留取消入口，Esc 不可误清选区。明确正在识别。
- O2 已完成过识别时，取消、超时、缺少语言包或识别异常后保留原有选段、词框选择和布局。提示仍显示上次结果，先前识别的语言若已知则显示。保留无结果首轮提示和语言设置入口。空选不得扩大范围。
- O3 成功替换时清除旧选择和失效操作。空结果替换旧内容并禁用复制、翻译，正常返回恢复按钮。同样适用于离线扫码。
- O4 保留 15 秒超时、关闭取消、迟到结果隔离和同步扫码并发限制。只用可控的合成识别回调做时序测试，不接触剪贴板或真实服务。

High Priestess 只读识别问题。Magician 在 pinora-transport / task/ocr-retry-window 独占 OcrWindow.cs。Chariot 在 pinora-settings / task/ocr-retry-tests 只新增 OcrRetryTests.cs。测试入口为 internal Task Recognize(Func<CancellationToken, Task<Recognition>>? read = null)，空值沿用现有解码。常规用例在 STA 调度器上运行，不显示窗口。扫码 Esc 回归在模拟请求挂起时显示窗口，等待 Loaded 后在 WPF 输入队列内连续按下两次，核对第二次为自动重复，不发送系统按键。Emperor 在 pinora-retry / feature/ocr-retry-selection 负责迟到回调、集成、文档与验收。各自提交，无法并行时由 Emperor 依序处理。Justice 只读复核最终本地与远端差异。
