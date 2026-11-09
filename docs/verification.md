# 验证记录

本文件记录执行证据，不能以工作流配置替代工作流运行或真实设备验收。

## Phase 1 实施记录（2026-11-09）

- [整桌面提交 `6c52f73` 的 CI 42601848878](https://github.com/KnowSky404/Pinora/actions/runs/42601848878) 和 [区域选择提交 `3e13aff` 的 CI 42605258349](https://github.com/KnowSky404/Pinora/actions/runs/42605258349) 均通过 Linux 公共检查、Windows x64 和 macOS ARM/Intel 构建；Windows runner 执行了主窗口启动检查。后续代码必须以其自身提交的 CI 为准。
- [托盘与退出提交 `d5c142a` 的 CI 42607593809](https://github.com/KnowSky404/Pinora/actions/runs/42607593809) 也通过同一组检查；这不证明真实托盘、截图或退出确认行为。
- 当前 Linux ARM64 VPS 上的公共 Rust 测试、格式与 clippy 以及前端类型、lint、构建和交互测试用于验证状态机、几何、设置和错误分支。Windows Tauri 接口另做过交叉类型检查；它不能代替 Windows 原生 CI。macOS 完整 Tauri 交叉检查缺少 Apple SDK，使用原生 CI 验证编译。
- Browser 插件不可用，使用 Playwright/Chromium 验证浏览器模式和 IPC 替身：覆盖未保存替换、取消、错误恢复、跨屏键盘选择、托盘事件及设置界面。截图位于远程私有证据目录 `/path/to/local-workspace`；替身不能证明原生截图、剪贴板、快捷键或托盘可用。
- Windows 会话状态查询和变化通知、选区失焦取消已接入，尚未在真实锁屏场景验证。macOS 失焦取消仅作部分缓解；[Apple DTS 的说明](https://developer.apple.com/forums/thread/850327)不提供可靠的公开通用锁屏查询，不能声称锁屏会话失效要求已完成。
- Windows/macOS 的真实截图、权限、混合缩放、Spaces、剪贴板、快捷键、托盘、退出确认及内存/耗时测量均**待设备验收**。最终提交与 CI 状态见 [私有 PR](https://github.com/KnowSky404/Pinora/pull/1)，设备结果按 [验收清单](risks-and-acceptance.md) 逐项记录。

## 初始化记录

- 仓库：`KnowSky404/Pinora`，初始化前为空；通过 GitHub 元数据确认 Private。
- 环境：Linux ARM64 无图形 VPS；没有 Windows SDK 或 Xcode。
- 2026-11-09 本地公共验证：`pnpm typecheck`、`pnpm lint`、`pnpm test`（1 个测试）、`pnpm build --outDir <远程任务目录>/dist`、`pnpm format:check` 通过。
- 远程独立安装目录执行 `pnpm install --frozen-lockfile --store-dir <远程缓存目录>` 成功，安装目录锁文件与仓库锁文件逐字节一致。`pnpm audit --prod --audit-level high` 未发现已知漏洞；这不是全量安全审计。
- 最终推送后 GitHub 报告两个中危依赖告警；完整 `pnpm audit --audit-level moderate --json` 同时确认一个 npm 开发依赖告警。已核实 minimatch 的开发依赖路径、glib 的 Linux GUI target 条件，以及三个原生 CI 均未编译 glib；详见 [已知依赖告警](risks-and-acceptance.md#已知依赖告警2026-11-09)。未擅自 dismiss 告警或强制跨主版本替换传递依赖。
- `cargo fmt --all -- --check`、`cargo clippy -p pinora-core --locked --all-targets -- -D warnings`、`cargo test -p pinora-core --locked` 通过，共 4 个单测，覆盖 OCR opt-in、尺寸限制、Retina/分数缩放和非法/溢出坐标。
- Browser plugin not available，因此使用现有 Playwright/Chromium。1280×960 与 390×844 下页面标题、非空内容、无框架错误覆盖层、无横向溢出、无页面/控制台错误均通过；截图保存在远程任务证据目录，未提交仓库。
- 浏览器模式的原生按钮禁用；模拟 IPC 验证显示器 ID 0、负原点元数据、权限错误、重试恢复、图片预览、置顶状态和清除预览。模拟结果 **不证明原生截图有效**。
- Vite 1420 端口实际监听 `*`，IPv4 与 IPv6 回环请求均返回 HTTP 200；VPS 域名 Host 请求返回 200。不以回环测试证明外部防火墙可达。
- 工具环境修复仅在远程挂载目录安装 pnpm/Rust，不更换全局 pnpm 或凭据。pnpm 初次安装遇到 NFS ownership/符号链接行为问题，使用远程独立安装目录和源码依赖链接完成验证。
- 原生 [GitHub Actions 运行 42583321223](https://github.com/KnowSky404/Pinora/actions/runs/42583321223) 完成且四个任务全部成功，绑定代码提交 `89cbfd06dc882d9db15aead00805b35189f89506`。Linux 公共检查、三个原生 target 的 `cargo clippy -p pinora --locked --target TARGET --all-targets -- -D warnings` 和 `pnpm tauri build --ci --target TARGET --bundles nsis/dmg -- --locked` 均通过。
- Windows CI 实际执行 `scripts/desktop-window-smoke.ps1`，启动 release 程序并检查非零窗口句柄和标题；日志为 `Desktop smoke passed: window 'Pinora', handle 196988`。这证明 CI 上主窗口能创建，不证明用户设备上的完整 GUI 与截图行为。
- 三个安装包均成功上传私有 Artifacts，下载后检查 EXE 的 MZ 头 / DMG 的 koly 尾部标记并计算 SHA-256。未创建 Release，未公开仓库。
- 完整 CI 日志、运行与 artifact 元数据、安装包、校验清单和两个 UI 截图保存在远程证据目录 `/path/to/local-workspace`，不进入 Git。
- 后续收尾提交仅改文档和 `.gitignore`，不更改应用源码、依赖或打包配置，使用 `[skip ci]` 避免重复相同原生构建；编译证据明确绑定上述代码提交。
- Windows/macOS 安装、可运行窗口、截图、置顶和屏幕权限真实设备验收：**待执行**，见 [清单](risks-and-acceptance.md)。

| 安装包                       | 大小（字节） | SHA-256                                                            |
| ---------------------------- | ------------ | ------------------------------------------------------------------ |
| `Pinora_0.1.0_x64-setup.exe` | 2025184      | `9ec6e1d7db977d6d8d2fb17bb47a72d4ec14de561365ce3b9591b8378593ce69` |
| `Pinora_0.1.0_aarch64.dmg`   | 3036652      | `b4d55357d4da7f26647332c40ce903764887223492c3175c8312d9ef05825fdc` |
| `Pinora_0.1.0_x64.dmg`       | 3133378      | `1d6e928650a68e8f47aa992281a16b416c3e46a6cbe2d311ff96d5b5c7ddd028` |
