# Windows · 远程 OCR 测试与已有结果 v1

基线 main ad1d882，C2 / R3。已付费取得的识别结果在确认测试随机样图后被清空。即使测试失败，取回旧结果也可能需要再次上传和付费。按已有的测试与识别范围复现。保留当前凭据管理和提交前确认，不新增识别方式、网络端点或持久化。

| 验收项 | 随机样图 | 本次操作 | 失效检查 |
| --- | --- | --- | --- |
| S1 测试只提交样图且须确认 | X | X | 0 |
| S2 拒绝、取消、离线和结果匹配与否均保留原结果 | 0 | X | X |
| S3 配置变更使已有结果失效，保留真实发送语义 | 0 | 0 | X |

- S1 在合成输入下使用内存传输，逐字节核对实际 PNG 与预览的随机样图。拒绝时零请求，不允许测试入口访问已存密钥或提交用户原图。
- S2 测试前后核对已有文字、原选择和复制按钮。测试结束恢复图片和范围说明，取消后不得迟到写入。拒绝、匹配、不匹配、连接失败和取消均不改变已有识别结果。
- S3 切换模型、地址或密钥照常清除旧结果。实际发送、凭据保存与移除仍使用原规则。关闭窗口后不再提交新请求。仅模拟数据，禁止外发。

High Priestess 只读核对双线契约。Chariot 在 pinora-settings 的 task/rc-sample-tests 只改 OcrSampleTests.cs。Magician 在 pinora-transport 的 task/rc-sample-path 只改 RemoteWindow.xaml.cs，分开提交测试接缝与结果保护。Emperor 在 pinora-rc-sample 的 fix/retain-ocr-result 集成、检查对照、文档和版本，Justice 复核完整本地与远端实际差异。测试接口为 SimulateTest(HttpMessageHandler transport, Func<string, bool> confirm)，仅可执行样图测试。先落实用于对照的主线测试等待方法 StaThread.Until，再接入两项改动。
