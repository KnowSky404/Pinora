# 验证记录

## Snipaste 功能对齐首轮（2026-12-05）

基线 `afcd2a9102faa37df58f7c4e07a0138ae32c8460`。功能范围、回退方法和设备流程见 [对齐规格](specs/snipaste-parity.md)。

- 固定 Bun 1.4.3 和 Rust 1.93.0。前端 Vitest 使用 Node 运行 esbuild，在任务目录外临时覆盖 Bun 的脚本执行配置。Linux Rust 公共逻辑、前端交互、样图识别及分发资源检查涵盖本轮改动。
- Windows x64 与 macOS Apple Silicon 使用 LLVM 19 在 Linux 上执行锁定依赖的 `cargo check -p pinora --all-targets`。桌面包严格 Clippy 单独报告 `image_host.rs` 中两处基线警告，分别为 `derivable_impls` 和 `needless_return`。
- 独立复核了文件导入、原生拖放和剪贴板读取。文件在打开的句柄上校验，Unix 使用 `O_NOFOLLOW` 和 `O_NONBLOCK`，Windows 检查最终路径的重解析点属性，避免特殊文件或路径替换误入解码。剪贴板按应用内锁串行读取。
- Windows/macOS 的真实截图权限、混合缩放、原生对话框、拖放、系统剪贴板和透传恢复仍待设备验收。交叉检查覆盖 Rust 桌面代码及测试目标，尚未生成本轮安装包。

## v0.5.1 发布准备（2026-11-16）

