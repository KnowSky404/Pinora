# Windows · 核实 MicroBin 回执对应的文件开头 v1

基线 main a0510f7，B17，C2 / R3。现有附件复查承诺只读文件开头 8 字节。当分段响应明确描述其他位置时，即使正文恰好以 PNG 标识开头，也不能将私人链接标为已验证并交给复制流程。先复现实例，再决定候选修复。仅使用合成响应，不联系外部图床。

| 验收项 | 响应范围 | PNG 文件头 | 回执状态 |
| --- | --- | --- | --- |
| M1 读到真实开头 | X | X | 0 |
| M2 拒绝错误分段 | X | 0 | X |
| M3 只复查不重传 | 0 | X | X |
| M4 保留授权边界 | 0 | 0 | X |

- M1 仍请求前 8 字节。支持忽略 Range 的普通 HTTP 200 和返回有效单段的 206。后者必须有且仅有一个有效 Content-Range，单位为 bytes，起点 0，覆盖完整的 8 字节。允许未知总长。读取仍只取 8 字节。
- M2 拒绝 206 的空缺、重复、语法错误、单位不符、起点不符、范围过短以及 200 上自相矛盾的范围。失败不暴露附件地址，不标记为已验证。无范围的 206 不满足 HTTP 分段响应要求，旧模拟服务需补上规范报头，仍支持整份 200。签名只说明文件头相符。
- M3 有回执时继续保留它。用正确的 200 或 206 复查可恢复；累计只提交一张图片。复查仍需确认，不因修复增加请求、重定向或读取整个附件。
- M4 不改变目标限制、登录、超时、取消、凭据、自动复制默认值或日志。关闭即清除窗口中的回执。真实服务与 Windows 11 验收另记。

High Priestess 核对原始行为与风险。Chariot 在 pinora-settings 的 task/microbin-prefix-tests 独占 MicroBinTests.cs，交付合成响应与计数回归。Magician 在 pinora-transport 的 task/microbin-prefix 独占 MicroBin.cs，保留 Send 和现有状态接口。Emperor 在 pinora-response-range 的 fix/microbin-response-range 负责基线对照、版本、文档与集成，若并行受限则顺序执行。Justice 只读复核本地、GitHub 补丁与合并预览。若证实违反维护候选的文件头保证，先修复 main，再单独同步 Preview。
