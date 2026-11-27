# 开发指南

## 应用标识与升级

从 v0.6.2 起，安装包使用 `com.knowsky404.pinora` 作为应用标识。Windows 安装器沿用 Pinora 的安装记录和自定义安装目录。从 v0.6.3-pre.5 起，设置、默认近期图片和 Windows 启动日志使用新标识的数据目录。首次启动会迁移旧目录中对应的文件，自定义近期图片路径和系统凭据继续沿用。若目标已存在，保留新旧两份数据，使用新目录中的数据。Windows 默认近期图片路径为 `%APPDATA%\com.knowsky404.pinora\recent`。安装前请从系统托盘退出旧版。macOS 之后安装新标识的版本时，系统可能要求重新授予屏幕录制权限。

「常规设置 → 开机启动」为当前用户登记登录启动项。Pinora 在登录后后台运行，可从托盘打开主窗口。macOS 从旧版升级后打开 Pinora 一次即可更新原有启动项。Windows 使用项目的 NSIS 安装器安装。macOS 请将 Pinora 放入系统或当前用户的「应用程序」目录。移动 Pinora 后，开关会提示已有启动项与当前安装不一致，可关闭以移除旧启动项。Windows 重新开启前须通过 NSIS 安装器登记新安装路径，卸载时会清理启动项。开发版不管理系统启动项。系统启动项权限仍由系统管理。macOS 用户可在移除应用前关闭此项，系统的「重新登录时重新打开窗口」可单独恢复应用和窗口。

## 远程 OCR

在「远程服务 → 远程 OCR」可添加多个兼容 OpenAI Chat Completions 的 HTTPS 服务。各配置保存名称、地址、视觉模型和 API 密钥。选择「测试模型」会用表单中的值发送内置的 PINORA 样图并校验识别文字，测试可能产生费用。成功后另行保存配置。API 密钥由 Windows 凭据管理器或 macOS 钥匙串保管。

首次安装或从单一远程配置升级时，默认使用本地系统 OCR。选择一个远程配置并点击「应用默认 OCR」后，截图和贴图识别会直接把当前图片发送到该服务。更改默认配置的地址、模型或密钥、移除默认配置时，会恢复本地默认。已经交给 HTTP 工作线程的请求仍可完成。无法读取默认服务的凭据时，普通识别回退到本地系统 OCR。配置列表损坏或丢失时，可在「远程服务 → 远程 OCR」从系统凭据恢复列表，恢复后以本地为默认。若 `ocr-profiles.json` 超过设置文件大小限制，先在设置目录保留原文件并移出，再打开设置恢复。结果窗可选本地或加载已保存的远程配置重新识别，单次指定远程服务时仍会确认发送。

## 图床

在「远程服务 → 图床」点击「添加 MicroBin」，勾选「设为默认图床」后保存。填写 HTTPS 基础地址。标准 MicroBin 若启用了上传密码，只填密码。使用兼容的管理员上传服务时填写账号和密码。凭据保存在 Windows 凭据管理器或 macOS 钥匙串。

截图选区栏、编辑器和贴图的「上传到图床」会发送当前带标注的 PNG，大小上限为 16 MiB。附件设为不公开列出，七天后过期。上传成功且来源窗口仍在前台时会打开独立结果窗口，可查看图片直链、一键复制原始链接或 Markdown 图片格式，也可以直接关闭。切换到其他窗口后，链接保留在来源操作栏。新配置默认由用户主动复制，可在图床设置中开启自动复制原始链接。访问链接仍受服务端权限控制。

## 公共检查

使用 [.bun-version](../.bun-version) 和 [rust-toolchain.toml](../rust-toolchain.toml) 固定的 Bun 与 Rust 工具链。按改动选择最小验证范围，例如用 `bun run test src/SelectionOverlay.test.ts` 验证选区交互，或用 `cargo test -p pinora-core --locked <测试名>` 验证一个 Rust 场景。纯文档改动检查格式和链接。仅在改动涉及共享核心、配置迁移、影响范围难以确定或用户要求时扩展回归。下列命令供选择。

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

## VPS 公共开发

Linux VPS 可以执行上述公共检查。`cargo test --locked` 默认只检查公共 crate；明确用 `-p pinora` 才会编译 GUI runtime，并需要当前 OS 的 Tauri 系统依赖。无图形 Linux 不执行截图/原生窗口测试：替代证据是公共几何/配置单测、浏览器 UI 验证、原生 CI 构建以及手工设备验收，四者分别记录。

包管理、脚本执行和 JavaScript CLI 统一使用 Bun。`bunfig.toml` 的 `run.bun = true` 覆盖 CLI 的 Node shebang，子进程中的 `node` 兼容入口也指向 Bun，不依赖系统 Node。保留 Vite、Vitest、TypeScript、ESLint 和 Prettier；测试使用 `bun run test`，不要用 `bun test` 替代现有 Vitest 配置。临时执行未安装的 CLI 使用 `bunx --bun <cli>`。`@types/node` 仅为构建工具提供兼容 API 类型，不安装或启动 Node runtime。

