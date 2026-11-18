# Pinora

面向 Windows 10/11 与 macOS 的本地优先截图工具。Private First：当前仓库及内部构建不公开，不授予开源许可，版权见 [COPYRIGHT](COPYRIGHT)。

Phase 1 的截图、输出、托盘、快捷键和基础设置代码已接入，当前仍是技术预览；Windows/macOS 原生交互及设备矩阵尚待验收。macOS 锁屏期间的会话失效尚无法可靠检测，选区失焦取消仅是部分缓解，不能视为完整 MVP。Windows 使用 WGC 单帧采集；macOS 使用 CoreGraphics 采集屏幕上的窗口。浏览器模式仅供 UI 开发，不提供假截图。

主窗口使用左侧菜单切换截图、近期图片、快捷键、输出设置和关于页面；窗口按当前显示器工作区与 DPI 计算尺寸，禁止手动调整、最大化和页面缩放。

按钮、快捷键和托盘共用区域截图流程。框选时选区外变暗，选区内保持原始亮度，鼠标松开进入原位截图操作栏；零面积或桌面空隙不会提交。悬停高亮可见窗口，Windows 还可识别系统暴露的 UI 元素，滚轮或 `1`/`2` 切换父子级；单击或 Enter 确认，Alt 暂时跳过识别，拖动始终自由框选。方向键移动、Shift 加速、空格设起点、Enter 确认、Esc 取消。默认截图快捷键 Windows 为 `Ctrl+Shift+9`、macOS 为 `Command+Shift+9`；贴图为 `Ctrl+Shift+0` / `Command+Shift+0`，候选操作栏打开时贴当前截图，否则读取剪贴板。快捷键可录制或手动配置，支持独立关闭和单功能键（Windows 的 `F12` 保留）。

候选和贴图使用同一组图标工具，悬停或键盘聚焦显示提示；提供文字、形状（直线/箭头/方框/椭圆）、马赛克/模糊、撤销/重做、单个保存按钮（默认 PNG，可在输出设置切换 JPG）、贴图和对勾“完成”。文字直接点击图片输入，二级栏调整字体、字号、颜色；形状二级栏调整类型、线宽、颜色；像素处理二级栏选择马赛克或模糊及强度。已有标注可拖动，双击继续编辑。贴图右键展开操作栏，点击贴图图标收起；双击空白、Esc 或完成关闭贴图，双击已有标注继续编辑，最多同时 8 张。右键展开后可独立调整 20%–100% 透明度及边缘吸附；收起后拖动结束可吸附工作区和其他贴图边缘，显示设置不改变原图或导出。

操作栏紧跟图片，优先下方/上方横排，空间不足时右方/左方竖排；结果栏打开时保留变暗的冻结背景，完成或贴图后释放。新贴图默认维持原始物理像素，滚轮可主动缩放，比例居中短暂显示后自动隐藏；底图与标注对象保留到窗口关闭，原尺寸 PNG 输出不降采样。截图“完成”或 Esc 默认复制当前图，输出设置中可关闭“完成截图时复制到剪贴板”；工具栏不再单列复制按钮，`Ctrl+C` / `Command+C` 仍可复制图片，输入框内保留文本复制与 Esc 取消编辑。候选输出前提交最新标注，失败保留窗口；编辑期间替换截图仍需确认。近期图片保存扁平 PNG，重新从近期图片打开不恢复向量对象。主窗口不显示截图预览。

截图自动暂存在本机，默认为最近 10 张，可在“近期图片”页调整为 1–100 张、选择目录并重新打开。支持单张清理和一键清空，数量与目录可恢复默认。暂存不是正式保存，超出容量时会淘汰最旧图片；选择云同步目录时，文件可能由同步服务上传。关闭主窗口会在托盘可用时隐藏应用；完成时默认复制到剪贴板；自动暂存失败不打断操作，退出无需未保存确认。

截图保留启动时可见的 Pinora 窗口和贴图，结果操作栏打开期间保留背景蒙版，完成或贴图后释放。设置支持恢复默认，框选和操作栏的边框粗细、颜色可调，边框不写入输出图片。

工具栏的“识别文字”使用 Windows OCR / macOS Vision 离线识别当前图片，结果可编辑和复制；不上传、不下载独立模型、不记录识别文字。Windows 依赖已安装的系统语言识别组件；大图需分块。模糊仅作视觉处理，敏感内容需另行确认脱敏效果。

截图状态、操作流程图与问题反馈模板见[截图操作流程与手测状态](docs/specs/capture-user-flow.md)。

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

更多见 [架构与选型](docs/architecture.md)、[开发指南](docs/development.md)、[路线图](docs/roadmap.md)、[Phase 1 MVP SPEC](docs/specs/phase-1-mvp.md)、[桌面体验迭代 SPEC](docs/specs/desktop-experience.md)、[截图交互与近期图片 SPEC](docs/specs/capture-workflow-recent-images.md)、[风险与验收](docs/risks-and-acceptance.md)、[画质与标注 SPEC](docs/specs/capture-quality-annotations.md)。当前功能状态与历史约定的覆盖关系见 [SPEC 总表](docs/specs/README.md)。没有用户账号、内置云同步、遥测、在线服务或 OCR 上传实现。不要把密钥、截图、日志中的个人内容或证书提交到仓库。
