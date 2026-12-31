# 功能清单与迁移矩阵

路径均基于 [Tauri 基线](legacy.md)。`core` 表示 `crates/pinora-core/src`，`desktop` 表示 `src-tauri/src`。表中 P0–P6 沿用原路线图阶段。当前迁移的 P0/P1/P2 和 M1 进入条件见[基线](baseline.md#优先级与-m1-进入条件)。验收以行为为准。第一批的验证证据、缺陷和待验项见[本地工作流](windows-local.md)。

[Windows 操作栏与画布输入](../../specs/features/windows-global-toolbar.md)已实现按命令调整一级、二级归属与排序，选区可直达具体工具，文字和编号支持单击定位，或在聚焦的画布上按空格放在可见区中心。截图标注、贴图、独立编辑器使用同一全局布局，固定位置按能力启用，属性随选中的工具切换。[UX-R3](../../specs/features/windows-toolbar-polish.md) 支持命令和整组隐藏、恢复，拖动文字时属性与提示互斥。旧设置回退见[本地迁移](windows-local.md)。静态贴图缩放同步边框，双击图片关闭。选区和贴图默认边框均为一个物理像素。混合 DPI 与真实鼠标操作待设备验收。

截至第八阶段稳定性复核，Windows 应用各行已有实现入口。状态列标明范围及差异，验收列是测试目标。按批次以代码审查和 CI 决定合并，Windows 11 真机、真实服务和正式分发单独记录。详见[操作指南](../usage.md)、[设备与回归记录](../verification.md)和[旧版回退](legacy.md)。

| 功能 | 原实现及行为 | 已知问题或边界 | 用户价值 | Native 方向与优先级 | 验收 | 状态 |
| --- | --- | --- | --- | --- | --- | --- |
| 应用、托盘和单实例 | desktop/lifecycle、single_instance、lib。关闭主窗到托盘、重复启动转发 | 旧实例锁依赖数据目录 | 常驻与可靠退出 | P0 WPF 显式生命周期、系统托盘、会话 Mutex | 重复启动只保留一个托盘，退出释放 | 左键双击打开或唤回同一个设置窗口，纯文字右键菜单跟随主题，托盘按当前操作禁用冲突入口并给出恢复提示 |
| 截图入口与热键 | desktop/settings、core/shortcut、src/ShortcutInput。自定义、多入口 | 冲突、保留按键 | 随时截图 | P0 托盘与 Ctrl+Shift+9，P1 设置与录制 | 占用热键时托盘仍能截图，退出后释放快捷键 | 支持独立截图与贴图组合、录制标点和导航键、交换、禁用、启动时合并提示冲突并自动重试，托盘悬停显示可用的截图方式，[首次截图](../../specs/features/windows-first-capture.md)前说明可见窗口范围和延时，设置中按已保存偏好提供分阶段快捷键速查。支持 Win 修饰键和 Super 别名，拦截常见保留组合，其他组合由 Windows 注册时检查，实际分组菜单按当前阶段展示固定按键，设置保存时指出注册失败的动作与组合，保留草稿和已生效的快捷键 |
| 延时、指定区域 | src/App、CustomCaptureDialog、desktop/lib。取消、地域与精确尺寸 | 跨 DPI 与显示配置改变 | 可复现取景 | P1 延时及区域用例 | 取消后无残留遮罩，尺寸像素准确 | 已支持 0–30 秒延时和托盘取消，支持选区物理坐标和尺寸输入 |
| 冻结屏幕、设备刷新 | desktop/platform/windows_capture、device_cache、desktop。WGC/D3D、xcap | 设备失效、逐屏帧差 | 捕获真实底图 | P0 Win32 DIB。P1 评估 WGC | 4K 和重复抓取、显示变更与异常恢复 | 默认 Win32 DIB，另有显式 WGC/D3D11 逐屏捕获和设备重建，GPU 与真实显示变化待验 |
| 显示布局及坐标 | core/geometry、capture、composition。desktop/platform/session | DPI、负坐标、显示器空洞 | 跨屏准确裁剪 | P0 物理坐标与每屏 WPF DIP 投影 | 混合 DPI、负原点、跨屏颜色与尺寸 | 整屏复用当前冻结位图，单屏局部直接复制到目标位图，跨屏按行分区并在区内按屏幕顺序写入已锁定的后缓冲，单次最多 512 KiB，空洞保持黑色。已有分屏裁剪和 100%／150%／200% 合成投影测试，物理多屏待验 |
| 矩形选区与遮罩 | src/SelectionOverlay、SelectionWindow。desktop/selection | WebView 显示比例、遮罩交接 | 精确截图 | P0 WPF 冻结遮罩与拖选，P1 尺寸调整 | 正反拖动及 Esc，取消后可重做 | 支持跨屏微调时保留操作栏所在屏幕、自定义选区边框颜色及宽度、移动、重选、边角调整、方向键移动及逐边微调、Ctrl+A 单屏及桌面选择，小屏精确面板支持滚动，物理多屏待验，尺寸旁的选窗与确认提示跟随当前阶段和焦点 |
| 窗口与 UI 元素吸附 | desktop/platform/ui_elements、window_bounds、selection_poll。core/selection | UIA 延迟、边界变化 | 单击精确取景 | P1 DWM 分层、异步 UIA | 稳定回退、慢 UIA 不阻塞拖动 | 已接入 DWM 窗口与异步 UIA 控件取景，超时回退到窗口，真实控件树待验 |
| 选区与比例预设 | src/SelectionGeometryDialog、selectionGeometryPresets、selectionAspect | 旧配置跟随偏好 | 重复与精确裁图 | P1 可编辑与命名区域 | 比例、单位、边界限制回归 | 支持五种内框比例、像素、相对当前屏幕的 DIP 和按布局隔离的八项会话命名预设。名称框和展开列表独立处理按键，保留数值草稿 |
| 冻结画面刷新与重放 | src/SelectionHistoryReplay、desktop/selection、recent | 显示变化使历史失效 | 复用排版 | P1 有界会话历史 | 多个地域循环，失效有反馈 | 支持在选区内连续回放最近图片、局部提取和返回原选区，回放仅按明确组合执行输出，跨屏重选和进出回放时长按不误存，另支持重新冻结、最近 12 个区域及主动保留和重放一份整屏画面，显示布局变化清空，回放中离开标注或清除快照后仍能确认当前画面来源，回放图标向键盘和辅助技术提供当前可用的本实例按键提示 |
| 放大镜与取色 | src/SelectionMagnifier、selectionMeasurement、desktop/selection | 缩放和光标边界 | 像素级精度 | P1 读取冻结像素 | RGB/HSL/HSV/HSI、HEX、格线与拷贝回归 | 重叠处按裁剪顺序取单一像素，支持 5/9/15 格、六种颜色格式、复制、三种中心标志及 4–18 倍调节，可保存开关模式、倍率、范围、标记、格线、坐标和提示，选区和贴图按 F2 一次只取色一次，先松修饰键不触发复制、切换或重选 |
| 系统剪贴板与 PNG | desktop/output、core/output、src/output | 锁占用与 DIB 格式、磁盘中断 | 快速交付 | P0 Windows Clipboard + PNG、原子保存 | 同源像素和尺寸，失败可重试，仅明确同意时允许替换所选文件 | 剪贴板占用有限重试，直接复制、贴图、另存和快存失败时可在编辑器恢复，取消直接另存后显示保留状态与重试方法 |
| 快存与输出命名 | core/output/{name,quick_save}、desktop/output | 模板与路径需约束 | 批量输出 | P4 本地输出规则 | 非法模板无写入，默认命名稳定 | 支持系统下载目录、自定义已有本地绝对目录、三种环境变量语法、日期序号和重名保护 |
| 置顶与关闭 | desktop/image_window、src/ImageWindow、platform/pin_stacking | 焦点、隐藏栈序、回收 | 对照工作 | P0 置顶拖动与关闭，P2 管理 | 多图、关闭、捕获时排除 | P0 基础实现 |
| 剪贴板贴图和文件导入 | desktop/image_import、core/image_import。GIF/ICO/TGA/TIFF、图片/路径/文字 | 峰值内存、GIF 格式、首帧或首版 | 汇集素材 | P2 WIC/受限专用解码 | 类型边界、垃圾输入、路径/文字行为 | 支持 PNG/JPEG/BMP/GIF/ICO/TGA/TIFF、本机单文件拖入、剪贴板 PNG/GIF/DIB、文件与文字，特殊编码及跨应用交互待验 |
| 色卡、纯文本贴图 | src/PinColorCardControls、desktop/image_import/text_pin、core/image_import | 系统字体、颜色与剪贴板差异 | 复用颜色与文本 | P2 独立内容模型 | 原文字复制、色卡编辑及转换正确 | 已接入原文复制、同色保留标注与原文，换色保护已有内容，支持六种格式复制，系统字体待验 |
| 贴图窗口变换 | desktop/image_window、core/image_transform、src/zoom | 亚像素、透明边缘 | 观察细节 | P2 WPF 渲染层持有缩放/旋转/翻转 | 保持像素、窗口位置和焦点 | 已支持适配、实际像素、指针位置滚轮缩放、GIF 滚轮调速、精确宽高缩放、分块旋转及双轴翻转，处理状态与新输出可用时间一致 |
| 贴图外观与过滤 | src/ImageWindow、core/image_transform | 原图与显示态区分 | 透明度、背景、反色灰度 | P2 视图状态和可选输出效果 | 模式切换、保持原始内容 | 已支持透明度、明暗背景、灰度、反色及复制原图或变换像素，处理期间再次复制会提示重试 |
| 贴图吸附与鼠标穿透 | desktop/{image_window,platform/window_motion} | 穿透后拾回入口 | 不干扰工作 | P2 Win32 hit test 与操作面板 | 穿透可撤销、双屏换位 | 已接入相邻窗口和工作区吸附、Shift 暂停、位置锁定、穿透与托盘按编号单张取回，跨屏交互待验 |
| 分组、隔离与恢复 | desktop/pin_groups、pin_stacking、image_window | 隐藏过程中关闭、恢复栈序、越界窗口 | 管理多图 | P2 pin state 与 HWND 生命周期分离 | 分组切换、关闭恢复、屏幕外取回、最大化还原、交付窗口可见性与输入焦点 | 创建、改名、排序、删除空组、显式加密保存分组布局、贴图多选、临时隔离与恢复、隐藏、显示、取回、按堆叠顺序恢复和可选的最近 1–10 张贴图源内容依次重开。按编号取回屏幕外贴图，重复隐藏保留原顺序。混合 DPI 热插拔待验 |
| 贴图裁剪、缩略图与放大 | src/ImageWindow、PinColorMagnifier | 剪裁透明边缘、小尺寸 | 二次取样与整理 | P2 复用物理 ROI 规则 | 裁剪新图/缩略图、恢复、颜色一致 | 支持区域裁剪到新贴图、Shift 双击整图缩略、局部缩略（32–1024 DIP）、放大与六种颜色格式复制。F2 按当前帧和指针位置取色，按住不重复写入。移动后沿用缩略图当前位置并恢复原物理尺寸，锁定时保持窗口不动，忙时按住 F2 不排队，松开重按才复制 |
| GIF 动画 | core/image_import/gif、desktop/output、windows_gif/macos_gif | 长动画预算、掉帧与剪贴板互通 | 动态资料参考 | P2 帧时间线与有界解码 | 暂停、调速、复制动画及当前帧 | 已支持有限／无限循环、局部帧还原、暂停、隐藏和最小化时停止计时、按帧号浏览、九档键盘调速、新建静态副本、确认后固定当前帧、保存及快存当前帧、复制当前帧和原始动图。跨应用粘贴待验 |
| 编辑工具与历史 | src/AnnotationEditor、annotation。core/annotation、desktop/annotations | Web Canvas 与导出耦合 | 快速表达与打码 | P3 命令栈和领域模型 | 矩形、椭圆、线、箭头、画笔、文本、擦除、撤销/重做 | 支持贴图原位标注、滑块 Enter 与画布完成操作分离、直接保存、OCR 和扫码、独立编辑窗、基础形状、文字、笔迹、对象选择、跨窗工具栏导航、键盘轮选文字或编号、移动、样式与文字重编辑、旋转后端点调整、标注副本与编号续排、画布焦点下的键盘删除、显式按钮删除及撤销重做。马赛克、模糊和局部放大可调整强度与遮罩，放大区域可移动并重算。编辑输出参数时保留折线草稿，换工具时完成有效折线，长按复制或保存只触发一次，支持折线与顶点重编辑、步骤说明和连接线，重做保留未应用的效果与标注草稿，切换组合键时保留选中遮挡并抑制重复输出，导出字段首次 Esc 回画布并保留标注，绘图色值输入框也支持先回画布，标注按钮与菜单省略已分配给全局操作的组合键，Esc 跨焦点连发不丢弃遮盖 |
| 进阶标注、样式与白板 | src/AnnotationMenu、AnnotationStyleControls，core/annotation_preferences、recent | 默认样式、打码 与多系列编号 | 规模化标注 | P3 模型、渲染和偏好分离 | 虚线、区域刷、编号、旋转、放大、模糊/马赛克、白板和样式回归 | 支持透明底效果、区域刷、独立系列编号、标注旋转、局部放大、虚线点线、白板及遮盖。文字与编号分别在本次编辑中记住字体，字号可随工具样式保存。真实交互待验 |
| 滚动截图 | desktop/scroll_capture、core/scroll_capture、src/ScrollCaptureWindow | 内容变化、窗口遮挡、重复纹理 | 长页面输出 | P4 独立采集和拼接 | 小区域、向上/下、停止、裁剪和失败反馈 | 滚动尺寸不适用时保留选区、首帧和实时窗口身份复核、拒绝分层与特殊合成窗口、单窗分段、自动首移方向检查、手动或自动单向滚动、容量耗尽及时停滚、选区外实时缩略图、最多八步撤销、三档自动滚动速度、显示变化后保留已暂停且拼接成功的预览、上下裁剪、显式固定栏和可选小范围动态容差。真实页面接缝待验 |
| 本地 OCR | desktop/ocr、platform/native_ocr、core/ocr。Windows WinRT，macOS Vision | 语言组件、最大图像边长、结果归属 | 离线提取 | P4 Windows.Media.Ocr 验证 | 离线识别、缺失语言包和超大图反馈、像素边界、取消后丢弃迟到结果 | 已接入 WinRT、取消请求与重试、失败后保留上次结果及选段、可选系统语言、汉字间隔规范化、词框点选和框选、合并段落与按位置分列。真实多语种识别和旋转文本定位待验 |
| 远程 OCR | desktop/remote_ocr/{client,store}、src/RemoteOcrSettings | 图片传输、并发、密钥更换 | 可选精度 | P4 显式发送和 Credential Manager | 未选择远端时无请求。取消与过时结果隔离。凭据独立并可撤销，日志无敏感字段 | 首次打开服务页在后台加载配置，支持选段复制、随机样图模型测试并保留有效识别结果、默认及两份命名配置、从草稿复用地址和同用途模型、显式图像预览、逐次确认、凭据隔离与撤销、取消和超时。仅模拟传输，真实服务待验 |
| 二维码/条形码 | core/barcode、desktop/ocr、src/OcrWindow | 编码、旋转和资源预算 | 直接读取凭证/链接 | P4 兼容解码器评估 | 多码、空结果、限制和文字复制 | 已接入离线十种格式白名单、重扫失败后保留选段及文本复制，QR 与 EAN-13 有旧样本回归，其他码制待验 |
| 翻译 | desktop/translation、apple-translation.swift、src/TranslationSettings | macOS 系统能力和本机模型条件不同 | 阅读截图文字 | P4 Windows 本地优先，远端需明确授权 | 服务切换、设置后台加载、取消及上传边界 | 支持独立保存及载入本机和远程配置、远程默认与两个命名位置、从 OCR 配置填入地址、独立确认的远程模型、九种目标语言、手工输入、选区预填、本机原文与译文选段复制、同条件重试失败保留上次译文和选段、原文字节计数、远程发送前拦截空白或超限的整段原文并保留输入、远程译文选段复制。真实服务待验 |
| 图床与回执 | desktop/image_host、src/ImageHostSettings、UploadResultWindow | 凭据、保密链接、请求恢复 | 手工分享 | P4 独立上传用例 | 显式上传、超时恢复和日志脱敏 | 支持 MicroBin 配置管理、确认后复查配置冲突、显式上传、三种认证、限定回执路径、附件分段起点与 PNG 文件头复查、请求中 Esc 保留窗口、复查前更新复制选择、URL 与 Markdown 复制。仅模拟传输，真实服务待验 |
| 近期图片与存储 | desktop/recent、core/recent、src/RecentImages | 索引恢复、清理、迁移与云同步目录 | 误关闭可恢复 | P4 带配额、原子索引与数据政策 | 中断恢复、按记录顺序缩容、替换前确认隐藏与星标数量、回收和手动导出 | 贴图复制含原位标注均不进历史。支持缩略图与实际像素预览、随加密图片保存名称与星标、按名称、公历日期、本地时间、尺寸和操作搜索、方向筛选、保留选择和预览位置的排序、批量贴图和移除、会话限额、可选的自动加密暂存与迁移、明确保存／恢复的 DPAPI 快照、独立删除及只读旧索引导入。无法核实旧文件已清理时提示可能残留。先松 Shift 不会重新执行列表删除。真实旧库与跨账户隔离待验，加星和改名保留可见选择，筛掉当前项时清除选择，关闭本机文字识别后回到原有图库和预览，区分记录未开启、等待图片、筛选无结果和未选择，暂存故障优先提示，改名需要新按一次 F2。选中图片及确认清理时说明暂存故障 |
| 图像转换与样式 | core/output、image_transform、src/output。PNG/JPEG/WebP、阴影、圆角、边框、背景 | JPEG 透明度、备份与存储 | 可交付图像 | P4 WIC 与纯像素规则 | 编码质量、透明度、样式和限额 | 支持 PNG、JPEG、无损 WebP。新截图与编辑器从无装饰状态开始，按图设置样式并预告最终像素尺寸与透明度规则。WebP 以固定码分段输出，中间像素缓冲最多 1 MiB，压缩率未优化 |
| 设置、日志、开机启动 | desktop/settings、diagnostics、login_startup、core/config、src/App | 并发、历史 ID 和启动项所有权 | 定制与排障 | P0 指标事件。P1–4 版本化本地设置 | 退出回收，后续测试原子保存与失败恢复 | v1 分类设置、截图操作栏左右对齐、贴图边框和默认行为、浅色与深色及跟随系统、调色板排序、完成动作与初始工具、剪贴板文件贴为路径、标注默认样式与可选的分工具记忆、快捷键互换与冲突提示、智能选窗与放大镜和双击偏好、只读兼容导入、指标事件、关于页按需启停及手动导出本次诊断（覆盖需确认，无旧日志迁移）、按安装归属管理当前用户登录启动，主按钮键盘焦点内圈与按下状态跟随主题，真实登录和系统策略待验 |
| 安装、更新、卸载 | src-tauri/windows、scripts/distribution.py | WebView2、旧数据与双版本碰撞 | 无运行时安装前置 | P0 自包含 Setup／ZIP 与轻量 Setup，P5 正式升级 | Windows 11 x64 干净机启动、共享运行时门禁、卸载和旧版并存 | RC2 与 Preview 共用安装位置检查，Preview 也拦截重叠目录卸载。Preview 手动检查更新可指定渠道及连接方式，支持继承 HTTP、SOCKS5 或 HTTPS 代理。仅 HTTPS 代理可按账户单独保存密码。真机系统代理、并存、卸载和升级待验，正式升级未发布，预览版设置侧栏常驻版本标识，手动更新范围独立显示 |
| 发布、Scoop 与 Homebrew | .github/workflows/release.yml、scripts/github-release.sh、docs/distribution.md | 特定版本白名单及 DMG 耦合 | 可验证分发 | P0 Windows 资产契约，P5 Scoop。P6 macOS 自立 | 缺少必要 Windows 资产拒绝，旧标签(含历史包)仍可取 | 仅 Windows 候选契约及负例回归。发布和渠道变更未授权，保留原状 |
| Tauri/WebView/CSP/IPC 与 Rust 应用运行时 | src-tauri/capabilities、WebView UI、Bun/Vite/Cargo | 双平台运行和跨窗状态耦合 | 原有运行基础 | 新架构移除，基线保留算法与测试 | Native 可独立构建和运行 | 新分支废弃 |


## 后续实现依据

从 `2970dfe`（#116）继续，每项链接含提交、回退点、审查和 CI 结果。以下列出对应的主要实现位置。源码均在 `apps/windows/src` 下。

- [#117](https://github.com/KnowSky404/Pinora/pull/117) 选区与重放。SelectionSession、OverlayWindow 和 Windows 平台窗口探测。
- [#118](https://github.com/KnowSky404/Pinora/pull/118) 文件、文字与色卡。ImageImport、ImportController 和 Targa。
- [#119](https://github.com/KnowSky404/Pinora/pull/119) 贴图操作及回收。PinWindows 与贴图窗口。
- [#120](https://github.com/KnowSky404/Pinora/pull/120) 快捷键、目录和启动。CapturePreferences、设置窗口与安装器归属检查。
- [#121](https://github.com/KnowSky404/Pinora/pull/121) 标注和样式。AnnotationLayer、EditorWindow 与 WebP 编码。
- [#122](https://github.com/KnowSky404/Pinora/pull/122) 设备及滚动。GraphicsCapture、ScrollCapture 和 ScrollStitcher。
- [#123](https://github.com/KnowSky404/Pinora/pull/123) 本地历史。RecentImages、RecentArchive 和 RecentWindow。
- [#124](https://github.com/KnowSky404/Pinora/pull/124) 远程模型与凭据。ModelClient、RemoteWindow 和 WindowsSecret。
- 图床由 UploadWindow 和 MicroBin 实现。回退点为 `4d610f7`。
