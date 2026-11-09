# 初始化验证记录

本文件记录执行证据，不能以工作流配置替代工作流运行或真实设备验收。

- 仓库：`KnowSky404/Pinora`，初始化前为空；通过 GitHub 元数据确认 Private。
- 环境：Linux ARM64 无图形 VPS；没有 Windows SDK 或 Xcode。
- 2026-11-09 本地公共验证：`pnpm typecheck`、`pnpm lint`、`pnpm test`（1 个测试）、`pnpm build --outDir <远程任务目录>/dist`、`pnpm format:check` 通过。
- `cargo fmt --all -- --check`、`cargo clippy -p pinora-core --locked --all-targets -- -D warnings`、`cargo test -p pinora-core --locked` 通过，共 4 个单测，覆盖 OCR opt-in、尺寸限制、Retina/分数缩放和非法/溢出坐标。
- Browser plugin not available，因此使用现有 Playwright/Chromium。1280×960 与 390×844 下页面标题、非空内容、无框架错误覆盖层、无横向溢出、无页面/控制台错误均通过；截图保存在远程任务证据目录，未提交仓库。
- 浏览器模式的原生按钮禁用；模拟 IPC 验证显示器 ID 0、负原点元数据、权限错误、重试恢复、图片预览、置顶状态和清除预览。模拟结果 **不证明原生截图有效**。
- Vite 1420 端口实际监听 `*`，IPv4 与 IPv6 回环请求均返回 HTTP 200；VPS 域名 Host 请求返回 200。不以回环测试证明外部防火墙可达。
- 工具环境修复仅在远程挂载目录安装 pnpm/Rust，不更换全局 pnpm 或凭据。pnpm 初次安装遇到 NFS ownership/符号链接行为问题，使用远程独立安装目录和源码依赖链接完成验证。
- 原生 GitHub Actions：初始提交后执行并补充链接与结果；不把配置文件当作构建成功证据。
- Windows/macOS 安装、可运行窗口、截图、置顶和屏幕权限真实设备验收：**待执行**，见 [清单](risks-and-acceptance.md)。