依赖版本锁定在 `bun.lock`，CI 使用 `bun install --frozen-lockfile`。新增依赖使用 `bun add` / `bun add --dev`，默认保存精确版本。安装后如有脚本被阻止，先用 `bun pm untrusted` 确认具体依赖与必要性，再仅信任所需包；不要统一放开安装脚本。历史验证记录中的 pnpm 命令保留为当时证据，当前开发以本指南为准。

```sh
bun run format
cargo fmt --all
bun run dev
ss -lntp 'sport = :1420'
```

开发服务器监听 `::` 的 1420 端口。通过远程主机名预览时，在启动前将 `PINORA_DEV_HOST` 设置为浏览器使用的主机名。

按工作负载选择存储：子进程临时目录、浏览器 profile/socket 优先使用本地私有目录；截图、导出日志、安装包和保留证据使用远程挂载存储。本 VPS 的任务 worktree 与构建输出按根目录约束放在任务专属远程目录，复用既有工具/依赖路径，不搬迁现有配置或凭据。示例（先确认 mount 和空间，目录由调用者创建）：

```sh
export TMPDIR="$(mktemp -d /tmp/pinora-dev.XXXXXXXX)"
export TMP="$TMPDIR" TEMP="$TMPDIR"
export CARGO_TARGET_DIR=/path/to/mounted/pinora-target
export BUN_INSTALL_CACHE_DIR=/path/to/mounted/bun-cache
bun install --frozen-lockfile
bun run build --outDir /path/to/mounted/pinora-dist
```

原生打包时 Tauri 的 `frontendDist` 必须指向实际 Vite 输出。普通工作站/CI 使用默认 `dist/`，不要提交生成目录。如当前环境需要将依赖安装到远程目录，可在挂载目录的独立安装目录复制 `package.json`、`bun.lock` 和 `bunfig.toml`，执行 `bun install --frozen-lockfile --backend=copyfile`，再将项目的 `node_modules` 链接到该目录。`copyfile` 避免 NFS 的硬链接限制。不要把依赖复制回本地；不搬迁全局凭据、已有工具或应用数据。

## 截图启动耗时定位

手测记录可先用[截图操作流程与手测状态](specs/capture-user-flow.md)标注入口、最后正常状态及实际现象，再对照下面的日志阶段。

Windows 日志位于 `%LOCALAPPDATA%\com.knowsky404.pinora\logs\startup.log`，达到 256 KiB 后轮转为同目录 `startup.previous.log`。启动后分别从主界面和全局快捷键连续截图三次，保留两个文件并注明首次/后续、屏幕数与分辨率、系统缩放及应用版本。日志只记录阶段、时间、进程号与截图编号，不保存画面或用户路径。

`capture.*` 同一轮带 `capture_id`，`elapsed_ms` 从后端收到命令起累计，`step_ms` 为相邻阶段间隔。关注 `snapshot`/`layout`/`display.metadata`、`wgc.device`/`wgc.frame`、`background`、`overlay.window.ready`/`configured`/`init`/`loaded`/`shown`：分别区分显示器查询、原生捕获、PNG/传输与 WebView 加载。多屏会重复部分阶段。`overlay.shown` 后到 `selection.finished` 含用户选区时间，不能计作截图启动卡顿；`capture.completed` 表示后端结果准备完成，不能代替画面已显示的设备验收。快捷键/托盘入口先看 `external_capture.requested` → `checked` → `dispatched` 的绝对毫秒，再与最近的 `capture.request` 对齐；旧编辑器仍在标注时，间隔包含后台提交和等待暂存的时间。

首次创建 WGC/D3D 设备或选区 WebView 与后续截图可能不同。先用新安装包日志确认最大间隔再优化；Linux 几何单测、模拟 IPC 浏览器验收与 Windows 交叉编译都不测量设备上的截图启动耗时。

### v0.2.1 与 v0.2.0 对比

完全退出旧进程再安装新包，确认日志包含 `build.version=0.2.1`。保持双屏分辨率、DPI 和桌面内容尽量一致，等待主窗口加载后，主界面截一次，再用快捷键连续截五次；发回当前 `startup.log` 及存在的 `startup.previous.log`。取消一次再截图可作为额外恢复检查，锁屏/解锁和显示器变化另行测试，不混入六轮基线平均值。

健康设备首次出现 `capture.wgc.device.create.begin/end`，后续应看到 `capture.wgc.device.reused`。只缓存 D3D 设备，WinRT 包装仍在当前采集线程创建；捕获项、帧池和 session 每次新建，图像保持新鲜。`item.ready` 前是显示器句柄和捕获项创建；`device.create.*` 是 D3D 创建；`device.winrt.begin` → `device.ready` 是 WinRT 包装；`pool.ready`、`session.started`、`frame.ready`、`staging.ready`、`map.ready` 将池创建、首帧等待及回读分别标出。`device.lost/invalidated` 后缓存被丢弃，下一请求重新创建；不要把恢复轮次当作普通缓存命中统计。

`capture.overlay.decoded` 的 `decode_ms` 是前端图片解码耗时，`viewport_ms` 是解码后尺寸/DPI 等待和必要重渲染的时间，两个值独立于该日志行的 `step_ms`。`show.begin/end`、`focus.requested/ready` 区分原生显示与焦点等待，原有 bounds/焦点校验保留。