本次仅同步 package.json、Cargo.toml、tauri.conf.json 和 Cargo.lock 的应用版本为 0.5.1，打包 [PR #20](https://github.com/KnowSky404/Pinora/pull/20) 已合并的识别性能、阶段日志与自动保存降级修复。发布从版本准备合并后的精确源码构建；本地 Windows x64 NSIS 安装器、校验文件、构建报告及 GitHub 下载回读证据保存到独立 artifacts 目录并随 Release 交付。版本一致性、相关前端测试与生产构建在本轮执行；不重新声称 Windows/macOS 真机性能或外部供应方已验收。

当前主机为 Linux ARM64，使用固定 Bun/Rust 和已有 cargo-xwin 工具链交叉构建 Windows x64，安装器未签名。不运行 Actions；没有 macOS/Xcode 环境，Apple Silicon / Intel DMG 本次缺失，不用旧包替代。安装前完全退出 Pinora，更新后确认关于页与日志为 0.5.1，并在同一画面复测普通/Alt 移动、父级切换及暂存失败后的完成/退出。

## v0.5.0 后截图识别性能与自动保存降级（2026-11-16）

范围见 [SPEC](specs/capture-responsiveness.md)。用户设备反馈仅截图模式的自动框选与十字光标卡顿，按住 Alt 明显改善；尚未收到本轮原始日志。源码确认旧路径重复扫描兄弟节点、逐像素失效候选，现改 HWND 根的 MSAA 命中/父链读取、64 ms 限频、160 ms 有限候选复用与单请求在途。该证据说明代码路径与模拟交互变化，不能当作用户 Windows 帧率或所有软件覆盖率通过。

- 前端相关 4 文件 116 项通过；随后新增连续移动限频用例，选区 2 文件 32 项通过（包含单请求/最新位置、同控件移动保持父级、跨前景窗口重查、Alt、迟到结果、锁定/取消/卸载、按下固定与拖选）。TypeScript、ESLint、生产构建通过。
- Linux Rust core `selection::` 定点 9 项通过，覆盖 session/目标隐私、窗口顺序、负坐标与物理几何；未运行无关全量回归。Windows x64 all-targets 严格 Clippy 通过，包含 MSAA/VARIANT 生命周期、类型/子 ID、不同 COM 包装的稳定身份及祖先裁剪测试，以及未另存预览不再要求恢复确认、活跃标注及 revision 保护测试；这些原生桌面测试只编译，未在 Windows 执行。
- Browser plugin not available，复用现有 Playwright / Linux ARM64 Chromium、mock Tauri element IPC。100% 和 125% DPR、负桌面坐标下高亮与实际提交矩形一致；同一按钮内 25 次短时连续指针事件新增识别 IPC 为 0，160 ms 刷新后仍保持所选父级；验证父级/滚轮、Enter/单击、Alt/Esc、自由拖选、慢供应方单请求及旧位置隔离、失败窗口回退与不支持平台。页面标题 Pinora、内容非空、无框架错误层/控制台错误；截图已检查。
- 退出未保存门禁与暂存失败弹窗已删除，自动复制失败只记日志并允许完成，暂存失败不再阻止标注提交或替换原图。保留活跃标注替换确认、revision/图片身份/代际/PNG/内存校验、显式输出错误及文件删除确认；默认完成复制及 OCR 文字优先语义沿用原实现。

本地审查发现 COM 包装地址不能代替稳定 MSAA 身份，已补充 IAccIdentity 校验及 Windows COM mock 回归（复用已锁定 windows-core，仅为测试显式声明，未新增解析包）。自查同时修复无限期缓存面板导致无法发现内层按钮的问题，移动后 160 ms 重查并保持同一控件的父级选择。

证据由维护者私下保留。未运行 Actions、未改版本或发布安装包。Windows 实际命中、混合 DPI/多屏、连续鼠标流畅度、磁盘失败/剪贴板占用及系统退出仍需设备复测；不支持 MSAA 快速命中的供应方会降级到窗口。

## Windows UI 元素自动选框（2026-11-16）

方案见 [SPEC](specs/ui-element-selection.md)，原生复测步骤见[开发指南](development.md#windows-ui-元素自动选框)。Windows 已接入有界 UIA 矩形查询；后端冻结窗口身份和物理边界，只允许当前就绪选区查询，拒绝旧/已完成会话及桌面间隙，原生描述不序列化。前端停留识别、滚轮/1/2 父子级切换、按下固定候选、Alt 和自由拖选复用现有截图流程。macOS 保持窗口识别，不启用元素查询。

- `bun run test src/SelectionOverlay.test.ts src/SelectionWindow.test.ts`：29 项通过，覆盖候选与父级/端点、Ctrl 组合键不误切换、Enter/单击提交、按下固定候选、慢查询单请求在途、位置/Alt/拖选/锁定/取消/卸载/换会话后的迟到结果，以及原有框选/多屏/键盘与就绪流程。
- `cargo test -p pinora-core --locked --offline selection::`：9 项通过，覆盖就绪/完成/旧会话、最前方目标、实际显示器间隙与极端坐标拒绝、原生标识不序列化、负坐标矩形裁剪及既有选区生命周期。core all-targets 严格 Clippy 通过。
- Windows x64 `cargo xwin clippy -p pinora --locked --offline --target x86_64-pc-windows-msvc --all-targets -- -D warnings` 通过，编译 UIA/COM API、单 worker 和最小 IPC 权限。未执行 Windows 二进制或 UIA 查询。TypeScript、ESLint、格式、diff 与前端生产构建分别保留日志。
- Browser plugin not available，复用现有 Playwright/Chromium（Linux ARM64），访问监听 IPv4/IPv6 的开发预览，模拟 Tauri/UIA。800×600 CSS / 125% DPR 与 1000×750 / 100% DPR、桌面原点 -200/-100：按钮→面板→窗口高亮物理矩形精确匹配；滚轮端点、按键、单击/Enter 的提交范围一致；拖动不吸附；Alt/Esc、慢响应串行和最新光标恢复、失败回退及无能力平台不调用元素 IPC 均通过。

浏览器页面标题 Pinora、选区内容非空、无 Vite 错误层、控制台/页面错误为空；已查看按钮/父级截图确认选区内原亮度、框外暗层和底部层级状态，保留自由拖选与回退截图。截图中的示例应用为测试夹具，不是 Windows 实测界面；浏览器记录的 IPC 延迟不能作为 UIA 设备性能证据。

推送前本地审查发现并修复 UIA 遍历错误被当成列表结束的问题。固定版本 windows-rs 将成功空接口包装为 `Error::empty()`（HRESULT S_OK），现只把成功空结果当作正常结束，其他 HRESULT 向上传播并丢弃整轮候选。回归覆盖成功空结果、E_FAIL、元素失效和 UIA 超时；该原生测试纳入 Windows all-targets 编译，未在 Linux 执行 Windows 测试。

证据由维护者私下保留。本轮未运行 Actions、未打包或发布、未执行 Windows/macOS 真机验收；浏览器无法验证原生供应方、权限、遮罩下元素查找、浏览器真实辅助功能树、混合 DPI 或无响应供应方。具体识别覆盖率和性能仍须 SPEC 中的 Windows 定点验收。

## 快捷键占用提示与触发诊断（2026-11-16）

范围与 Windows 复测步骤见[开发指南](development.md#快捷键占用与触发排查)。复用现有系统注册及保存事务；错误增加具体按键、已知占用分类、原始系统原因和重试指引。状态显示已保存按键的“已注册”，不再承诺实际收到按键；日志增加 Pinora 热键注册/注销与事件阶段，不记录按键配置或普通键盘输入。无抢占、优先级、后台扫描、依赖或权限变更。

- `bun run test src/App.test.ts src/ShortcutInput.test.ts`：36 项通过，包括 F1/F3 冲突解除后保存重试、错误清除、已保存状态与未保存草稿区分，以及现有冲突/录制流程。
- `cargo test -p pinora-core --locked --offline shortcut::`：9 项通过，包括冲突保留旧键及原设置重试、第二键失败清理、交换按键、保存/回滚失败及去重。
- TypeScript、ESLint、变更文件 Prettier、Rust fmt 与 diff 空白检查通过。Windows x64 `cargo xwin clippy -p pinora --locked --offline --target x86_64-pc-windows-msvc --all-targets -- -D warnings` 通过，包含原生错误分类测试的编译，但不执行 Windows 测试。Cargo 共享缓存 last-use 数据库出现一次锁警告，检查以退出码 0 完成。

证据由维护者私下保留。未运行 Actions、未打包/发布，未做 Windows/macOS 真机注册冲突或特定软件拦截复现；不据此判定用户设备的唯一根因。既有 API 无法可靠列出占用应用，也不能完整检测软件内部快捷键或输入钩子。

## v0.4.2 原生 WebView 边界校验（2026-11-13）

范围见 [SPEC](specs/viewport-native-bounds-v042.md)。用户补交截图及跨版本日志后，按 v0.4.1 / pid=24912 分组，确认四次失败的 CSS viewport 反推物理宽或高均比 HWND 大 1.5 像素；图片显示本身准确。v0.4.1 仅以一次 CSS 取整推导容差，没有解决该设备问题。

Windows prepare 现在设置并精确读取原生 WebView client bounds，显示前后仍检查 HWND 和 WebView；复用已有有界轮询和物理几何匹配。前端去掉 `innerWidth/innerHeight × DPR` 的窗口比较，保留解码、DPR/图片物理尺寸、代际、焦点和失败恢复。实际原生视图的偏移或一像素尺寸错误不获豁免。

前端 ImageWindow 定点 55 项、公共 selection 几何 6 项通过；包括四组日志尺寸、真实图片缩放不符、原生 prepare 拒绝、旧图片隔离与现有操作栏流程。Windows x64 all-targets 严格 Clippy 通过。TypeScript、ESLint、Prettier 与前端生产构建分别记录证据。

Browser plugin not available；使用现有 Playwright / Linux ARM64 Chromium、mock IPC，320×250 CSS viewport、125% DPR、原生合同 400×311、原图 399×88。v0.4.1 在约 2008 ms 后复现同一比例错误；修复版在约 23 ms 返回 ready，图片显示矩形逐值等于设备记录，参数菜单可操作。模拟原生视图 400×310 时仍显示原生边界错误并保留图片。页面标题 Pinora、内容非空、无框架错误层或应用控制台错误。该时间只描述模拟 IPC，不能作为 Windows 实测提速。

证据由维护者私下保留，正式包与交付审查、合并、NSIS/PE、下载回读 SHA-256 证据保存至本轮 artifacts。未运行 Actions；未做 Windows/macOS 真机 DPI、安装或截图验收，不将交叉编译和浏览器模拟当作设备通过。

## v0.4.1 截图稳定性与操作栏修复（2026-11-13）

范围见 [SPEC](specs/editor-reliability-v041.md)，设备复测见 [开发指南](development.md#v041-稳定性与操作栏复测)。用户补充“下拉框”实际为 OCR 面板滚动条，验证包含点击复制后新增反馈的完整状态。

- 用户日志为 v0.4.0、125% DPI，13 轮中 6 轮 viewport.prepare → shown 为 2013–2022 ms，其余为 9–12 ms。六个超时均至少有一边原生尺寸除以 1.25 的小数部分为 0.8，符合旧容差临界舍入问题；旧日志没有 CSS 几何，不能确认设备唯一根因。现保留原图与图片物理尺寸、代际及原生 bounds 检查，只给整数 CSS viewport 单独的有限量化容差，并在失败时记录数值几何。
- 前端覆盖浮点 DPR 临界值、125%/150%/175%/250% 的整数 viewport、真实失配拒绝、OCR 复制与完成时保留文字、复制失败恢复、参数互斥、删除/撤销/重做和输入/IME 隔离、透明度上下限及原缩放。最终前端 10 个测试文件 / 135 项全量通过。
- 公共 Rust 96 项测试、fmt 和严格 all-targets Clippy 通过；包含文件名时间字段的路径拒绝与两种格式，以及相接面板的几何回归。Windows x64 all-targets Clippy 通过，仅编译桌面与测试代码，不执行 Windows 测试。
- Browser plugin not available；使用现有 Playwright/ARM64 Chromium、mock Tauri IPC。横向与纵向栏实际交互验证文字框大小/透明度、删除后撤销、完整原尺寸输出、时间戳保存名、形状/模糊图标、OCR 复制后无外层滚动条、贴图设置/透明度提示与面板互斥；另验证 150%/175%/250% 奇数物理窗口。页面标题 Pinora、内容非空、无框架错误层或应用控制台错误。二级输入框确认为 26 CSS px，与一级按钮一致。本地审查复现长 OCR/剪贴板错误裁掉底部按钮后，错误文本改为内部限高可滚动，保留按钮行空间；复测覆盖面板恰好贴着窗口底边的复制成功和长错误恢复。后续审查复现底边工具栏的 hover 提示被裁剪，按面板朝向恢复向窗口内侧显示并验证提示矩形位于 viewport 内。
- TypeScript、ESLint、Prettier、生产构建通过。安装器采用 Tauri CLI v2.12.4 原模板，除署名外仅增加同版/新版 NSIS 跳过维护页及其无控件返回的两处判断，保留原安装路径恢复、运行中应用检查、MSI 迁移及降级行为。预合并 NSIS 构建与归档、提取 EXE 字节比对和 AMD64/GUI PE 检查通过，正式发布会从合并结果再次构建并保留证据。

任务证据由维护者私下保留；发布安装包及最终源提交、SHA-256、NSIS/PE 与 GitHub 下载回读证据另保存在本轮 artifacts 目录并随 Release 提供校验文件。未运行 Actions；未做 Windows/macOS 真机截图、系统 OCR、剪贴板、升级/安装验收，也未构建 macOS 应用。Windows 包为 Linux ARM64 交叉编译，未签名。

## v0.4.0 基础功能补齐（2026-11-13）

范围见 [SPEC](specs/feature-completion-v040.md) 与 [功能总表](specs/README.md)。前端 122 项、Rust core 95 项测试通过，覆盖直线选取/绘制、透明像素模糊、窗口识别/Alt/自由框选、OCR 复制/失败重试/晚结果丢弃，以及边缘吸附几何、展开贴图的实际图片边界和 macOS 混合缩放的全局逻辑坐标。TypeScript、ESLint、格式和生产构建分别执行并记录交付证据。

Windows x64 release all-targets 严格 Clippy 通过。Linux ARM64 不能完成整个 macOS 应用检查（既有 objc2 exception helper 需要 Apple 编译工具/SDK）；单独构建相同依赖版本的验证 crate，对新增 Vision OCR、CG 鼠标查询、一次性 CoreGraphics 窗口枚举和 core 执行 aarch64-apple-darwin cargo check 通过。这是 Rust 类型检查，不是 macOS 应用构建、链接或运行证据。

本地审查另外复现并修复空白/Alt 点击后的残留起点、展开贴图透明留白被当作吸附边缘，以及 macOS 混合缩放窗口没有统一全局坐标的问题；对应回归已加入。后续审查修复贴图 OCR/文字复制失败时错误层遮挡恢复控件的问题，错误改为面板内展示；Windows 拖动结束读取系统交换主键设置。macOS 改为一次读取 CoreGraphics 窗口信息，直接解析常规应用窗口边界，避免逐属性重枚举拖慢截图；校验非整数/非法窗口边界。

Browser plugin not available；沿用 Playwright/ARM64 Chromium 与 mock IPC，验证横/竖栏的直线+模糊原尺寸导出、OCR 结果编辑/复制和主控件无遮挡、透明度仅影响图片、吸附开关 IPC，以及窗口边界 Enter 确认。已检查页面身份、框架错误层、控制台、截图。mock OCR 不证明系统识别效果，mock 吸附仅验证开关接线；原生枚举/拖动/识别仍需设备验证。

证据由维护者私下保留，审查、合并、最终源码打包、下载回读另绑定相应提交记录。不运行 Actions，未做 Windows/macOS 真机验收。

## v0.3.2 贴图、背景蒙版与紧凑操作栏（2026-11-13）

范围见 [SPEC](specs/pin-rendering-toolbar-v032.md)，真机步骤见 [开发指南](development.md#v032-贴图与紧凑操作栏复测)。本轮修复收起贴图缺少物理布局、默认格式未参与保存，并恢复空白双击关闭；操作栏增加四向横/竖布局，缩放比例居中短暂显示，结果背景保留到完成或贴图等生命周期出口。

- 前端 9 文件 / **112 项测试**通过；新增真实未完成缩放 Promise 的提示计时、100% 显示、原生 resize/DPI 不常驻、展开/收起及反向滚轮抵消后不残留提示、同一贴图展开/收起的物理布局、按钮双击不误关、单保存命令不再固定格式和竖栏回归。TypeScript、ESLint、Prettier 和生产构建分别执行并记录。
- 公共 Rust **90 项测试**与严格 Clippy 通过；四向/覆盖回退验证负坐标、图片原位原尺寸、工作区约束及参数区域，包含窄高 DPI 下参数与主栏不重叠及跨 DPI 前端约束。临时主窗口置顶状态覆盖保留原值、设置期间更新恢复值和失焦恢复。Windows x64 release all-targets Clippy 通过，包含本轮 native IPC 与测试代码编译，不执行 Windows 测试。
- Browser plugin not available；使用既有 Playwright/ARM64 Chromium、模拟 IPC。125% 和 150% DPR 的 201×101 源图在初始、右键展开、收起三种状态均通过内部像素逐 RGBA 对照；覆盖单像素条纹、小字和半透明红色。默认显示保留原尺寸位图，合成器按 DPR 映射，避免先用 CSS 小数尺寸重新采样；PNG 和导出不变。
- **350% DPR 证据仍有限**：默认与收起态内部像素对照通过，展开态仍观测到软件 Chromium 采样差异；几何、图片身份、缩放提示和双击流程通过，但不能据此宣称高 DPI 全场景画质已验收，Windows WebView2/DWM 需按指南复测。浏览器 viewport 只能配置整数 CSS 尺寸，保留该模拟限制。
- 浏览器另验证横/竖工具栏、原位文字、提交原尺寸 PNG、单保存按钮、JPG 设置持久化、居中比例及自动隐藏、锁定后的整屏暗层。页面身份、非空、无框架错误层和控制台错误检查通过。mock 保存只证明格式参数/设置接线，不证明原生文件对话框或磁盘编码；编码测试由 core 覆盖。
- 证据由维护者私下保留。本地 review、自动审查/未触发、rebase 合并、最终源码 NSIS/PE/提取程序及 GitHub 下载回读另绑定交付记录。

原生层级审查补充：保留置顶背景时，主窗口激活会临时升到遮罩上方，确保替换确认/设置可达；失焦恢复此前置顶值，设置变更更新恢复目标。原生模态窗口/附属 sheet 存在时保留临时层级，避免目录选择器失焦后被遮住；状态测试覆盖对话框期间不恢复。Windows 读取已禁用的 owner 和可见 owned popup，macOS 查询公开 attachedSheet API（此分支未编译/真机验证）。置顶应用与焦点处理在主线程串行，焦点回调不等待设置锁；启动初始化保留原有直接应用路径。Windows 原生确认框堆叠、取消及重复快捷键仍须真机复测。

本轮不运行 Actions。未进行 Windows/macOS 真机截图、剪贴板、焦点、安装/升级验收；交叉编译和浏览器结果不能替代这些边界。

## v0.3.1 截图与贴图统一编辑（2026-11-12）

范围见 [SPEC](specs/capture-editor-unification.md)，设备验收见[开发指南](development.md#v031-截图与贴图统一编辑复测)。三个并行子任务分别完成选区/几何、标注与设置；主流程集成透明窗口握手、贴图编辑文档、统一操作栏和原生输出。

- 前端9个测试文件共 **107项**通过，覆盖原位文字、移动/双击编辑、有界撤销重做、授权失败不修改对象、Portal按钮指针不冒泡、贴图收起工具栏后的直接对象交互、旧代/并发/输出失败保护、右键展开不重复ready及完成设置迁移。TypeScript、ESLint、Prettier、生产构建通过。
- 公共Rust **85项**测试及Clippy通过，新增文档参数/坐标/数量/内存限制、旧设置默认与持久化，以及各DPI/超屏大图默认原物理像素回归。Windows x64 release `cargo xwin clippy -p pinora --locked --target x86_64-pc-windows-msvc --all-targets --release -- -D warnings` 通过；包含native命令、权限与测试代码编译，不执行Windows测试。
- Browser plugin not available；复用Playwright/ARM64 Chromium及模拟IPC，在800×600、125%DPR和设置880×620验证一级图标、二级参数、原位文字、拖移/双击、撤销重做、原尺寸1000×500 PNG、未标注像素RGBA一致、贴图文档恢复/右键同栏/收起不复制新窗、选区外暗层、完成复制开关保存。页面身份、非空、无框架错误层、控制台错误检查通过；截图与JSON保留在任务证据目录。

透明剪贴板贴图额外验证50%红色像素：开启标注前后显示RGBA保持一致，完整画布成功绘制后才隐藏下方源img，预算/绘制失败保留原图回退。

本地review另修复原位输入软换行与导出不一致，以及Retina奇数物理尺寸贴图展开工具栏被取整缩放；保留显式换行，在物理坐标中计算工具区后再转换浮点逻辑布局。

本地review复现并修复三项边界：绘制工具被已有对象命中抢占、文字确认/取消后键盘焦点丢失、按估算宽度夹取窄字位置导致纵向拖移横跳；增加重叠绘制、焦点和实测文本边界回归。

代码确认按钮/快捷键最终共用capture_region，区别是预检和主窗口恢复；未制造第二套捕获。结果显示问题定位为native窗口与WebView viewport/DPR握手时序风险，先显现透明DOM、重置zoom、回读物理边界，再校验CSS布局与解码源像素；未通过删除检查或延长超时掩盖错误。没有Windows用户日志证明唯一触发根因，仍须新包真机复测。

贴图保留无标注底图、受校验向量和完整渲染PNG，候选同图重开保留文档、换图/销毁释放关联；近期图片和磁盘输出仍是扁平图。右键工具区单独扩展不改变图片比例，收起后恢复image-only；展开时暂停滚轮缩放。未在PNG中写入蒙层、选框、输入框或工具提示。

本轮不运行GitHub CI，不具备Windows/macOS真机安装、截图、DPI、字体、系统剪贴板或升级验收。真实本地review、自动review/not_triggered、rebase合并、最终SHA交叉构建、NSIS/PE/提取exe和MicroBin管理员/匿名回读哈希单独留存交付证据，不以本记录的测试计划冒充完成。

## v0.3.0 画质、窗口交接、升级与标注（2026-11-12）

范围见 [SPEC](specs/capture-quality-annotations.md)，真机步骤见[开发指南](development.md#v030-画质标注与升级复测)。三项并行任务完成截图质量/交接、标注前端、安装/支持；主流程集成原生 PNG 提交、编辑保护和输出代次校验。

- 前端 App、ImageWindow、AnnotationEditor、annotation、SelectionOverlay/Window 共 **75项定点测试**通过，包含旧图与失败恢复、五类工具/历史、先提交后输出、begin失败禁用、隐藏解码握手、DPR连续变化及达到标注上限后拒绝新草稿仍可输出；未运行无关组件回归。
- 公共 Rust annotation **2项**、window **13项**通过：PNG完整解码、尺寸/预算拒绝与失败原图不变，以及整数像素布局、原位/跨屏/焦点/恢复。diagnostics 原文件独立编译 **3项**通过。Windows单实例kernel用例只在交叉Clippy中编译，没有执行。
- Windows x64 release Clippy（all-targets、locked、warnings denied）、TypeScript、ESLint和前端生产构建通过。系统SDK features仅为已有windows crate启用Threading/Security，无新增依赖。
- Browser plugin not available；复用 Playwright/ARM64 Chromium 与模拟IPC，880×620/640×480验证版本0.3.0、日志成功/失败、五类标注及自定义参数、撤销重做、输出前提交、失败保留、快捷键贴图；100%及模拟125%布局尺寸匹配。两组导出分别750×375与540×270，未标注角落1800像素/组逐RGBA一致；修改区域有实际像素变化。页面身份、非空、无错误覆盖层与控制台、主页面无横向溢出检查通过，截图及完整JSON保存在任务证据目录。

新用户日志仍为v0.2.3：14轮，暖态external6轮299.333ms、button7轮345.429ms；CreateForMonitor双屏累计约116.5/133.4ms，native bounds查询不足0.1ms、排队约36.4/39.1ms，没有重试sleep。这些是改动前数据，不是v0.3.0提速验收。本轮最后一次延迟改动只批量处理Windows显示/聚焦/前后边界，不加WGC item缓存或常驻session。

确定修复两处版本硬编码，以及提交后蒙布镂空消失造成的亮度突变；DPI尺寸变化导致结果比例不一致具有Tao源码机制依据，Windows用户具体触发仍待真机复测。既有NSIS已经恢复旧目录并处理目标进程，未证实旧包二进制未覆盖；本轮新增单实例、显式同scope与精确快捷方式修复，旧版另一目录副本不受新mutex控制。

本轮没有运行GitHub CI、Windows/macOS原生安装/捕获/显示/字体/升级验收。完整交叉构建、NSIS/PE与提取exe、管理员及匿名下载字节、审查/合并/清理证据单独绑定最终合并源码，不以浏览器或交叉编译替代真机结论。

## v0.2.3 Windows 选区查询与截图分段复测（2026-11-12）

范围见 [SPEC](specs/capture-startup-v023.md)，操作见[复测指南](development.md#v023-共同路径与入口复测)。Windows 每轮边界验证将位置、尺寸查询合并到同一主线程回调；显示前后完整边界、焦点、session、旧图及错误恢复保护均保留。新日志细分 WGC 准备和原生窗口查询/排队/重试，未缓存 item 或改变入口行为。

- App 与 SelectionWindow 的 31 项定点 Vitest、TypeScript（生产构建包含）、ESLint、生产构建通过；没有前端行为改动，未扩大到无关组件回归。
- 直接用 Rust 1.93 编译生产 selection_poll.rs 的 4 项测试通过，覆盖无等待成功、边界重试、查询失败和超时；已有 device_cache 的 4 项复用/失效恢复测试通过；公共 selection 的 5 项 session、焦点、几何和清理保护测试通过。
- Windows x64 release target Clippy（all-targets、locked、warnings denied）通过，包含 Tauri 回调路径和测试代码编译；不表示 Windows 执行。
- Python 日志分析器按启动进程/版本/capture_id 分组，3 项自检覆盖双屏配对、unknown 来源、缺失片段、失败后成功重建排除及 PID 复用；用户原始 14 轮日志解析通过。v0.2.2 暖态 button 354.333 ms、external 309 ms；这仍是旧版数据，不能当作本轮提速证据。

本轮不运行 GitHub CI，不进行 Windows/macOS 真机验收；真实按钮差异根因和优化收益待用户交替复测。原像素、无损输出与混合 DPI 等原生行为仍须真机确认。安装包交叉构建、NSIS/PE/字节校验、本地与自动审查、合并及上传回读记录独立保留在任务交付证据中，不借旧版构建证明当前源码。

## v0.2.2 按钮入口反馈与预检查计时（2026-11-12）

范围见 [SPEC](specs/button-capture-entry.md)，复测见[开发指南](development.md#v022-按钮与快捷键交替复测)。用户 v0.2.1 日志确认设备缓存与结果预热生效；后六轮选区就绪平均约 320 ms，仍不能直接测量按钮点击前半段。

- App 24 项定点测试、TypeScript、ESLint、生产构建通过。新增用未完成的预检查 Promise 验证即时 busy、防重复与冲突动作，覆盖检查失败/重试、确认等待不计入 preflightMs；原有旧图保护、外部入口与设置回归保留。
- Windows x64 `cargo xwin clippy -p pinora --locked --release --target x86_64-pc-windows-msvc --all-targets -- -D warnings` 通过，包含新增入口标签测试代码编译，不代表在 Windows 执行测试。来源枚举和耗时参数可选，不新增 IPC 或权限，不改 revision/近期图片完整性授权。
- Browser plugin not available，使用既有 Playwright / ARM64 Chromium 与模拟 IPC，880×620、640×480 验证慢预检查下立即忙碌和禁用、检查完成到截图阶段持续 busy、错误恢复、取消旧图替换、外部来源与跳过冗余前端检查。页面身份、非空内容、错误层、控制台及溢出检查通过，截图仅显示合成状态。
- 证据由维护者私下保留。原始用户日志、测试/浏览器/交叉检查与审查记录保留；合并后安装包绑定源码、PE/NSIS/负载和下载哈希结果另记交付报告。
- 本轮不触发 Actions；Windows 实际按钮端到端延迟、焦点/锁屏恢复及 macOS 真机仍待验收，macOS 未编译。本轮未进一步优化共有 WGC 捕获项创建，也未将忙碌提示修复宣称为已测得的截图提速。

## v0.2.1 截图设备复用与结果窗口预热（2026-11-11）

范围见 [SPEC](specs/capture-device-reuse.md)，设备复测见[开发指南](development.md#v021-与-v020-对比)。用户 v0.2.0 六轮日志确认后五轮选区就绪平均约 423 ms，原生捕获约 291 ms；这不是本轮优化后的性能。

- Windows 仅缓存串行使用的 `ID3D11Device`，每轮检测设备健康，失效或捕获失败清除缓存；WinRT 包装保留在当前线程，新 session/帧池维持请求时获取新帧。没有手工添加 Send/Sync 或改变捕获预算、布局/session 校验。
- 独立 Rust 缓存策略 4 项、日志 2 项、core `capture::` 定点 8 项通过；窗口与选区前端定点 27 项、TypeScript、ESLint、生产构建通过。Windows x64 `cargo xwin clippy -p pinora --locked --release --target x86_64-pc-windows-msvc --all-targets -- -D warnings` 通过，含 Windows 测试代码编译，不含原生执行。
- Browser plugin not available，复用既有 Playwright/ARM64 Chromium 与模拟 IPC。880×620、640×480 验证隐藏编辑页空闲不报告 ready，收到真实截图后解码/ready/复制正常；640×360 验证选区初始化、整数 decodeMs/viewportMs 和拖动松开提交。页面身份、非空内容、框架错误层、控制台及无横向溢出检查通过。
- 隐藏结果窗口预热不持 capture gate、不变更图片代次或 pending/watchdog；与真实建窗使用同一创建锁，仅 generation=0 且没有预览时返回空闲。真实截图错误仍沿原有失败恢复。
- 首轮本地审查发现结果准备日志误用截图 revision，清除/重开预览后会与 editor generation 分叉；已将日志移至共享 prepare_editor，统一使用其实际窗口代次，并重新检查所有调用。
- 日志补充构建版本、WGC 各阶段、选区解码/尺寸等待/显示/焦点、结果准备与显示编号。基线日志、测试/构建/审查证据及合并后安装包交付报告由维护者私下保留。
- 本轮不运行 GitHub Actions。Windows 实际提速、预热焦点行为、锁屏/显卡失效恢复、显示器变化和 macOS 真机仍未验收；macOS 未编译。合并后使用合并提交构建 Windows x64 未签名 NSIS，PE/归档/内嵌程序和下载哈希的实际结果另记交付证据。

## v0.2.0 贴图、菜单与截图计时（2026-11-11）

范围见 [SPEC](specs/desktop-polish-v0.2.0.md)。贴图按动画帧合并滚轮输入，Windows 使用单次原生位置/尺寸更新，缩放后显示实际图片像素比例；菜单设置与恢复按钮同行。截图日志加入关联编号和阶段耗时，删除一次重复的完整显示器属性读取，保留布局/session 校验。Actions 仅 `workflow_dispatch`，且须用户明确授权才执行；本轮不运行 CI。

- Bun 1.4.3：7 文件 / 65 项前端测试、类型检查、ESLint、Prettier、生产构建通过。Rust 1.93.0：core 78 项、严格 Clippy、fmt 通过；日志独立测试 2 项通过，覆盖同轮计时关联及运行中轮转。
- Windows x64 `cargo xwin clippy -p pinora --locked --release --target x86_64-pc-windows-msvc --all-targets -- -D warnings` 通过，包含测试代码编译；没有执行 Windows 测试。新增缩放覆盖负坐标、拖动后往返中心稳定、帧内/等待原生返回时合并及实际百分比显示。
- Browser plugin not available，使用既有 Playwright / Linux ARM64 Chromium 与模拟 IPC，在 880×620、640×480 和贴图 640×360 验证所有导航页、输出恢复/保存、快捷键录制/恢复/保存、111%→100% 缩放与高频合并、右键和 Esc。页面身份、非空内容、错误层、控制台、同排恢复按钮及无横向溢出检查通过；截图是合成画面。
- 首轮本地 Codex 审查发现跨 DPI 移动后百分比可能过期，已订阅原生尺寸与缩放变化事件刷新比例，并补充事件和清理回归；修复后重新审查当前 HEAD。
- 维护者保留的验证证据包括测试/交叉检查/浏览器日志和截图。安装包在合并后基于合并提交另行构建；其源身份、PE/NSIS/内嵌负载、校验和、发布与 MicroBin 回读结果分别写入该目录的交付证据。
- Windows/macOS 真机缩放平滑度、混合 DPI、实际截图启动耗时及安装运行仍待验收；macOS 未编译。WGC/D3D 每轮初始化是否为瓶颈需按[日志指南](development.md#截图启动耗时定位)复测，不能据代码精简或交叉编译宣称端到端提速。

## 区域截图交互迭代（2026-11-11）

对应 [本轮 SPEC](specs/region-capture-interaction.md)。本地 Linux ARM64 VPS，使用仓库固定 Bun/Rust 工具链；未运行 Actions 或安装包构建。

- 前端 7 个测试文件共 50 项通过（`bun run test --maxWorkers=2`）；快捷键按键列表最终补入 PrintScreen 后，又定点运行 6 项快捷键测试通过。覆盖录制/取消/失焦、已绑定系统键回传和去重、手动选择、统一区域入口、预览保护、蒙版与反向/键盘选择、浮动结果布局及输出失败恢复。
- `bun run typecheck`、`bun run lint`、`bun run format:check`、`bun run build --outDir <远程任务目录>/dist-final`、`cargo fmt --all -- --check`、`git diff --check` 通过。构建、截图、浏览器脚本和日志均保存在远程挂载存储。
- `cargo test -p pinora-core --locked` 67 项通过；`cargo clippy -p pinora-core --locked --all-targets -- -D warnings` 通过。新窗口几何测试涵盖原位图片、小选区、负坐标、跨屏、缩放和工具栏上下/覆盖回退。
- 复用既有 SDK 和工具链执行 `cargo xwin clippy -p pinora --locked --release --target x86_64-pc-windows-msvc --all-targets -- -D warnings` 通过。此项编译全部 Windows target（含测试代码），不等于在 Windows 执行测试或启动应用；未编译 macOS target。
- Browser plugin not available，复用现有 Playwright/Chromium。1280×800、880×620、640×520 和 660×532 下检查页面身份、非空内容、框架错误层、控制台、截图和交互均通过。模拟 IPC 验证录制 Control+Shift+F1、系统截获键回传、选择 F3、保存、拖动确认坐标、图标悬停/键盘提示与复制反馈；截图像素确认选区内保持原色、选区外约 60% 原亮度，以及结果窗口透明留白。没有应用控制台错误。模拟结果不证明原生窗口或全局按键已在设备生效。
- 维护者保留的验证证据包括 UI 截图、浏览器回放脚本与测试/编译/构建日志。界面截图使用合成测试画面，不含用户屏幕内容。
- Windows/macOS 真机原位显示、混合 DPI、系统快捷键注册/拦截、边缘工具栏、透明合成及剪贴板仍待验收；自动窗口边界识别未实现，保留为后续迭代。

本文件记录执行证据，不能以工作流配置替代工作流运行或真实设备验收。

## 默认设置、近期图片清理与截图蒙版（2026-11-11）

范围见 [SPEC](specs/capture-settings-and-cleanup.md)。设置默认值由后端返回；暂存单张/全部清理复用托管文件校验及清理日志；截图直接捕获可见桌面，选区蒙版保留到成功输出或关闭。边框配置兼容旧 v1 文件且只影响界面。

- TypeScript、ESLint、Prettier、前端生产构建、Rust fmt、core `clippy --all-targets -D warnings` 与 Windows x64 `cargo xwin clippy -p pinora --locked --release --target x86_64-pc-windows-msvc --all-targets -- -D warnings` 均通过；Windows 结果含桌面测试代码编译，不含原生执行。
- 前端 7 个文件 / 55 项测试通过；core 定点配置 11 项、近期图片 22 项通过。覆盖旧配置及边框校验、单张/全部清理与外来文件保护、字段/页面恢复默认、清理/迁移调用、提交后蒙版锁定及显示边框。
- 另在唯一 `/tmp/pinora-cleanup.*` 目录执行 1 项定点测试，强制断言清理无警告，并确认 PNG 实际删除、外来文件保留且重启后索引为空。此例需要本地文件系统的无覆盖隔离语义，NFS 上若无法安全清理会保留文件并报告警告；该本地目录已清理，构建输出和日志仍在远程存储。
- Playwright / Linux ARM64 Chromium 使用 IPC 替身，通过 880 × 620、640 × 480、1280 × 800、660 × 532、640 × 360 的默认设置、边框保存、历史清理与取消、选区边框像素、提交后保留蒙版/锁定、操作栏边框与原位尺寸、保存取消、复制反馈及贴图不带边框。页面身份、非空内容、无框架错误层和控制台检查通过；Browser plugin not available。浏览器不能证明原生截图、磁盘迁移、系统确认框、焦点或剪贴板行为。
- 首轮本地审查发现有效截图编号的读取/解码失败未释放蒙版；已增加显式失败参数，在代次校验后清理蒙版，并补充前端读取/解码失败回归。最终本地 Codex 审查另记录实际 HEAD、基线和结论。没有触发 hosted CI、创建 tag、生成/上传安装包；Windows/macOS 真机截图、焦点、透明窗口、混合 DPI、对话框取消与剪贴板仍待验收，macOS 未编译。
- 本轮单测、浏览器截图、静态检查、交叉编译和审查证据由维护者私下保留，与此前 PR #2 的测试或安装包证据分开。

## Windows 空白窗口挂起修复（2026-11-11）

用户设备事件记录出现 `Application Hang 1002` 和 `AppHangB1`。源码确认启动锁顺序存在死锁：快捷键初始化工作线程持有设置锁并等待主线程注册，主线程继续初始化近期图片时等待设置锁。现在在主线程完成快捷键初始化后再继续设置与近期图片初始化，避免这条循环等待。

新增 Windows 启动日志 `%LOCALAPPDATA%\uk.knowsky.pinora\logs\startup.log`，只记录阶段、时间和进程号，并保留一份轮转日志。CI 启动检查从仅判断窗口句柄改为同时要求窗口响应、事件循环就绪和 WebView 加载完成，按本轮进程号和启动时间过滤日志。日志追加与轮转的独立 Rust 测试通过；Windows 交叉检查和实际设备复测以本轮构建报告为准，不能把用户设备故障已恢复写为已验证。

## 截图交互与近期图片迭代（2026-11-10）

代码检查对象为 `3e1abbae8126591394b70dafbeb8e93fb98bdbb8`；范围见 [SPEC](specs/capture-workflow-recent-images.md)。Windows 打包流程另收录为[项目技能](../.agents/skills/pinora-windows-package/SKILL.md)，并通过技能结构校验。

- 前端类型检查、ESLint、Prettier、44 项测试及生产构建通过。Linux ARM64 的 Playwright / Chromium 使用 IPC 替身，在 880 × 620 和 640 × 480 覆盖近期图片列表、缩略图、数量和目录、打开与清除前确认；无页面错误或横向溢出。截图和报告由维护者私下保留。这些结果不能证明原生截图或剪贴板操作。
- 公共 core 的 66 项测试、Rust 格式检查及严格 Clippy 通过，覆盖容量淘汰、重启恢复、目录迁移、配置并发、损坏文件与符号链接保护。另在本地 ext4 临时目录执行跨进程迁移测试，确认旧图实际清理后旧配置仍不能覆盖新目录；该临时目录已清理。远程 NFS 不支持所需的无覆盖原子隔离时，旧文件保留并提示。
- 独立 Linux 测试使用锁定的真实 `global-hotkey 0.8.0` 解析器和逐字核对的桌面快捷键逻辑，3 项通过：`F1`/`F2`、等价按键冲突、Windows 新旧 `F12` 配置及非 Windows 分支。该测试不等于运行桌面 crate 测试或完成系统注册。
- Linux ARM64 使用已固定的 xwin/Windows SDK 交叉检查 Windows x64：core 和桌面 crate 的 `--all-targets -D warnings` 均通过。桌面检查在独立检出执行，最终 63 个受版本控制的应用文件与上述提交逐字节一致。已有桌面逻辑提取测试覆盖窗口代次、归档和缩略图并发，但它们不是原生 Tauri 测试。
- **待验收**：Windows/macOS 真机的功能键注册及触发、窗口过渡、真实剪贴板、截图像素、多屏混合 DPI、目录选择/迁移和重启恢复；当前环境没有 macOS SDK，未编译本轮 macOS 目标。未推送或触发新的原生 CI，也未重新生成或上传安装包。此前的安装包不含本轮功能。

## Bun 工具链迁移（2026-11-10）

- 开发工具链固定为 Bun 1.4.3，移除项目 Node/pnpm 版本要求、`.node-version`、`.npmrc` 与 `pnpm-lock.yaml`；Tauri 构建前命令、CI 和当前开发文档统一使用 Bun。`bunfig.toml` 强制脚本及子进程使用 Bun runtime，保留现有 Vite/Vitest 和仅供类型检查的 `@types/node`。
- 从旧锁文件转换为 `bun.lock`，自检逐项核对全部 283 个依赖的版本与完整性哈希，直接依赖版本不变。Windows x64、macOS ARM/Intel 的 Tauri CLI、esbuild 和 Rollup 原生可选依赖均保留。
- 在远程 NFS 独立依赖目录完成首次冻结安装，当前平台安装 224 个包。随后仅向 PATH 提供 Bun、sh 和 env，不提供系统 Node/pnpm：再次冻结安装无变更，类型检查、ESLint、Prettier、6 个前端测试文件 / 30 项、Vite 生产构建及 Tauri CLI 2.12.4 启动检查均通过。安装目录与仓库的 Bun 锁文件逐字节一致，`bun pm untrusted` 为 0，未添加安装脚本信任例外。
- 同一环境下 Vite 开发服务器在 `::` 的 1420 端口启动，通过 IPv4、IPv6、TypeScript 模块转换和已配置域名 Host 检查；验证后关闭服务器。Rust 格式检查、core Clippy 与 40 项 core 测试通过；未修改 Rust 源码或 `Cargo.lock`。
- 依赖和包缓存保留在项目的 Bun 缓存，项目 `node_modules` 链接到本轮 Bun 安装目录；既有依赖目录、共享工具及未跟踪的 `.vfox/` 保留。自检脚本、工具日志及源码哈希由维护者私下保留。
- CI 已配置固定 Bun 版本，仍仅在版本 tag 或手动运行时触发；本轮未推送、触发 hosted CI 或验证 Windows/macOS 原生打包及真机截图。历史章节中的 pnpm 命令仅记录当时执行的验证。

## Phase 1 实施记录（2026-11-09）

- [整桌面提交 `6c52f73` 的 CI 42601848878](https://github.com/KnowSky404/Pinora/actions/runs/42601848878) 和 [区域选择提交 `3e13aff` 的 CI 42605258349](https://github.com/KnowSky404/Pinora/actions/runs/42605258349) 均通过 Linux 公共检查、Windows x64 和 macOS ARM/Intel 构建；Windows runner 执行了主窗口启动检查。后续代码必须以其自身提交的 CI 为准。
- [托盘与退出提交 `d5c142a` 的 CI 42607593809](https://github.com/KnowSky404/Pinora/actions/runs/42607593809) 也通过同一组检查；这不证明真实托盘、截图或退出确认行为。
- 当前 Linux ARM64 VPS 上的公共 Rust 测试、格式与 clippy 以及前端类型、lint、构建和交互测试用于验证状态机、几何、设置和错误分支。Windows Tauri 接口另做过交叉类型检查；它不能代替 Windows 原生 CI。macOS 完整 Tauri 交叉检查缺少 Apple SDK，使用原生 CI 验证编译。
- Browser 插件不可用，使用 Playwright/Chromium 验证浏览器模式和 IPC 替身：覆盖未保存替换、取消、错误恢复、跨屏键盘选择、托盘事件及设置界面。截图由维护者私下保留；替身不能证明原生截图、剪贴板、快捷键或托盘可用。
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
- 完整 CI 日志、运行与 artifact 元数据、安装包、校验清单和两个 UI 截图由维护者私下保留，不进入 Git。
- 后续收尾提交仅改文档和 `.gitignore`，不更改应用源码、依赖或打包配置，使用 `[skip ci]` 避免重复相同原生构建；编译证据明确绑定上述代码提交。
- Windows/macOS 安装、可运行窗口、截图、置顶和屏幕权限真实设备验收：**待执行**，见 [清单](risks-and-acceptance.md)。

| 安装包                       | 大小（字节） | SHA-256                                                            |
| ---------------------------- | ------------ | ------------------------------------------------------------------ |
| `Pinora_0.1.0_x64-setup.exe` | 2025184      | `9ec6e1d7db977d6d8d2fb17bb47a72d4ec14de561365ce3b9591b8378593ce69` |
| `Pinora_0.1.0_aarch64.dmg`   | 3036652      | `b4d55357d4da7f26647332c40ce903764887223492c3175c8312d9ef05825fdc` |
| `Pinora_0.1.0_x64.dmg`       | 3133378      | `1d6e928650a68e8f47aa992281a16b416c3e46a6cbe2d311ff96d5b5c7ddd028` |

## 2026-11-10 桌面体验迭代

范围见 [SPEC](specs/desktop-experience.md)。本提交接入左侧分页设置、工作区/DPI 固定窗口、截图与贴图两组快捷键、独立截图操作栏、剪贴板与截图多贴图。未改依赖或锁文件，未推送、运行新 CI、生成安装包或发布。

| 检查                       | 结果与边界                                                                                                                                                                                 |
| -------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| 前端                       | typecheck、lint、Prettier、生产构建通过；6 个测试文件 / 22 项通过                                                                                                                          |
| Rust 公共逻辑              | fmt、core clippy `--all-targets -D warnings`、40 项单测通过                                                                                                                                |
| Windows 桌面代码           | 复用现有 MSVC SDK / cargo-xwin，`cargo xwin clippy -p pinora --locked --target x86_64-pc-windows-msvc --all-targets -- -D warnings` 通过；包括桌面测试代码的编译，不含运行测试或链接安装包 |
| 渲染环境                   | Linux ARM64 Chromium / Playwright；Browser plugin not available；Vite 双栈 `::`:1420，本轮使用 IPC mock，未调用真实截图、剪贴板或文件对话框                                                |
| 页面身份 / 内容 / 框架错误 | 标题 Pinora，main/editor/pin 分流正确，内容非空，无 Vite error overlay                                                                                                                     |
| 控制台                     | 浏览器 QA 无应用警告或错误                                                                                                                                                                 |
| 布局                       | 880 × 620 截图/快捷键页无滚动；592 × 320 各页无横向溢出，必要纵向滚动可到达保存按钮；结果 760 × 532、贴图 640 × 360                                                                        |
| 交互                       | 快捷键草稿 → 输出页 → 返回 → 保存保留草稿；结果栏复制、保存取消/成功、贴图与关闭；纯图片贴图无工具栏，Esc/右键可关闭                                                                       |
| 未验收                     | Windows 原生运行、混合 DPI/真实跨屏、全局键注册和剪贴板粘贴、保存对话框/置顶/透明窗口；macOS 编译及设备行为                                                                                |

截图使用临时画布生成的测试图，无个人屏幕内容。截图、浏览器脚本、检查日志和提交关联证据由维护者私下保留。

工具链修复仅补充现有依赖目录中缺失的 jsdom 符号链接，指向此前已安装的锁定版本 29.1.1；没有升级或重装依赖。全局 pnpm 包装器失效时使用已安装的项目 pnpm 10.28.2 入口。浏览器远程 TMPDIR 超过 Unix socket 路径上限，因此仅 Chromium 的临时运行目录使用唯一 `/tmp/pinora-ux-browser.*`，运行结束后清理；配置缓存、构建和截图继续放远程存储。

结果窗关闭且托盘不可用时恢复主窗口；macOS 必须先隐藏整组窗口再进行进程级屏幕可见性检查。上述原生异常路径已检查源码并编译，仍需对应系统实测。Windows 图片窗口启用透明，macOS 本轮保留默认不透明底色，未启用私有 API。

## 2026-11-10 框选响应与自动确认

本轮将有效鼠标框选改为松开即提交，纯键盘仍以 Enter 确认；指针移动按绘制帧合并，松开/取消使用最后位置并清掉待绘回调。外部截图由后台提供 `requiresConfirmation`，只在替换未保存截图时显示主窗口，正常快捷键流程不再 show/focus 后马上 hide。PNG 切到锁定 png 0.18.1 的 Fast 无损压缩，保留现有编码/输出内存预算。

编码定点基准在 Linux ARM64 上以 release 构建，对 1920 × 1080 合成 UI 图和固定种子的噪声图分别运行 5 次，取编码耗时中位数；每次输出均解码并逐字节核对 RGBA：

| 合成样本     | 默认编码   | Fast 编码 | 默认 PNG 大小   | Fast PNG 大小   |
| ------------ | ---------- | --------- | --------------- | --------------- |
| UI 色块      | 23.907 ms  | 5.054 ms  | 12,594 bytes    | 46,834 bytes    |
| 固定种子噪声 | 377.406 ms | 44.625 ms | 7,144,720 bytes | 9,049,144 bytes |

这是纯编码算法在当前 Linux 主机上的比较，不是 Windows 快捷键到选区/工具栏的端到端延迟，也不证明已达到 Snipaste 响应速度。PNG 保持无损；更快的压缩会增加部分图片的文件大小。没有更换 WGC、跳过会话/布局校验、缓存旧截图或引入选区窗口池。

本轮公共检查通过：前端 6 个测试文件 / 30 项，core 40 项；typecheck、ESLint、Prettier、生产构建与 Rust 格式检查通过。最终提示层级修复后重跑了选区 6 项定点测试与浏览器验收。Windows MSVC target 的 `cargo xwin clippy -p pinora --locked --target x86_64-pc-windows-msvc --all-targets -- -D warnings` 通过；不代表 Windows 运行或焦点验收。

浏览器使用 Linux ARM64 Chromium / Playwright，Browser plugin not available，IPC 为 mock。1000 × 600、592 × 320、640 × 444 下的松开确认、反向/跨屏坐标、无效选区、键盘、取消、失败重试和结果栏复制均通过；页面身份、非空内容、无框架遮罩、控制台及截图检查通过。原有 IPC 失败提示会被固定遮罩遮住，本轮将提示移入可见帮助层；最终截图与遮挡检测确认可见。

本轮证据（含源文件哈希、编码基准、浏览器脚本/截图和构建日志）由维护者私下保留。安装包另以构建报告记录实际提交与下载回读校验；没有推送 GitHub、触发 hosted CI 或公开 Release。Windows 实机响应速度、WGC 冷启动、多屏混合 DPI 及原生焦点仍待设备验收。

## 2026-11-11 截图与贴图交互

实现见 [本轮 SPEC](specs/capture-polish.md)。主窗口移除截图预览并停止接收 capture_region 的完整 PNG，保留重新打开操作栏入口。近期图片右侧依次为打开所在目录、清空全部。贴图支持双击关闭、3 CSS px 拖动阈值、滚轮等比缩放及只有关闭项的原生右键菜单；缩放不修改 PNG。操作栏贴图与全局贴图键共用当前截图和实际窗口坐标，操作栏可见时优先处理当前截图，否则使用剪贴板。关闭操作栏原有默认复制及复制失败保留行为继续有效。

确定的性能改动是隐藏预热并复用选择 WebView2，避免每次截图销毁/新建；主窗口不再保存和渲染重复的图片数据。Windows 选择窗口关闭默认原生阴影，按客户端原点核验定位，避免无边框窗口的客户端内缩造成向右/下偏移。冻结背景按物理像素 / DPR 精确布局，展示前校验 WebView 视口与桌面尺寸，错配时失败重试，不拉伸截图。重用时清空前端图片和选区状态，过滤过期/重复会话事件，重置 WebView 缩放。操作栏隐藏后忽略晚到的就绪通知，避免关闭/贴图后重新弹出。背景内存预留在前端确认清除图片引用后归还；过期确认不影响新会话。清除确认超时时销毁原生窗口并等待对应销毁事件，避免高分辨率截图取消后持续占用预算。

本地公共 Rust 测试、core clippy、前端测试、类型检查、ESLint、Prettier、生产构建及 Rust 格式检查通过。Windows MSVC target 的 all-targets clippy 通过。Linux ARM64 Chromium / Playwright 使用 mock IPC 验证主菜单、近期按钮顺序与窄窗口布局、贴图滚轮/双击/拖动/右键调用、操作栏贴图参数和复制失败保留；Browser plugin not available。原生右键菜单、目录浏览器、全局快捷键与剪贴板未在此浏览器验证。

新增阶段日志使用现有 `%LOCALAPPDATA%\uk.knowsky.pinora\logs\startup.log`，仅记录时间戳/进程和阶段名，不记录截图内容：`capture.shortcut.received` → `capture.snapshot.begin` → `capture.wgc.start/device.ready/frame.ready/readback.end` → `capture.snapshot.end` → `capture.background.end` → `capture.overlay.requested/loaded/shown`。`capture.result.encoded` 包含用户完成框选后的输出编码阶段，不应计入快捷键至选区可交互的耗时。WGC 仍每次创建 device/session，本轮没有改采样、降分辨率、改有损格式或复用旧截图；不能以本地/交叉编译证明达到 Snipaste 延迟或已消除 Windows 实机偏移、混合 DPI 问题。

本地审查发现并修复了取消后预算滞留、跨 DPI 贴图二次缩放及缩放倍率过时、精细滚轮取整丢步及中心漂移。贴图先移动到目标屏幕再设置物理尺寸，缩放单独保存浮点倍率与中心；原生尺寸变化时重新校准倍率，拖动时平移缩放中心。小图带留白时按实际 contain 图片比例初始化缩放；显式“从剪贴板贴图”按钮始终读取剪贴板，只有快捷键优先当前截图。缩放错误独立显示，重试成功后消除，保留其他错误。公共测试覆盖连续微小滚轮输入、窄图、中心稳定、留白比例与 DPI 重校准，选择会话测试覆盖清理确认及旧确认隔离。

用户提供的目标环境为 Windows 11 专业版 26H2，双屏均 1920 × 1080、125% 缩放，未开启 HDR；这是用户报告配置，未在该设备执行原生验收。浏览器以对应双屏物理范围检查背景与选区映射；350% 缩放的取整容差另有回归，真实尺寸不符仍拒绝显示。

本轮检查、截图和打包报告由维护者私下保留。Windows 包的最终源提交、NSIS/PE 检查和下载回读哈希由其中 `build-report.json`、上传回执分别记录；无签名、Windows 安装启动及真实截图验收以实际证据为准，交叉编译不等于真机通过。未触发 tag/手动 Actions，不宣称 CI 或 macOS 构建通过。

## v0.4.3 文字、打码与 OCR

2026-11-13，基于 v0.4.2；需求与交付边界见 [SPEC](specs/editor-text-redaction-v043.md)。

- 定点 Vitest：AnnotationEditor、annotation、ImageWindow 共 83 项通过；新增多行快捷键/IME、A→B 焦点、两字符起始宽度与测量扩容、两种选区临时轮廓、椭圆像素遮罩与标题行按钮断言。
- Rust：annotation 4 项通过；旧文档无 maskShape 仍可往返，未知形状拒绝；core 与 Windows x64 target Clippy（含测试目标，`-D warnings`）通过。
- Chromium + 模拟 Tauri IPC：Enter 换行、Ctrl+Enter 完成、A→B 直接输入；椭圆反向拖动与临时 5px SVG 轮廓；保存像素检查选区外零变化；窄窗口/竖向/底部面板的 OCR 左对齐、紧凑行距、标题操作、复制及长错误恢复通过，无框架错误/console error。Browser plugin 未提供，使用已有 Playwright。
- Windows 安装包采用 Linux ARM64 交叉构建，交付时记录合并提交、NSIS 完整性、AMD64/GUI PE、解包 EXE 字节一致与 Release 下载 SHA-256；这些不构成 Windows 真机安装、截图、OCR/剪贴板验收。
- 用户明确选择本次先交付 Windows；macOS DMG 待 macOS/Xcode 环境就绪再补。本次不运行 Actions，不宣称已验证 WKWebView、Intel 硬件、签名或公证。
