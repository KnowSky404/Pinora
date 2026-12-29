# Windows Preview · 保留 MicroBin 回执和复查选择 v1

基线 eb844f4，B17，C2 / R3。取自待集成的共享配置与附件起点校验。复查只操作当前窗口已取得的回执。服务端是否已经保存图片由实际传输阶段决定。

| 验收项 | 请求状态 | 回执与界面 | 剪贴板 |
| --- | --- | --- | --- |
| Q1 确认前不发送 | X | X | 0 |
| Q2 取消后保留复查机会 | X | X | 0 |
| Q3 复查前可撤销自动复制 | 0 | X | X |
| Q4 关闭后忽略迟到结果 | X | X | X |

- Q1 每次发送或复查均先核对地址、身份、当前网络策略与复制意愿。拒绝时零传输，复查确认不展示私人链接。确认后重新核对路由，发生变化立即停止。禁用重复操作。
- Q2 正在准备、上传或复查时，Esc 取消本次传输并保留窗口。长按产生的重复键不关闭窗口。等待提交状态稳定再启用有效操作。尚未提交可以重试，结果未知禁止重传。取得回执只能复查。空闲时 Esc 和显式关闭仍退出。保留密码管理流程及确认框默认拒绝。
- Q3 首次开始和复查前可调整成功后复制开关。请求期间、提交结果未知或已成功时禁用。已有回执时地址、账户、凭据和配置继续锁定。失败后取消勾选，成功复查只可手动复制 URL 或 Markdown。保留勾选时仅在明确确认并核对文件头后复制一次。不保存本次修改。
- Q4 关闭清除窗口回执、密码、已验证链接并取消请求，忽略迟到的结果，系统剪贴板原内容不受影响。模拟传输只使用合成输入、内存路由、模拟 HTTP 与剪贴板。不得使用真实凭据。

High Priestess 只读核对原始流程。Emperor 在 pinora-receipt 的 fix/upload-receipt-controls 先对齐模拟入口，再补 Q1、Q4、集成和文档。入口为 UploadWindow.SimulateSend(HttpMessageHandler transport, Func<RemoteProxy> readProxy, Func<string, bool> confirm)，返回 Task。写剪贴板使用可注入 Action<string> WriteClipboard。模拟不允许读取已保存凭据。

Magician 在 pinora-transport 的 task/receipt-controls 独占 UploadWindow.xaml 和 UploadWindow.xaml.cs 的控件、取消和复查状态。Chariot 在 pinora-settings 的 task/receipt-controls-tests 独占新增 UploadReceiptTests.cs，覆盖 Q2–Q3 的 Escape、复查与复制。各自本地提交，依赖欠缺时由 Emperor 继续。Justice 独立只读审查最终本地及 GitHub 改动。