`editor.warmup.ready` 表示隐藏结果窗口创建完成，`webview.editor.finished` 表示页面加载阶段完成；真实图片需 `image_ready` 后才显示。`capture.editor.prepared image_id=N` 可与后续 `editor.shown image_id=N` 对齐，用绝对时间衡量后端结果准备后到显示/焦点返回的延迟；后者仍不是系统合成呈现的精确时间。

设备复用和预热的收益必须以新 Windows 日志验证，不承诺 100 ms 内启动，也不将 Linux 浏览器或交叉编译当作实测提速。

### v0.2.2 按钮与快捷键交替复测

v0.2.1 新日志确认设备只创建 1 次、复用 13 次，后六轮选区就绪约 320 ms；其中无 external_capture 标记的暖态第 4 轮也是 320 ms。按钮点击到旧图预检查完成的区段未包含在旧 capture.request 计时中，不能据此认定两种入口端到端耗时相同，也不能把首次 496 ms 的设备冷态全部归因到按钮。

完全退出旧进程并安装 v0.2.2，日志确认 `build.version=0.2.2`。保持双屏/DPI不变，先热键截图一次，再“按钮→快捷键”交替三组，保留 `startup.log` 和存在的 `startup.previous.log`。按钮检查旧图时应立即显示“处理中…”；检查失败或需要确认时应恢复可操作状态，确认取消保留旧图。

新 `capture.entry source=button/external preflight_ms=N` 与后续阶段共用 capture_id。`preflight_ms` 是前端 requestCapture 进入到预检查结束的时间，包含 JS/IPC 和后端预检查，排除用户等待确认框的时间，不包含最终 capture_region IPC 传输。外部入口已有合法 revision 时这段接近零；其更早的原生入口仍看 external_capture 日志。

`preview_check.requested`、`preview_check.gate.ready`、`preview_check.finished` 带受限来源和后端 elapsed_ms，分别帮助定位等待 capture gate 与旧图可恢复性验证。finished 的 ok=false 表示失败，前端应恢复按钮并显示错误。旧调用未传入口参数时记录 unknown，旧图完整性/revision 校验保持。

本轮修复确定的即时反馈与冲突操作问题，补齐入口计时；是否还有按钮专属的额外等待需新日志确认，共有的捕获项创建约 130 ms 尚未修改。

## Windows / macOS

