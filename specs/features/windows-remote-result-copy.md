# Windows Preview · 远程识别与翻译结果复制 v1

基线 81fb4f6，B16，C2 / R3。沿用本机翻译的选段优先规则。只调整已返回的文字在本机的复制行为。

| 验收项 | 文字取值 | 按钮与焦点 | 结果失效 |
| --- | --- | --- | --- |
| R1 仅复制结果选段 | X | 0 | 0 |
| R2 操作前可知范围 | X | X | 0 |
| R3 无效结果不可用 | 0 | X | X |
| R4 保持请求范围 | 0 | 0 | 0 |

- R1 远程 OCR 与翻译只取只读结果框。有选段时按原样复制，保留空格、换行和代理对。无选段时复制全部结果。原文框的选段不影响结果。不自动复制。本机翻译、OCR 和扫码保留各自的可用性判断与行为。
- R2 按钮文字按结果框的 SelectionChanged 切换为「复制选中内容」或「复制全部结果」，英文为 Copy selection 或 Copy all results。焦点从结果转到按钮仍可见选段。点击时读取当前范围。剪贴板失败只反馈不可用，不重试全文，不清选段。
- R3 无结果及更换模型、原文或地址后，清空旧结果、禁用按钮，已失效的点击也不写入剪贴板。
- R4 复制不触发请求，结果框选段不参与发送。仍按原逻辑确认并发送整图或输入框全部文字。只用合成图片、文字与内存中的复制回调，无实际服务或凭据。

Magician 在 pinora-transport / task/result-copy-value 负责将本机共用取值移到 Presentation/TextCopy.cs 的 TextCopy.Value(TextBox)，更新 TranslationWindow.xaml.cs、OcrWindow.cs、OcrSelectionTests.cs。Chariot 在 pinora-settings / task/result-copy-tests 仅新增 RemoteResultCopyTests.cs，依赖 RemoteWindow.CopyText 的 Action<string> init 属性。Emperor 在 pinora-result / feature/remote-result-copy 集成远程窗口、按钮文案、文档，先以回调替换 Clipboard.SetText 调用记录旧行为。各自本地提交，无法并行时由 Emperor 依序接续。Justice 只读复核最终差异。
