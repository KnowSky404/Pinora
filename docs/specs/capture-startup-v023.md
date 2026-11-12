# Windows 截图共同路径优化与入口复测（v0.2.3）

## 问题、证据与假设

基线 origin/main 为 c64b1bfcf1c66b4e0e53b3798dc2ecc52916b7ca，PR #8 已合并，最新性能预发布 v0.2.2。原始 Windows 日志 https://example.invalid/raw/bqpg7a 已保存并独立复算；按进程、版本、capture_id 分组并单独排除首次冷态。独立复核确认：v0.2.1 暖态七次 request→shown 平均约 322 ms（来源未知）；v0.2.2 暖态快捷键两次 309 ms，按钮三次 341/365/357 ms。preflight 约 8–10 ms；D3D 缓存已生效。v0.2.2 改善忙碌反馈，尚无显著提速证据。

共同瓶颈候选是双屏 snapshot、捕获项准备和 overlay 显示/边界/聚焦。item.ready 前包含显示器查找、factory、CreateForMonitor、Size，现有日志不能归因单一 API。focus.requested→bounds.confirmed 包含查询与可能的重试，不能全算固定 sleep。主窗口前台状态、按钮 React 更新和线程调度仅为待验证假设。

## 范围与排除

优先实施代码或日志支持的最小共同路径优化，并细分高成本调用。保留原像素和无损 PNG、混合 DPI/负坐标/多屏、布局/session token/内存预算、revision 和旧图完整性授权、取消/超时/设备丢失恢复、边界与焦点安全检查。没有证据时只补测量。

不引入常驻录屏、缓存帧、并行双屏、unsafe Send/Sync、新依赖、固定延时或无关重构；不运行 GitHub CI，不修改远端保护/机器人设置。非 Windows 行为保持兼容。

## 调用链与并行边界

按钮 App.requestCapture→preview_requires_confirmation→capture_region；快捷键 lifecycle.request_capture→原生旧图检查→事件→App.requestCapture→capture_region。共有 capture_region 获取 gate、授权、等待旧 overlay 清理→capture_snapshots_checked→NativeCapture.capture_display→WGC→selection.prepare→choose→SelectionWindow 解码→selection_ready 边界/显示/焦点→broker.ready。shown 后用户框选不属于启动延迟。

先建立本 SPEC 再并行实现，子任务共享同一独立 worktree，不自行提交或推送：

1. Windows 捕获 agent 独占 src-tauri/src/platform/windows_capture.rs、device_cache.rs；先核实 API/线程/资源模型，补 item 准备成本，只有足够证据才缓存资源。其他文件先向主 agent 提议。
2. 选区 agent 独占 src-tauri/src/selection.rs，以及必要的独立几何辅助模块（先协调）；调查重复主线程往返，保留显示前后边界与最终焦点检查，补定点测试和重试计时。
3. 入口与证据 agent 独占 src/App.tsx、src/App.test.tsx、src/contracts.ts，以及新的日志分析脚本/测试（先协调）；独立复算原日志，核对来源与计时边界，调查入口差异。先报告有依据的方案再修改入口行为。
4. 主 agent 负责 SPEC/开发指南/验证记录、版本、共享诊断、lib.rs/lifecycle.rs 集成、审查和交付。跨边界修改先协调；不为并行扩大范围。

## 线程、生命周期、失效与恢复

捕获在 blocking worker 上，gate 串行整个流程。ID3D11Device 以 mutex 保护 immediate context；设备失效或捕获失败清缓存，下次重建。IDirect3DDevice WinRT 包装仅在当前采集线程创建，禁止绕过线程约束。默认保持每轮每屏新建 item/pool/session，Close/RAII 与三秒首帧超时不变。

资源复用必须先证明线程安全与有界生命周期；任何 item 复用需说明显示器身份、热插拔、布局/session 变化和 Closed 处理，否则本轮不实施。选区保留 broker session、窗口 instance、DOM 清理 token 和超时销毁。查询批处理必须在原生主线程完成，禁止在主线程等待自己或持有阻塞该线程的锁；失败向 broker 传播并关闭选区，下一请求可重试。macOS 分支保持原检查策略，平台差异明确记录。

## 日志与统计口径

保留所有既有关键阶段和 capture_id，增加准备阶段子区段（monitor/factory/CreateForMonitor/Size）及带 display_id 的范围标记；记录局部耗时，不用日志 step_ms 推断未显式圈定的 API。overlay 查询记录轮次/实际等待与局部耗时，区分查询成本、主线程往返、bounds 重试和焦点重试。来源保持受限 button/external/unknown，避免记录图像、用户路径和任意输入。