先安装固定版本 Bun、Rust 和 [Tauri 系统依赖](https://v2.tauri.app/start/prerequisites/)，JavaScript 工具链使用 Bun。

```sh
bun run tauri dev
# Windows x64（MSVC C++ Build Tools + WebView2）
bun run tauri build --ci --target x86_64-pc-windows-msvc --bundles nsis -- --locked
# macOS（Xcode Command Line Tools，首次先通过 rustup target add 安装对应目标）
bun run tauri build --ci --target aarch64-apple-darwin --bundles dmg -- --locked
bun run tauri build --ci --target x86_64-apple-darwin --bundles dmg -- --locked
```

Windows 截图目标为 Windows 10 1903+ / 11，需要 Windows Graphics Capture。macOS 部署目标为 12.3 及以上，首次截图可能需要授予屏幕录制权限并重启应用。各平台实测结果见 [验证记录](verification.md)。

Bun 用于开发和构建，不随应用分发；开发主机的工具链要求与 Pinora 安装包的最低系统版本分别核对。macOS 授权对象可能是开发终端或打包后的 Pinora，请分别验证。窗口只有 UI 加载后才有功能；浏览器的 `isTauri()` 分支禁用全部原生操作。

修改 IPC 时同步检查 Rust serde 字段、`src/contracts.ts`、UI 调用和对应 capability / build manifest。新增平台功能先更新公共接口与状态记录，再实现 Adapter；不能返回空结果表示成功。

配置文件为对应系统应用配置目录中的 `settings.json`，仅在用户保存设置时写入。测试未知版本、损坏或冲突时使用独立测试目录，不要修改或删除真实配置。全局快捷键插件在主线程初始化，注册和注销从工作线程执行；不要在事件循环中阻塞等待这些操作。

默认标注菜单和各工具的样式保存在同目录的 `annotation-preferences.json`。旧版可继续读取原有的 `settings.json`。标注偏好文件损坏时，截图编辑器使用默认样式。

### 快捷键占用与触发排查

启动及保存设置时，通过实际注册检测系统热键占用；失败提示具体按键和原始系统错误，已知 `AlreadyRegistered` 错误明确标为占用，其他错误不推断为冲突。设置页“已注册”只表示 Pinora 注册成功，显示已保存的按键，不代表当前草稿已应用，也不保证其他软件没有拦截按键。F1/F3 等单功能键可以使用，但建议添加 Ctrl/Alt/Shift；应用内部快捷键、键盘钩子和游戏输入不能完整枚举，无法可靠报告占用者。Windows 的 [RegisterHotKey](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-registerhotkey) 没有“最后设置者优先”机制，Pinora 不强制抢占。

冲突时先保留日志，解除其他软件的热键占用后，再点“保存设置”重试，无需清空配置。注册或保存失败仍按已有事务保留旧设置/快捷键；启动时两个快捷键作为一组注册，第二个冲突可能使整组均未启用，修复任意冲突后重试整组。

Windows 日志新增 `shortcut.register.begin/ok/failed`、`shortcut.unregister.begin/ok/failed`，不记录具体按键、配置或普通输入。`shortcut.event state=Pressed/Released capture=… pin=… recording=…` 只来自 Pinora 已注册的热键；`capture/pin` 表示本次事件是否通过去重闩锁。若按键时有 `Pressed capture=true recording=false`，再对齐 `external_capture.requested → checked → dispatched` 排查后续流程；只有注册成功而没有事件不能直接证明被哪个软件占用。`recording=true` 表示正在录制设置，此时不截图/贴图。

Windows 真机定点复测：让另一测试应用先注册 F3，再启动配置为 F1/F3 的 Pinora，确认 F3 占用提示、整组状态与按钮截图可用；释放 F3 后保存原设置，确认两键均已注册并可重复截图/贴图。随后在问题软件前台分别试 F1/F3 与带修饰键的组合，保留两个日志及操作时间，区分注册失败、未收事件和后续截图流程。不要用单测或交叉编译替代这项设备验收。

图标来自仓库内的自有 SVG，修改后运行：

```sh
bun run tauri icon src-tauri/icons/icon.svg --output src-tauri/icons
```

## 开发与交付流程

所有仓库变更遵循根目录 [AGENTS.md](../AGENTS.md)：独立 worktree 与功能分支开发，必要验证和原子提交，每次推送或创建 PR 前完成本地 `/review` 并解决问题。PR 仅等待自动触发的 Codex 机器人审查；确认未自动触发时记录 `not_triggered`，满足其余条件后直接 rebase 合并。禁止手动召唤机器人；合并后核验结果并清理本任务分支和 worktree。具体门禁和异常处理以 `AGENTS.md` 为准。

## CI 与凭据

为减少私有仓库 Actions 分钟消耗，push、PR、tag、Release 和定时任务均不自动运行 CI，提交前按改动执行必要的 [本地检查](#公共检查)。原生行为需要在对应 Windows/macOS 设备验收，并与交叉构建结果分别记录。仅在用户明确授权运行 CI 后，手动运行 [Check and build](https://github.com/KnowSky404/Pinora/actions/workflows/ci.yml)，并选择要验证的分支或 tag。

workflow 仅保留 `workflow_dispatch`，没有自动入口；创建 tag 或 Release 不会启动 CI。版本可以在本地构建验证后按授权单独发布。准备版本时，先完成本地检查并核对 `package.json`、`src-tauri/Cargo.toml`、`src-tauri/tauri.conf.json` 及锁文件中的版本，再将 tag 指向已验证的提交并推送。workflow 仍先执行 Linux 检查，成功后才运行三个原生构建、Windows 主窗口 smoke test 和安装包上传；不会创建 Release 或自动分发，Artifacts 保留 14 天。

`.github/workflows/ci.yml` 固定 Bun、Rust、runner 系列及 action SHA。Linux 不构建桌面依赖；Windows/macOS 执行 native clippy 和 Tauri bundle，使用 `--locked`。Intel 通过 macOS runner 编译 x86_64 target，不因此宣称在 Intel 硬件运行过。Hosted runner 镜像与 OS SDK 会随供应商更新，不承诺二进制逐字节一致。

PR 合并规则不能要求这些仅在获明确授权后手动运行的检查：`Linux public logic`、`x86_64-pc-windows-msvc`、`aarch64-apple-darwin`、`x86_64-apple-darwin`，也不能强制要求 `Check and build` workflow。若以后启用分支保护或 rulesets，只移除相应 CI 必需依赖，保留其他保护规则。2026-11-10 查询：唯一分支 `main` 的 `protected` 为 `false`；GraphQL 返回 branch protection rules 和包含父级的 rulesets 均为 0。REST 保护接口因当前私有仓库套餐返回需升级 GitHub Pro，无需更改远端规则。

推送前检查 `git diff --check`、改动相关的本地验证与敏感文件，并完成本地 Codex review；保持原子 Conventional Commit。不提交 `.env`、证书、密钥、个人截图；已有登录用于 GitHub 操作，不复制到项目。未来签名凭据只放 GitHub Secrets。默认构建未配置签名、公证或自动更新。内部安装包可能触发 Windows SmartScreen 或 macOS Gatekeeper。

通过 `gh run list --workflow ci.yml` 查看运行，再使用 `gh run view RUN_ID` 和 `gh run download RUN_ID -n ARTIFACT_NAME -D DEST` 获取内部包。不要用未经验证的旧运行给新提交背书。真机验收按 [验收清单](risks-and-acceptance.md) 记录 OS、版本、提交、屏幕组合及结果，避免提交包含私人内容的截图。

发布上传后，从 Release 下载本次安装包并核对大小和 SHA-256。校验一致后，清理本次专属的 Cargo 构建目录、前端构建和依赖副本、NSIS 打包及解包目录、下载副本与临时 checkout。保留最终安装包、校验和、构建报告及验证日志；共享依赖缓存与交叉工具继续复用。

## v0.2.3 共同路径与入口复测

范围和回滚见 [SPEC](specs/capture-startup-v023.md)。本轮将 Windows 每次边界验证中的 client position/size 查询合并到一次主线程回调，仍保留显示前后两轮边界校验及焦点检查。每屏 item/pool/session 仍逐次创建，无常驻录屏或旧帧复用。减少主线程往返的实际收益待 Windows 验证，不能从 Linux 交叉编译推断。

新增 `capture.scheduler queue_us/gate_us` 分别记录后端收到命令到 blocking worker 开始，以及 worker 内获取 capture gate 的时间。queue 不包含前端发起前或 IPC 传输时间。每屏 `wgc.monitor.checked`、`factory.checked`、`item.create.finished`、`item.size.checked` 带 `display_id/call_us/ok`，分别测量显示器查找、interop factory、CreateForMonitor 和 Size；call_us 在写日志前截取，不将整个 item.ready 区段归因单个 API。

`overlay.bounds.query` 的 dispatch_us 为发送主线程回调到回调开始的时间，query_us 为同回调内两次原生几何查询；`bounds.checked` 与 `focus.checked` 的 attempts、roundtrip_us、retry_wait_us 区分查询次数、查询往返累计和实际重试等待，elapsed_us 是局部整段耗时。这些字段不等于旧日志 step_ms，两个 bounds.checked 分别对应显示前后检查。正常路径没有新增固定等待。

完全退出旧进程并安装，日志确认 `build.version=0.2.3`；首轮单独记录，预热后按“按钮→快捷键”交替至少五组。保持主窗口位置、双屏布局、分辨率、DPI及桌面内容一致，记录主窗口是否前台；暂不把前台状态当成根因。每轮完成相同大小选区或取消，不把框选、确认框等待和恢复轮次混入暖态性能统计。额外检查旧图确认取消、取消后再截图、跨屏/混合 DPI/负坐标、锁屏恢复和布局变化。

保留 `startup.log` 与存在的 `startup.previous.log`；分别分析，若要合并需按旧日志→当前日志的时间顺序且避免重复内容。无需额外依赖：

```sh
python3 scripts/analyze-capture-log.py /path/to/startup.log > capture-timings.json
PYTHONDONTWRITEBYTECODE=1 python3 -m unittest discover -s scripts -p 'test_analyze_capture_log.py'
```

工具按进程启动、版本和 capture_id 分组，来源仅采纳 capture.entry，缺少来源时为 unknown；暖态排除首个观测轮、设备失效和设备创建/重建轮次（JSON recovery 包含设备初始化）。日志从中途开始时，首个观测轮不一定是真正冷启动。JSON 包含每轮入口、snapshot、item 准备累计、overlay 和局部 API 耗时，缺失区段保留 null。外部入口还可能来自托盘；本次用户实验的 external 是快捷键，工具不会自行猜测。

阶段差统一使用 elapsed_ms，因此原日志按绝对时间戳算出的 item 准备约 138/118 ms，在工具中为约 139/119 ms；约 1 ms 的记录取整差异不是性能变化。preflight 加 request→shown 仍只是目前可测入口区段，不包含所有 IPC/事件调度，也不代表系统合成实际呈现时间。

## v0.3.1 截图与贴图统一编辑复测

方案见 [SPEC](specs/capture-editor-unification.md)。按钮、快捷键与托盘共用 `capture_region`，差别仅为入口预检/恢复；结果窗先以透明内容显现使 viewport/DPR 更新，再检查源尺寸与物理布局、显示内容、聚焦并释放选区背景。`editor.viewport.prepare` 记录 native 客户区尺寸和缩放；不能把这条记录视为屏幕呈现证明。未就绪 generation 即使已显现也受 watchdog 恢复保护。

框选外部40%暗层不写入输出。候选与贴图共用一级图标，文字/形状/打码参数按需展开；文字在图片内输入，Enter/Shift+Enter换行、Ctrl/Cmd+Enter确认、Esc取消、失焦确认。已有标注可拖移/双击编辑，向量快照最多100步、100对象，每段最多2000字符。底图与文档保留在当前会话，不堆叠像素快照；贴图继承对象，近期图片与磁盘导出只保留扁平PNG/JPG。JPG是显式有损格式。

贴图右键扩展工具区而不缩放图片，小图也能显示工具；点击贴图图标或再次右键收起。工具展开时暂停滚轮缩放，收起后恢复；完成/ Esc关闭贴图。候选完成按 `copyOnComplete` 决定是否复制，旧配置缺字段默认true；复制失败仍可不复制直接完成。

Windows真机应固定桌面内容与DPI，按钮/快捷键交替至少五组；核对没有比例报错、未选区变暗、提交无暗层残留；小字/细线与PNG/剪贴板原像素对比。分别在125%、150%、350%和跨屏移动后验证工具栏、右键、原位文字、拖移、双击、撤销重做；开关关闭后完成不改变剪贴板，再开启恢复默认行为。覆盖安装确认主界面、关于及 `build.version=0.3.1` 一致。浏览器模拟与交叉编译不代替该验收。

## v0.3.0 画质、标注与升级复测

实现与回滚见 [SPEC](specs/capture-quality-annotations.md)。版本徽标和关于由 package.json 构建值统一生成，原生版本同步到 Cargo/tauri 配置。Windows 使用与原包相同的 currentUser scope 和安装身份，优先复用注册目录；既有 NSIS Restart Manager 只处理目标 exe，postinstall 仅修复已有本用户快捷方式并尊重 /NS。运行中升级、快捷方式真实目标和新单实例保护必须在 Windows 验证。v0.2.3 及更早版本不参与新 mutex；另一目录的旧副本需先退出或卸载，不扫描清理未知目录或用户数据。

关于→打开日志目录只打开 diagnostics 实际使用的 `%LOCALAPPDATA%\com.knowsky404.pinora\logs`，创建/打开失败可重试，无自动上传。日志仍只记录阶段和耗时，不记录截图或文字标注；其他平台尚未启用文件日志时返回明确错误。

框选默认保持原亮度，松开后不再突然整屏变暗；结果解码、原生边界及焦点通过后即释放全屏冻结背景。Windows 使用原生 client 像素定位、整数像素工具区，前端按 physical/DPR 显示；跨 DPI 移动后更新实际 DPR，不把已显示图片按新窗口比例缩放。隐藏 WebView 不依赖 requestAnimationFrame 才能 ready，只有实际布局不匹配时有界重试。未将 PNG 改成有损或降采样。

操作栏“标注工具”包含文字、箭头、方框、椭圆和马赛克，候选面板可滚动；颜色、线宽、字体字号和像素块可调。字体来自本机安装字体，缺失字体按浏览器回退，不下载字体。最多100项操作、每段文字最多2000字符，撤销重做保存操作列表，不堆叠全尺寸快照。Canvas backing 等于原图，复制/PNG/JPG/贴图/关闭默认复制均先提交原尺寸PNG；导出JPG仍按用户显式选择有损，PNG和剪贴板无损。

标注面板打开前取得同代编辑保护。启动新截图或打开近期图片时，后台提交旧编辑器的标注，等待未另存的标注结果暂存成功，再收起旧窗口。失败时保留旧编辑器，可重试暂存。重新打开可见操作栏只激活原窗。显式输出前先提交最新标注。近期图片容量仍按用户设置执行。

真机验收：

1. 安装前记录旧目录及配置/近期项，检查当前用户覆盖升级和卸载后重装；若仍有旧副本，确认快捷方式实际目标与 exe 文件版本，退出其它目录的旧进程。启动/重复点击开始菜单应仅有一个新版本实例，托盘或最小化后可再次激活。
2. 确认主界面、关于和 `build.version=0.3.0` 一致。固定主窗口、双屏布局/DPI及桌面内容，首轮单列，预热后按钮/快捷键交替至少5组；截图延迟本轮收尾，不将确认、框选和恢复轮次混入暖态。
3. 用小字/1像素细线连续框选，检查原位/跨屏/负坐标/125%和混合DPI无意外缩放；松开不变暗，进入结果后桌面可操作。拖动结果到另一DPI屏幕，图像与贴图位置保持一致。
4. 五类标注与自定义参数、撤销重做、PNG/剪贴板、关闭和快捷键贴图逐项验证。替换预检失败应保留旧编辑器，重开可见操作栏不重置；失败重试、取消截图、锁屏/解锁和显示器变化另记。
5. 用关于入口打开并保留 startup.log / startup.previous.log。现有分析脚本继续可用；新增 `overlay.prepare.dispatch` 记录整个Windows显示批处理排队，`prepare.checked` 区分耗时与重试，回调内旧 bounds.query 的 dispatch_us 接近零不表示整体没有排队。

Linux/浏览器模拟 IPC、模拟 DPR、Windows 交叉构建及 NSIS 结构检查均不等于 Windows 实际升级、字体、合成呈现或原生捕获画质验收。

## v0.3.2 贴图与紧凑操作栏复测

方案见 [SPEC](specs/pin-rendering-toolbar-v032.md)。Windows 安装后确认主界面、关于和日志均为 0.3.2；使用固定文字、单像素细线与透明 PNG，比较默认贴图、右键展开、收起的清晰度和位置，分别验证 125%/150%/350% 及跨屏移动。收起时也按实际客户区物理尺寸布局；1:1 位图采用原尺寸与合成器比例，避免 CSS 宽高取整造成额外缩放，主动缩放不改变 PNG。

双击空白关闭贴图，双击已有对象进入编辑；按钮、参数和文字框不应被双击关闭。滚轮缩放时比例居中显示，包括 100%，最后一次原生缩放完成后约 700 ms 自动隐藏；连续输入延长显示，普通 DPI/resize 不让提示常驻。

结果栏打开时背景整体变暗，图片维持原亮度；拖移不留亮洞。复制、保存成功或取消仍保留背景，完成/贴图/清空/新截图/退出释放；失败或超时不能把桌面困在蒙版中。新截图前确认旧背景已清理。历史图不会伪造桌面背景。

只保留一个保存图标，先在截图与输出中保存 PNG 或 JPG 默认格式，再检查原生保存对话框的默认扩展名与实际编码；取消、覆盖确认、只读目标及失败恢复仍需验证。用位于桌面四边和接近全屏的选区检查工具栏：上下横排、左右竖排，参数和错误出口可达，图片不为工具区缩放。

浏览器模拟、交叉编译和安装包结构检查不等于 Windows 原生清晰度、剪贴板、焦点或安装升级验收。

蒙版保留期间，分别从快捷键、托盘打开主窗口/设置，检查替换确认在蒙版之上；取消应保留截图与蒙版，返回截图后主窗口恢复原置顶状态。在此期间保存新的置顶偏好后，再次切换焦点确认偏好生效，无设置锁/主线程相互等待。

## v0.4.0 基础功能复测

从 Release 安装 Windows 包，先记录 OS、显示器与缩放，保留原配置/近期图片。当前改动没有配置格式迁移。

1. 形状中选择直线，画水平/斜线，移动/双击改颜色线宽，撤销/重做并保存原尺寸 PNG。马赛克面板切换模糊，调强度，确认仅处理选定区域，取消/失败仍可撤销。模糊不保证安全脱敏。
2. 贴图右键，透明度 20/50/100%，工具栏始终清晰，导出仍保持源像素/透明度。收起后拖到工作区及其他贴图边缘，确认 10 逻辑点内吸附、远处不吸附；关闭开关后不吸附；Windows 交换左右主键后仍在释放时吸附。双屏/不同 DPI 和大图分别复测。
3. 框选界面悬停前后重叠窗口，单击/Enter 选择前方窗口；Alt 跳过。拖动自由框选、负坐标副屏、最大化/最小化及无可识别窗口时均可继续；快照以后边界不跟随桌面变化。
4. 工具栏识别当前截图或已标注贴图，核对中文/英文/多行、小字和透明 PNG。编辑结果后复制到文本软件；Ctrl/Cmd+C 在结果输入框中保留文本复制。无文字、缺语言组件、过大图片、反复识别/收起面板和失败重试不丢图片。
5. Windows 使用用户语言配置和已安装的 OCR 语言组件，最长边由系统 MaxImageDimension 决定，超限提示分块，不悄悄缩小；macOS 13+ Vision 自动识别语言，12.3 使用系统支持的中英文识别语言。应用自身额外限制最长边 8192、1600 万像素及会话预算。系统 OCR 在本机处理。将远程服务设为默认后会直接发送当前图片，单次选择远程服务需原生确认。远程输入 PNG 上限为 16 MiB。识别文字不写入诊断日志。

实际 Windows OCR、剪贴板、原生拖动/吸附、枚举和 macOS Vision 效果不可由 Linux 浏览器模拟验收。

## v0.4.1 稳定性与操作栏复测

直接运行新安装包覆盖 v0.4.0，无需手工卸载；遇到运行中应用提示时先退出 Pinora。确认安装目录、配置、快捷键和近期图片保留，日志为 `build.version=0.4.1`。NSIS 模板固定于 Tauri CLI v2.12.4（MIT 许可随模板保留），仅同版/新版 NSIS 安装跳过维护选择；升级 CLI 时必须对照上游检查模板差异。MSI 迁移和降级继续走原维护流程。

保持双屏 125% 缩放，连续截图十次，并对奇数宽高选区、屏幕边缘及跨屏分别检查。图片应原位显示且不报比例错误；失败时保留 startup.log 中的 `editor.viewport.prepare`、`editor.viewport.failed` 与界面错误，后者包含 CSS viewport/DPR/图片矩形，不包含图像或 OCR 文字。不得只凭日志 shown 判定显示正确。

在操作栏新增文字“111”，Enter 确认后按 Delete/Backspace 删除，撤销恢复；文字编辑中删除键只删字符。检查文字框半透明、默认单行且随内容增长；字体、字号、颜色和形状设置同栏排列、hover 有说明，一级与二级之间无空隙。四向栏各检查一次。

识别文字后在独立窗口调节窗口大小，确认长文本、按钮和「已复制文字」提示仍可用。点击「复制文字」后，在记事本粘贴，再点击完成后粘贴，均应为文字。分别验证 OCR 空结果与失败重试。右键贴图 → 贴图设置，可调透明度及边缘吸附；在图片上 Ctrl+滚轮以 5% 改变透明度并显示提示，范围 20%–100%，普通滚轮继续缩放。默认保存名如 `Pinora_20261113090405.png`，JPG 设置对应 `.jpg`，取消和替换确认保持可用。

Windows/macOS 的真实系统 OCR、剪贴板、WebView DPI 和升级安装须在设备验收；浏览器 mock IPC、公共 Rust 测试和 Windows 交叉编译均不替代设备证据。

## v0.4.2 原生 viewport 复测

v0.4.1 的设备日志确认 CSS viewport 不能直接反推 HWND 物理尺寸：125% DPI 下，400×311 原生窗口可能报告 320×250 CSS viewport，而 399×88 原图显示仍准确。v0.4.2 改为同步并检查原生 WebView client bounds；前端只保留原图解码、图片物理显示尺寸和 DPR 握手，不以 CSS viewport 作为窗口尺寸证据。

覆盖安装后确认日志 `build.version=0.4.2`，保持原双屏 125% 缩放，重复小区域（约 399×88）及奇数宽高截图，再从按钮/快捷键各连续截图数次。`image.viewport.native.checked` 应显示 `origin=0,0`、`expected` 与 `actual` 一致且 `ok=true`；操作栏显示、保存/贴图仍应可用，原图不应缩放。若失败，保留 startup.log、startup.previous.log 和错误截图；同时检查原生 bounds 日志与 `editor.viewport.failed`，不能只凭 shown 判定成功。

不要把 `CSS viewport × DPR` 与 HWND 差 1.5 像素作为真实窗口错误，也不要因为图片可见而跳过原生窗口或图片尺寸校验。真实 native bounds 不符、查询失败、图片原始尺寸或显示尺寸不符仍会拒绝并保留截图供恢复。

## v0.4.3 编辑与默认双平台交付

见 [SPEC](specs/editor-text-redaction-v043.md)。文字初始约两个全角字符，按实际字体测量扩宽并按显式换行扩高；点击另一位置直接继续输入。打码提供矩形/椭圆；轮廓颜色和线宽只提示拖动选区，不进入导出像素。该版调整了 OCR 面板布局。当前结果、重试与复制操作位于[独立文字识别结果窗口](specs/capture-user-flow.md#独立文字识别结果窗口)。

从此版本起，发布默认提供 Windows x64 NSIS，以及 macOS Apple Silicon 和 Intel DMG。优先在已有原生环境打包，Linux VPS 可交叉构建 Windows；macOS 需 macOS/Xcode 环境。缺少 Mac 环境时先明确缺口，再按用户选择使用 Mac 或获明确授权的手动 Actions；不自动扩大 CI 授权。发布记录分别注明签名/公证、构建平台与真机验收结果，不能用历史包替代本次源码的包。

## Windows UI 元素自动选框

方案和限制见 [性能与自动保存 SPEC](specs/capture-responsiveness.md)。Windows 截图就绪后使用 MSAA 位置命中和父链几何，滚轮向上/`2` 扩大父级，向下/`1` 缩小，单击或 Enter 选中候选；Alt 暂时跳过自动候选。有效选区进入 S05，可移动或重选，再确认。查询失败或超时安静回退窗口；macOS 保留窗口与手工框选。网页纯布局 div、Canvas/游戏、自绘界面及不支持被遮挡 HWND 命中的供应方不保证提供节点。

只从截图前记录的最前方窗口客户区查找；父链必须回到该根，窗口 PID、可见性及物理边界前后保持一致。原生标识只留在后端 session，IPC 仅返回矩形。不读取名称、文字或值，也不操作控件。单 MTA worker、长度 1 队列，最多 8 次命中下探、24 级父链、180 ms 整轮预算，回复最多等 200 ms（IPC 和线程池调度另计）。供应方可能在单次 COM 调用中卡住；不另建无限线程，截图/取消继续可用，识别可能需重启恢复。

前端单请求在途，查询启动间隔至少 64 ms，同一内层元素内移动短时复用候选，160 ms 后对最新位置重查（即使已经停下），内层未变时保留所选父级；跨窗口或移出时重新识别。光标仍由 rAF 独立更新；Alt/拖选/锁定/取消/卸载/换 session 隔离迟到结果。

日志入口：**关于 → 打开日志目录**，Windows 路径为 `%LOCALAPPDATA%\com.knowsky404.pinora\logs`。复现后提供 `startup.log` 和 `startup.previous.log`（若存在），注明时间、Pinora 版本、目标软件、DPI，并对比同一画面普通移动与按住 Alt 各约 5 秒。v0.5.0 已有 `selection.elements.completed elapsed_ms/count`；本次新增 `query`/`session`、`native.start queue_ms`、`native.hit root_ms`、`native.parents hit_ms`、`native.completed elapsed_ms/count` 和 `native.failed hresult`，以及 `timeout`/`unavailable`/`worker.failed`。最后出现的原生阶段可辅助判断供应方卡在哪里。日志不记录元素内容、截图、目标句柄/PID或坐标，耗时不能代替识别准确性及实际光标帧率。

自动暂存失败不弹窗、不抢焦点，不阻止标注提交、新截图或退出；近期图片仍显示状态和重试入口。默认完成后复制到剪贴板，尊重用户关闭该设置和 OCR 已复制文字。自动复制失败记 `clipboard.auto_copy.failed` 后仍可完成，显式复制/另存错误正常返回；退出不再检查截图可恢复性。替换旧标注的过程见[截图状态 S02](specs/capture-user-flow.md#截图会话)。覆盖正式文件和清理历史仍需确认。

Windows 真机用记事本/资源管理器及 Edge/Chrome/Firefox 的按钮、输入框、列表和网页容器确认命中、父级和最终选区一致。覆盖 125%/150%/负坐标/多屏、叠放窗口、目标移动/关闭、无辅助功能或无响应软件、连续十轮，以及磁盘不可写/剪贴板占用情况下完成与退出。保留日志与屏幕/DPI 信息，对比 Alt A/B；Linux 单测、浏览器模拟 IPC 与 Windows 交叉编译不能代替设备验收。
