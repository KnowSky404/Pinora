# 架构与技术选型

## 边界

```text
React UI → Tauri IPC → desktop commands → CaptureEngine / PreviewWindow
                           ↓                        ↓
                    pinora-core contracts      platform adapters
                    geometry / Settings       WGC / CoreGraphics / Tauri

AnnotationEngine / OcrEngine：仅接口；独立图片窗口由桌面层 ImageWindows 管理
```

- **UI Layer**：`src/App.tsx` 处理左侧分页设置、显示器选择、忙碌/错误状态和未保存替换确认；`src/ImageWindow.tsx` 按窗口标签显示截图结果操作栏或纯图片贴图。`contracts.ts` 定义 serde camelCase 的 IPC 对应类型。没有浏览器截图回退。
- **Core Layer**：`crates/pinora-core` 不依赖 Tauri；提供数据模型、坐标校验、OCR 设置安全默认值、设置与快捷键切换逻辑，以及使用平台文件操作保护的近期图片存储。桌面层将配置保存在系统应用配置目录。
- **Capture Engine**：`CaptureEngine` 返回显示器元数据和原始快照，公共层合成桌面并使用 Fast 无损压缩编码 PNG；桌面层保留当前 PNG 并负责 IPC base64、剪贴板和原生保存对话框。原生操作在阻塞工作线程执行，Mutex 防止并发；区域采集前后按 ID、位置、尺寸、缩放、旋转和主屏标识核对显示器布局，变化时丢弃新结果。采集仅允许本地主窗口调用，结果/贴图窗口只能读取自己的图片和使用必要输出权限。
- **Annotation Engine**：定义渲染及 undo/redo 边界，无工具或编辑算法实现。
- **Window**：`PreviewWindow` 已接 Tauri `set_always_on_top`；`PinWindowManager` 保留抽象契约，桌面层直接用 `ImageWindows` 管理无边框 `editor` 和 `pin-*` 窗口及不可变图片引用。旧预览、既有贴图与等待输出的冻结蒙版计入同一内存预算；每张贴图独立，截图直接获取当前可见桌面，不提前隐藏窗口。从选区直接完成截图时释放冻结画面，按设置复制并关闭遮罩。使用选区的编辑或输出工具时将焦点交给结果窗口，蒙版保留到成功输出或关闭。
- **OCR**：默认用 Windows OCR / macOS Vision 离线识别。远程服务支持多个兼容 OpenAI Chat Completions 的 HTTPS 视觉配置及内置样图测试。默认项和配置索引写入应用设置目录，各服务配置及密钥使用 Windows 凭据管理器 / macOS 钥匙串。显式设为远程默认后，当前关联图片会直接发送至该配置。更改其地址、模型或密钥会恢复本地默认。手动切换单次远程服务仍需原生确认。后端限制图片、响应、等待时间和并发，禁止跟随重定向。前端只读取配置元数据。
- **Platform Adapters**：Windows/macOS 条件编译；Linux 返回明确不支持，不提供空图片。新增系统 API 不影响公共测试。
- **常驻与退出**：托盘成功初始化时关闭主窗口会隐藏；初始化失败时保留主窗口退出路径并提示。托盘或快捷键无需确认时不显示主窗口，替换仍在编辑的标注前才显示确认界面；取消或失败后恢复此前隐藏状态。托盘退出、主窗口退出及 macOS 退出请求不再检查截图是否已保存。

## 依赖评估

