# Pinora

面向 Windows 10/11 与 macOS 的本地优先截图工具。Private First：当前仓库及内部构建不公开，不授予开源许可，版权见 [COPYRIGHT](COPYRIGHT)。

Phase 1 的截图、输出、托盘、快捷键和基础设置代码已接入，当前仍是技术预览；Windows/macOS 原生交互及设备矩阵尚待验收。macOS 锁屏期间的会话失效尚无法可靠检测，选区失焦取消仅是部分缓解，不能视为完整 MVP。Windows 使用 WGC 单帧采集；macOS 使用 CoreGraphics 采集屏幕上的窗口。浏览器模式仅供 UI 开发，不提供假截图。

主窗口使用左侧菜单切换截图、近期图片、快捷键、输出设置和关于页面；窗口按当前显示器工作区与 DPI 计算尺寸，禁止手动调整、最大化和页面缩放。

截图入口统一为区域选择，显示原亮度冻结桌面与选区边框，不再整屏变暗；鼠标拖拽出有效区域后松开，即进入图片操作栏；零面积或桌面空隙不会提交。纯键盘可用方向键移动、Shift 加速、空格设置起点、Enter 确认、Esc 取消。默认区域截图快捷键在 Windows 为 `Ctrl+Shift+9`，在 macOS 为 `Command+Shift+9`；贴图默认 `Ctrl+Shift+0` / `Command+Shift+0`，操作栏打开时在原位贴当前截图并关闭操作栏，否则读取系统剪贴板图片；两组键均可录制、手动勾选修饰键并下拉选择按键，也保留直接编辑；可独立关闭，支持 `F1`、`F2` 等单功能键（Windows 的 `F12` 为系统保留键）。截图完成后图片保持选区位置与桌面尺寸，下方浮动图标栏可复制、保存 PNG/JPG 或贴图，鼠标悬停或键盘聚焦显示功能提示；工具栏在下方空间不足时改放上方，再不足时覆盖图片边缘，不移动图片。关闭截图操作窗口或按 Esc 默认复制当前图片，会替换剪贴板内容；标注面板打开时 Esc 先收起面板，输入框内不会误关结果。主窗口不显示截图预览。贴图可拖动、滚轮缩放，双击或 Esc 关闭；右键菜单目前仅提供关闭，最多同时 8 张。

操作栏“标注工具”提供文字、箭头、方框、椭圆和马赛克，可设置颜色、线宽、字体字号和像素块大小，支持撤销/重做。标注按原始分辨率合成无损 PNG，复制、保存、贴图或关闭前先提交编辑；编辑会话期间替换截图需要确认，近期项仍按容量淘汰。

截图自动暂存在本机，默认为最近 10 张，可在“近期图片”页调整为 1–100 张、选择目录并重新打开。支持单张清理和一键清空，数量与目录可恢复默认。暂存不是正式保存，超出容量时会淘汰最旧图片；选择云同步目录时，文件可能由同步服务上传。关闭主窗口会在托盘可用时隐藏应用；替换或退出时，尚未正式保存且无法确认从近期图片恢复的截图会要求确认。

截图保留启动时可见的 Pinora 窗口和贴图，结果图按原位置和像素就绪后立即释放全屏背景。设置支持恢复默认，框选和操作栏的边框粗细、颜色可调，边框不写入输出图片。

## 开发与验证

工具链：Bun **1.4.3**（`.bun-version`）、Rust **1.93.0**（`rust-toolchain.toml` 自动选择）。开发统一使用 Bun，不需要安装 Node.js 或 pnpm；`bunfig.toml` 的 `run.bun = true` 强制现有 CLI 使用 Bun runtime。依赖解析固定在 `bun.lock` 和 `Cargo.lock`，新增依赖默认保存精确版本。不要升级锁文件来绕过构建问题。

```sh
bun install --frozen-lockfile
bun run typecheck
bun run lint
bun run format:check
bun run test
bun run build
cargo fmt --all -- --check
cargo clippy -p pinora-core --locked --all-targets -- -D warnings
cargo test -p pinora-core --locked
```

Linux VPS 不需要安装 GTK/WebKit、Windows SDK 或 Xcode 就能运行上述公共代码检查。默认 Cargo workspace member 是 `pinora-core`，**这不等于桌面运行时通过编译**。UI 预览：

```sh
bun run dev
```