request→shown 是后端启动到窗口/焦点就绪，不是 compositor 呈现时间。入口可测值为 preflight 加 request→shown（外部更早链路另列），不含确认等待，不声称完整点击延迟。snapshot、逐屏 item 准备累计、background.end→shown 和 focus.requested→bounds.confirmed 分别统计；首轮、恢复轮次与常规暖态分开，v0.2.1 不按缺少 external 标记推断按钮。

## 最小验证、真机验收与回滚

按最终 diff 执行相关 Bun/Vitest、TypeScript/lint/格式/构建；公共纯 Rust helper 用小单测或 assert 自检，Windows target clippy 负责平台代码编译。只选受影响测试，不扩成全仓回归。Linux 交叉构建与模拟 IPC 不代表 Windows 原生运行或性能验收。

从最终合并源码构建 Windows x64 NSIS，验证 archive、AMD64/GUI、提取 exe 与新构建 exe 字节一致；MicroBin 管理员上传并验证下载 SHA256。预发布 0.2.3，发布前再次确认 workflows 仅 workflow_dispatch。

Windows：完全退出旧进程并安装；确认 build.version=0.2.3；首轮单独记录，预热后按钮/快捷键交替至少五组，固定窗口位置、双屏布局、DPI与桌面内容。记录 preflight、request→shown、snapshot、逐屏准备及 overlay 子段；确认框等待与用户框选排除。另测跨屏/负坐标/混合 DPI、取消再截图、锁屏恢复、热插拔/缩放变化、旧图确认取消与失败重试。回传 startup.log 和 startup.previous.log。

代码回滚使用针对本 PR 的 revert PR，遵守同样 review/merge 流程；设备回退安装已发布 v0.2.2，不删除 settings、近期图片或用户数据。性能无明显改善或恢复行为回归时优先回退本轮资源/窗口优化，保留诊断定位。

## 实施结果与证据边界

实际实现只合并 Windows 每轮位置/尺寸查询到一次主线程回调（两轮检查共少两次往返），保留原 client geometry 语义、两秒期限、原有重试间隔、显示前后检查、焦点与错误恢复。固定依赖 tauri-runtime-wry 2.12.3 的 window_getter 分别发送主线程消息，而 Context.send_user_message 在同主线程直接执行；回调内继续使用 Tauri getter，无新增 Win32 unsafe。回调通道两秒超时，晚回调只读几何，不改变窗口或 broker。

新增纯 std selection_poll helper，测试直接编译原文件执行，覆盖首次匹配、重试、查询错误和超时；无新依赖。WGC 加四个精确调用计时和每屏 ID，不缓存 item/factory。windows 0.62.2 的 GraphicsCaptureItem 有 Send/Sync 且微软标记 Agile/Both，但安全缓存仍需 Closed、显示器身份、session/layout 失效与有界持有；现有证据不足以证明收益。IDirect3DDevice 继续留在当前捕获线程。

独立统计（同轮 elapsed_ms 差，单位 ms）：

| 暖态来源        | 次数 | request→shown | snapshot | item 准备累计 | background.end→shown | focus.requested→bounds.confirmed |
| --------------- | ---: | ------------: | -------: | ------------: | -------------------: | -------------------------------: |
| v0.2.1 unknown  |    7 |       322.286 |  217.143 |       129.571 |               84.714 |                           28.429 |
| v0.2.2 button   |    3 |       354.333 |  233.667 |       139.000 |               97.667 |                           34.667 |
| v0.2.2 external |    2 |       309.000 |  202.500 |       119.000 |               85.500 |                           18.000 |

按钮 preflight 为 9/10/8 ms，原生检查为 4/6/3 ms，gate 无可见等待；D3D 创建 1 次、复用 11 次，无失败。按钮目前可测入口平均 363.333 ms，external 原生请求→shown 为 316.5 ms（本组无明显确认等待）；这两种有限口径差约 47 ms，不能称为精确点击呈现差。v0.2.1 来源保持 unknown；本组 external 来自用户快捷键实验，通用代码还包含托盘来源。主窗口前台/React 更新是否导致差异仍未证实，入口行为不改，也不新增昂贵状态查询。

统计脚本和最小自检纳入仓库，日志与 JSON 复算保留在任务证据目录。交付将以最终 HEAD 的实际本地 review、自动审查、合并记录及安装包 SHA256 绑定，真机性能留待上述交替实验。

参考：[Tauri runtime 源码](https://github.com/tauri-apps/tauri/blob/tauri-runtime-wry-v2.12.3/crates/tauri-runtime-wry/src/lib.rs)、[GraphicsCaptureItem 线程元数据](https://learn.microsoft.com/en-us/uwp/api/windows.graphics.capture.graphicscaptureitem)、[Closed 生命周期](https://learn.microsoft.com/en-us/uwp/api/windows.graphics.capture.graphicscaptureitem.closed)。