| 选择                           | 理由与已知边界                                                                                                                 | 上游依据                                                                                                                                                             |
| ------------------------------ | ------------------------------------------------------------------------------------------------------------------------------ | -------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Tauri 2 + Rust                 | 使用系统 WebView，普通应用窗口及置顶先用 Tauri；不强制截图覆盖层、非激活贴图都用 WebView                                       | [Tauri](https://v2.tauri.app/start/)、[WebviewWindow](https://docs.rs/tauri/latest/tauri/webview/struct.WebviewWindow.html)                                          |
| React + TypeScript + Vite      | 小型多窗口 UI，不引入路由、状态库或组件框架；Bun 固定依赖并执行开发工具                                                        | [Vite](https://vite.dev/guide/)                                                                                                                                      |
| xcap 0.9.8                     | 用于 Windows/macOS 显示器枚举，Apache-2.0；平台依赖不进入 Linux 公共逻辑                                                       | [固定版本源码](https://docs.rs/crate/xcap/0.9.8/source/)                                                                                                             |
| Windows.Graphics.Capture       | 直接使用 WinRT/Direct3D 单帧采集并限制帧队列，需 Win10 1903+ 支持及实际图形会话                                                | [xcap WGC](https://docs.rs/crate/xcap/0.9.8/source/src/windows/wgc.rs)、[Microsoft](https://learn.microsoft.com/en-us/windows/uwp/audio-video-camera/screen-capture) |
| macOS CoreGraphics（首轮）     | 显示器枚举沿用 xcap；截图直接使用 CGWindowListCreateImage 的 onscreen-only 选项，避免把离屏窗口加入候选；不是 ScreenCaptureKit | [Apple 窗口列表](https://developer.apple.com/documentation/coregraphics/cgwindowlistoption/optiononscreenonly)                                                       |
| ScreenCaptureKit（下一步评估） | 现代 API、过滤自身窗口、低延迟及系统隐私行为更合适；需 Rust objc2 或 Swift 桥接并在 macOS 验证，再替换 CaptureEngine 的实现    | [Apple](https://developer.apple.com/documentation/screencapturekit)                                                                                                  |
| image / base64 / serde         | PNG 编码和数据传输，不引入 OpenCV 或 OCR 模型；单张截图最多 6400 万像素且受会话预算约束                                        | [image](https://docs.rs/image/)、[serde](https://serde.rs/)                                                                                                          |
| Tauri dialog / clipboard 插件  | 原生保存对话框与系统图片剪贴板；命令只接收格式，不向 WebView 开放任意文件路径写权限                                            | [dialog](https://v2.tauri.app/plugin/dialog/)、[clipboard](https://v2.tauri.app/plugin/clipboard/)                                                                   |
| Tauri global-shortcut 2.4.1    | 系统快捷键插件按需初始化；注册失败不阻断主窗口与托盘；仅处理首次按下，保留释放与切换状态                                       | [global-shortcut](https://v2.tauri.app/plugin/global-shortcut/)                                                                                                      |

### Phase 1 的 macOS 采集选择

暂时沿用 CoreGraphics 兼容路径，以保留 macOS 12.3 部署目标。xcap 0.9.8 的静态截图使用包含离屏窗口的 `OptionAll`；当前适配改为直接请求 `OptionOnScreenOnly` 并验证像素布局，不将其当作已经完成的真机验证。`SCStream` 可用于 12.3 起的采集，`SCScreenshotManager` 的单帧接口从 macOS 14 开始；候选 `screencapturekit` 11.1.2 为 MIT/Apache-2.0，[构建脚本](https://docs.rs/crate/screencapturekit/11.1.2/source/build.rs)中的 Swift 部署目标为 12.3，构建则需要 13 SDK 或更新版本。这修正了 SPEC 先前把 SDK 版本当作运行时最低版本的判断；并非已完成链接或真机验证。替换前仍需验证 Swift 桥、动态符号、权限及 12.3–13 / 14+ 设备行为。

区域截图在创建选择窗口前获取当前桌面的冻结快照，不隐藏主窗口、结果窗口或贴图；可见的 Pinora 内容也属于截图。框选提交后选择窗口保留为不抢焦点的冻结蒙版，结果图片覆盖选区；复制、保存或贴图成功及关闭后释放蒙版，取消保存或输出失败继续保留。编码、窗口准备与读取/解码失败、看门狗恢复及退出会释放蒙版；读取/解码失败先校验截图代次，旧事件不能清理新截图。窗口焦点、合成和混合 DPI 仍须真实设备验收。

Windows 单帧适配参考 xcap 0.9.8，以一个帧槽和有界通道限制等待期间的帧，避免原实现无界队列累积高分辨率数据。适配代码保留 [Apache-2.0 许可](../licenses/xcap-APACHE-2.0.txt)；实际采集行为仍须设备验收。

区域选择使用单独的 Tauri 覆盖窗口显示冻结的每屏快照，按平台坐标设置窗口范围；确认窗口尺寸及焦点后才接受选择。选择窗口仅能初始化或结束当前选择，后台校验会话身份、选区及采集后布局，取消或失败则恢复原窗口和预览。跨显示器鼠标捕获、混合缩放和 macOS 全屏 Spaces 仍需设备验证；必要时改用原生窗口适配。窗口吸附不在本轮；独立贴图见 [桌面体验 SPEC](specs/desktop-experience.md)。

Windows 通过 WTS 检查桌面会话状态并监听会话变化，在截图与选择前后丢弃已变化的会话；覆盖窗口失焦也会取消选择。通知时序和锁屏行为仍需真机验证。macOS 的覆盖窗口失焦仅能部分缓解，不能可靠判断锁屏或短暂锁定后解锁；[Apple DTS 关于锁屏状态的说明](https://developer.apple.com/forums/thread/850327) 未提供通用、受支持的查询方式，因此该 SPEC 要求尚未完整实现。

## 坐标约定

全局显示器原点是有符号坐标，允许左侧/上方显示器负坐标。Windows xcap 元数据是物理像素；macOS 是 CoreGraphics 逻辑点，不能混成一张统一物理桌面。`coordinateSpace` 明确标识，`scaleFactor` 仅作元数据。

`CapturedImage.width/height` 永远取实际返回的图片像素。图片框选、标注与 OCR 使用 **图片局部物理像素**，禁止直接使用 CSS 像素或全局坐标。`selection_to_pixels` 按实际栅格/显示大小换算，边缘向外取整并拒绝越界、NaN、空区域和整数溢出。它不负责跨屏拼接或 AppKit 原点转换。

公共 `composition` 模块提供跨屏相交、统一比例、透明空隙和重叠优先级计算，以及 RGBA 合成。区域截图先冻结所有显示器，再以这些快照合成；任何显示器失败或布局变化都会放弃新结果并保留旧预览。各屏采集、选择背景、合成、编码和 IPC 分阶段检查 512 MiB 已知缓冲预算；系统内部资源和实际峰值仍需真机测量。

单屏采集在分配前按 512 MiB 估算旧预览、采集帧、编码及 IPC 缓冲，并对 PNG 输出设定上限；预算不足时返回错误。GPU 和 CoreGraphics 内部资源由系统管理，尤其 CoreGraphics 实际图像尺寸只能在返回后再核对，因此该估算不是进程 RSS 或系统资源的精确上限，需要真机测量。

公共 `output` 模块可流式编码 PNG、以白色合成透明像素后编码质量为 90 的 JPEG，并校验扩展名。PNG 按三个扫描行及固定压缩器工作空间估算内存；调用方须额外预留快照、预览和输出写入器所占内存。文件保存使用同目录临时文件；未确认覆盖、只读文件、编码失败或写入期间目标发生可检测的变化时保留原目标。补齐扩展名后的已存在文件需要对最终路径重新确认。图片输出已接原生对话框和图片剪贴板，实际写入及粘贴行为仍待 Windows/macOS 真机验收。

设置保存版本号、快捷键及启用状态、默认格式、默认置顶、截图边框粗细和颜色、近期图片容量和目录与既有 OCR 安全字段，不保存截图。未知版本、损坏、并发修改或写入失败不会静默覆盖旧文件；快捷键修改先尝试注册新组合、保存设置，再注销旧组合，失败时按实际回滚结果提示。系统拒绝注销或回滚时会报告状态可能不一致，不能仅凭插件的本地登记状态宣称系统已恢复。旧配置会补充近期图片及边框默认值；前端通过后端默认值恢复字段或当前页，保存后沿用同一注册和回滚流程。近期图片数量与目录分别通过缩容和迁移流程恢复默认；旧程序可能因新增字段拒绝读取新配置，不能静默重置。

近期图片默认保存在应用数据目录的专属子目录，用户也可选择父目录，由应用使用其中的 `Pinora-Recent`。受管 PNG 和索引独立于正式保存的文件；索引以递增序号排序，先发布新列表再回收旧图，容量默认 10 张且可设为 1–100 张。目录迁移先复制并核验，保存新目录设置后才回收旧副本；跨进程锁、文件身份和完整性检查失败时保留内容并提示。写入采用有界后台队列，预览、待写入引用和图片解码共享会话预算；自动暂存失败仅保留近期页面状态与日志，不阻止截图、标注或退出；替换仍在编辑的标注保留确认和 revision 校验。单张和全部清理仅接受索引中的图片，确认后沿用受管文件校验和垃圾日志；暂存中拒绝清理，未知或被替换文件保留并报错，内存预览与另存文件不受影响。

## 安全与许可

应用 CSP 禁用外部资源与普通网络连接；截图和输出命令仅授予需要它们的本地窗口，selection 窗口只获得其会话所需命令，不开放远程域名。没有对 WebView 授权的 HTTP、shell 或任意文件系统命令。截图会自动以 PNG 暂存到本地；选择云同步目录时第三方可能同步这些文件。关闭结果窗口默认复制图片，正式保存仍由用户选择；暂存不提供加密或安全擦除保证。截图不会写入日志。

仓库为私有专有源码，不添加开源许可证。Tauri、React、Vite、serde、image、xcap 等主要依赖具有 MIT/Apache/BSD 等清晰许可；实际分发仍需按锁文件审计全部传递依赖与保留通知。此处不是已完成的全量法律审查。Actions 仅 `contents: read`，使用提交 SHA 固定第三方 action，不创建 Release 或接入外部服务。

## 当前截图交互

所有用户截图入口（主窗口、托盘、全局快捷键）都进入区域选择；移除单屏/整桌面 IPC 权限与命令。底层按屏冻结快照及跨屏合成仍复用原接口。选区 SVG 遮罩仅在显示层压暗区域外，原始快照不变；鼠标/键盘共享同一个选区矩形。

`CompositionPlan` 的桌面矩形传给结果窗口，`editor_layout` 计算图片与工具栏的包围窗口、相对矩形；Windows 使用物理像素，macOS 使用逻辑点。图片保留桌面位置和大小，工具栏优先下方，底部不足放上方，上下均不足则覆盖图片边缘。透明窗口配合相对百分比布局显示图片及浮动工具栏，不因工具栏最小宽度放大或移动小选区。历史图片没有原桌面位置，打开时适配当前工作区。原生透明窗口、混合 DPI 和屏幕边缘表现仍需设备验收。

快捷键设置复用既有持久化与系统注册事务。录制开始前用主窗口专属 `set_shortcut_recording` 暂停两个全局动作，期间仍处理按下/释放门闩，并把系统截获的已绑定按键回传给当前录制输入；录入、取消、焦点离开或组件卸载后恢复。主窗口原生失焦也清除暂停状态。手动选择与直接输入仍由同一后端解析、检查冲突并保存，不新增配置字段。