监听 `::` 的 1420 端口；VPS 浏览器地址为 `http://example.invalid:1420`。检查 `ss -lntp` 确认 IPv4/IPv6 的实际可达性。开发服务器只在开发期间开启。

Windows/macOS 安装 Bun、Rust 和 [Tauri 系统依赖](https://v2.tauri.app/start/prerequisites/) 后（无需安装该页面 JavaScript 工具链部分的 Node.js）：

```sh
bun run tauri dev
# Windows x64（MSVC C++ Build Tools + WebView2）
bun run tauri build --ci --target x86_64-pc-windows-msvc --bundles nsis -- --locked
# macOS（Xcode Command Line Tools；首次先 rustup target add 对应 target）
bun run tauri build --ci --target aarch64-apple-darwin --bundles dmg -- --locked
bun run tauri build --ci --target x86_64-apple-darwin --bundles dmg -- --locked
```

macOS 最低目标版本 12.3；Windows 截图验证目标为 Windows 10 1903+ / 11，需确认 WGC 可用。首次截图可能请求屏幕录制权限，授权后可能需要重启。不要使用 Linux 交叉编译替代原生编译或真机测试。

## 内部安装包

Windows 启动诊断日志位于 `%LOCALAPPDATA%\uk.knowsky.pinora\logs\startup.log`，记录窗口、托盘、设置、快捷键、近期图片和 WebView 的启动阶段，不记录截图或配置内容；文件达到 256 KiB 后，下次启动保留为 `startup.previous.log`。可在“关于”一键打开日志目录。如遇空白或未响应，保留这两个日志及 Windows 应用程序事件记录。Windows 安装包使用当前用户安装，覆盖升级复用已注册目录并修复已有快捷方式；重复启动会激活已有实例。旧版本另一目录的副本请先退出或卸载，不会自动扫描删除。

仅在用户明确授权运行 CI 后，手动运行 [Check and build](https://github.com/KnowSky404/Pinora/actions/workflows/ci.yml) 时构建。push、PR、tag 和 Release 均不自动运行 CI，开发者须在提交前完成上述本地公共检查；原生改动还需在对应 Windows/macOS 环境验证。Linux 检查通过后，Windows x64、macOS Apple Silicon 和 Intel 分别构建，保留 Windows 主窗口 smoke test；安装包在对应运行的 Artifacts 中保存 14 天，需要仓库权限下载。版本发布与安装包交付按用户授权单独执行；无自动发布或更新服务。

构建默认未配置发行签名和 Apple 公证。内部包可能触发 Windows SmartScreen / macOS Gatekeeper；正式分发前必须另行配置证书和 GitHub Secrets。CI 编译成功仅证明构建，不证明截屏权限、真实显示器、置顶或 GUI 已验收。

## 目录

```text
Pinora/
├── src/                        React UI、IPC 类型、前端测试
├── crates/pinora-core/src/      capture / geometry / config / annotation / ocr / window
├── src-tauri/
│   ├── src/platform/           Windows/macOS 截图适配；其他 OS 显式不支持
│   ├── src/window.rs           Tauri 置顶窗口适配
│   ├── capabilities/          按主窗口、框选与图片窗口划分的最小 IPC 权限
│   ├── icons/                  自有 SVG 源图及平台图标
│   ├── Info.plist              macOS 权限用途说明
│   └── tauri.conf.json         桌面窗口、CSP、安装包配置
├── .github/workflows/ci.yml    公共检查及三个原生构建目标
├── scripts/                    Windows CI 窗口启动自检
├── docs/                       架构、开发、风险、路线图与验收
├── Cargo.lock / bun.lock
└── COPYRIGHT
```

更多见 [架构与选型](docs/architecture.md)、[开发指南](docs/development.md)、[路线图](docs/roadmap.md)、[Phase 1 MVP SPEC](docs/specs/phase-1-mvp.md)、[桌面体验迭代 SPEC](docs/specs/desktop-experience.md)、[截图交互与近期图片 SPEC](docs/specs/capture-workflow-recent-images.md)、[风险与验收](docs/risks-and-acceptance.md)、[画质与标注 SPEC](docs/specs/capture-quality-annotations.md)。没有用户账号、内置云同步、遥测、在线服务或 OCR 上传实现。不要把密钥、截图、日志中的个人内容或证书提交到仓库。
