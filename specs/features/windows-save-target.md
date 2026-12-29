# Windows · 另存与导出时保护后到的同名文件 v1

基线 89f2578，C2 / R3，B06、B08、B22。另存和日志导出写入同目录临时文件后均无条件替换。用户选取新文件后，编码期间其他进程创建的同名文件可能被静默覆盖。快存已有独立的自动编号和禁止覆盖规则，保持不变。

| 验收项 | 选址 | 覆盖确认 | 文件提交 |
| --- | --- | --- | --- |
| S1 新文件冲突保留对方内容 | X | 0 | X |
| S2 已有文件明确确认后替换 | X | X | X |
| S3 取消或出错不记成功 | X | X | X |

- S1 仅在用户已同意替换所选路径时允许覆盖。后台检查时目标尚不存在或不可确认存在，最终移动必须禁止替换。在确定为新文件后写入哨兵，再真实编码 PNG、JPEG、WebP 或导出诊断文本。失败保留哨兵，清理本次临时文件，其他条目不变。
- S2 保留原生文件选择，在交还路径后后台查存在性。只对已存在的文件单独询问一次，默认否，拒绝可重新选址。取消不继续。授权只针对本次选定的路径，不保证同一路径在确认后仍为同一文件对象。不保存或记录路径。
- S3 保留直接另存失败时可重试的原图、编辑器失败时当前内容及快存自动避让。取消、关窗和写入失败不产生另存成功历史。诊断导出失败不清空记录。沿用已有临时文件清理，无法控制其他进程对外部文件和父目录的并发操作。

在 Pinora.App 使用 internal sealed record SaveTarget(string FileName, bool Overwrite = false)，由 SaveTarget.Choose(Func<string?> pick, Func<string, bool> confirm, CancellationToken token) 异步返回 Task<SaveTarget?>。文件提交调用目标的 Commit(string temporary)。CaptureOutput.Save 和 CaptureDiagnostics.Export 把路径形参替换为 SaveTarget，其他参数保持原顺序。默认不覆盖，只有明确替换的用例标明 Overwrite: true。

High Priestess 只读排查与设计复核。Magician 在 pinora-transport 的 task/save-target 独占 SaveTarget.cs、CaptureOutput.cs 与 CaptureDiagnostics.cs。Chariot 在 pinora-settings 的 task/save-target-tests 仅新增 SaveTargetTests.cs，使用临时目录和合成输入验证 S1–S3，不接触实际用户文件、对话框或剪贴板。Emperor 在 pinora-save-target 的 fix/protect-new-save-targets 负责两处对话框、关闭和取消、已有测试适配、对照、历史与失败恢复、文档。各自提交交接，受阻后依次接续。Justice 独立复核本地与 GitHub 实际差异。
