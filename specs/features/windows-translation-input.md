# Windows Preview · 远程翻译原文检查 v1

开发基线 `6802542`，在本机翻译重试之后集成。C2 / R3。原文不符合发送条件时在输入框旁提示，避免让用户为不能发送的内容确认外发、排查密钥或重新输入。

| 验收项 | 原文规则 | 窗口反馈 | 发送入口 | 操作结束恢复 |
| --- | --- | --- | --- | --- |
| I1 空白和超限在目的地解析、凭据读取与确认前拦截 | X | X | X | 0 |
| I2 保留原文，按完整 UTF-8 字节数判定，修正后可继续 | X | X | 0 | X |
| I3 固定样例、OCR、密钥管理保持独立 | 0 | 0 | X | X |
| I4 两种传输边界一致，取消与输入变化后按最新文本重算 | X | 0 | X | X |

- I1–I2 只拒绝空白或超过 32 KiB 的原文，不截断、不修剪。选择片段不会缩小传输范围。中英文提示说明缩短或分段，输入框的辅助说明可读取同一提示。
- I3–I4 本机与远程沿用一致的原文规则。保留逐次确认、目标与连接复核。传输层继续独立校验。仅用伪造的配置、受控传输和合成文字测试，不向外部服务提交原文。空白或超限时仍可单独确认测试固定样例。

Magician 在 pinora-input 的 task/translation-input 完成远程窗口、提示、ModelClient 与 RemoteTranslationInputTests。Emperor 在 pinora-preview 的 feature/preview-translation-input 接入本机窗口、集成与验证。共享接口为 ModelClient.ValidSource 和 TranslationByteLimit。Justice 只读复核本地与远端最终 HEAD，审查不可用时不合并。
