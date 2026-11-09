# Pinora

面向 Windows 10/11 与 macOS 的本地优先截图工具。Private First：当前仓库及内部构建不公开，不授予开源许可，版权见 [COPYRIGHT](COPYRIGHT)。

Phase 1 正在实施，当前仍是技术预览。主窗口已接入跨屏区域、单屏和整个桌面截图、预览和置顶，以及图片剪贴板和 PNG/JPG 保存；托盘入口和退出确认已接入，托盘的设置入口仍待完成。这些原生交互仍待 Windows/macOS 真机验收；快捷键和设置尚未接入。Windows 使用 WGC 单帧采集；macOS 使用 CoreGraphics 采集屏幕上的窗口。浏览器模式仅供 UI 开发，不提供假截图。

## 开发与验证

工具链：Node **24.22.1**、pnpm **10.28.2**、Rust **1.93.0**（`rust-toolchain.toml` 自动选择）。依赖解析固定在 `pnpm-lock.yaml` 和 `Cargo.lock`。不要升级锁文件来绕过构建问题。

```sh
pnpm install --frozen-lockfile
pnpm typecheck
pnpm lint
pnpm format:check
pnpm test
pnpm build
cargo fmt --all -- --check
cargo clippy -p pinora-core --locked --all-targets -- -D warnings
cargo test -p pinora-core --locked
```

Linux VPS 不需要安装 GTK/WebKit、Windows SDK 或 Xcode 就能运行上述公共代码检查。默认 Cargo workspace member 是 `pinora-core`，**这不等于桌面运行时通过编译**。UI 预览：

```sh
pnpm dev
```

监听 `::` 的 1420 端口；VPS 浏览器地址为 `http://example.invalid:1420`。检查 `ss -lntp` 确认 IPv4/IPv6 的实际可达性。开发服务器只在开发期间开启。

Windows/macOS 安装 [Tauri 系统依赖](https://v2.tauri.app/start/prerequisites/) 后：

```sh
pnpm tauri dev
# Windows x64（MSVC C++ Build Tools + WebView2）
pnpm tauri build --ci --target x86_64-pc-windows-msvc --bundles nsis -- --locked
# macOS（Xcode Command Line Tools；首次先 rustup target add 对应 target）
pnpm tauri build --ci --target aarch64-apple-darwin --bundles dmg -- --locked
pnpm tauri build --ci --target x86_64-apple-darwin --bundles dmg -- --locked
```

macOS 最低目标版本 12.3；Windows 截图验证目标为 Windows 10 1903+ / 11，需确认 WGC 可用。首次截图可能请求屏幕录制权限，授权后可能需要重启。不要使用 Linux 交叉编译替代原生编译或真机测试。

## 内部安装包

推送 main、提交 PR 或手动运行 [Check and build](https://github.com/KnowSky404/Pinora/actions/workflows/ci.yml)。Linux 检查通过后，Windows x64、macOS Apple Silicon 和 Intel 分别构建，安装包在对应运行的 Artifacts 中保存 14 天，需要仓库权限下载。无公开 Release、无自动发布、无更新服务。

构建默认未配置发行签名和 Apple 公证。内部包可能触发 Windows SmartScreen / macOS Gatekeeper；正式分发前必须另行配置证书和 GitHub Secrets。CI 编译成功仅证明构建，不证明截屏权限、真实显示器、置顶或 GUI 已验收。

## 目录

```text
Pinora/
├── src/                        React UI、IPC 类型、前端测试
├── crates/pinora-core/src/      capture / geometry / config / annotation / ocr / window
├── src-tauri/
│   ├── src/platform/           Windows/macOS 截图适配；其他 OS 显式不支持
│   ├── src/window.rs           Tauri 置顶窗口适配
│   ├── capabilities/          仅本地主窗口的最小 IPC 权限
│   ├── icons/                  自有 SVG 源图及平台图标
│   ├── Info.plist              macOS 权限用途说明
│   └── tauri.conf.json         桌面窗口、CSP、安装包配置
├── .github/workflows/ci.yml    公共检查及三个原生构建目标
├── scripts/                    Windows CI 窗口启动自检
├── docs/                       架构、开发、风险、路线图与验收
├── Cargo.lock / pnpm-lock.yaml
└── COPYRIGHT
```

更多见 [架构与选型](docs/architecture.md)、[开发指南](docs/development.md)、[路线图](docs/roadmap.md)、[下一阶段 MVP SPEC](docs/specs/phase-1-mvp.md)、[风险与验收](docs/risks-and-acceptance.md)。没有用户账号、云同步、遥测、在线服务或 OCR 上传实现。不要把密钥、截图、日志中的个人内容或证书提交到仓库。
