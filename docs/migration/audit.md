# Tauri 源码审计

审计基线见 [恢复说明](legacy.md)。该版本包含 217 个跟踪文件、604 个 Cargo 锁定条目（含 workspace 和目标专属依赖）。以 IPC 入口、Rust/TypeScript 调用、配置、测试和发布脚本互证。下列模块、行为及去向见 [功能清单与迁移矩阵](matrix.md)。旧版运行证据限于源码及本次执行的脚本测试。

| 范围 | 依赖和行为 | 迁移发现 |
| --- | --- | --- |
| Rust 核心 `crates/pinora-core` | capture → geometry/composition/selection → output。annotation/preferences 管标注预算、合法性和设置。image_import/transform、barcode、ocr、scroll_capture 独立算法。config/recent 管锁与落盘。window/shortcut 管位置和手势 | 合成、截图布局、配置竞争和拼接用例适合作为独立回归。坐标、内存预算、原子写入契约可从测试提取 |
| Tauri 生命周期 `src-tauri/src/{lib,lifecycle,settings,single_instance,app_profile,login_startup,support,diagnostics}.rs` | 入口注册插件、窗口与 IPC，设置注册快捷键及开机启动。Windows/macOS 文件锁与平台启动适配。日志分段统计 | 入口及设置职责密集。旧 ID 迁移、启动项及敏感路径处理需避免跨代串用 |
| 平台与截图 `src-tauri/src/{platform,selection.rs,selection_poll.rs}` | 屏幕布局、WGC/D3D11 设备缓存及 xcap 路径、DWM/UIA 查窗、边界/焦点、截图会话、滚动帧流程、Windows OCR 与 macOS 原生实现 | 多显示器和负坐标须端到端测试。UIA 查询异步合并，窗口/显示模式变化会失效。设备重建与缓存策略保留为性能参考 |
| 编辑和贴图 `src-tauri/src/{annotations,image_window,image_import,pin_groups,recent,output}` | 独立 WebView、跨窗交接、GIF 剪贴板、系统窗口栈和输出。用 Rust 核心校验图像资源预算 | 窗口可见性、焦点、带透明度边缘和显示比例是回归集中点。以快照与领域状态替换跨 WebView 同步 |
| 外部服务 `src-tauri/src/{ocr,remote_ocr,translation,image_host}` | WinRT/Vision、OCR API 与本机翻译服务、上传回执、系统钥匙串、异步请求和取消/结果窗 | 原生版本分别定义显式发送边界、凭据生命周期、日志脱敏和结果归属 |
| 前端 `src` | `main` 分派按窗渲染，`App` 设置，`SelectionWindow` 截图工具，`ImageWindow` 贴图与编辑，`AnnotationEditor` 和 Canvas 绘制，服务/近期图片/滚动独立界面。`contracts`/IPC 负责窗口间交互 | 桌面业务曾跨 Rust、IPC 和 React 重复持有状态。较大的窗口组件耦合输入、渲染及输出。按用户契约重新分配 |
| 配置和许可证 | Cargo、Bun、React/WebView、Tauri plugins。image/png/GIF/WebP/TIFF、rxing、xcap、keyring、reqwest、Windows/objc2。应用 AGPL-3.0-only，许可证见基线 `LICENSE`、`COPYRIGHT`、`licenses` 和安装器 MIT 声明 | 原有许可证随 Git 历史保存。Native 自己列运行时和打包工具许可，新增依赖逐项审查 |
| 测试 | Rust 源码中 459 处测试属性，19 个 Vitest 文件覆盖 React、输出、色卡、测量与坐标等。Python 测试绑定 IPC/CSP、分发和日志。Unix 支持构建核心。真实桌面由包烟测和设备验收覆盖 | 本次执行旧版 Python 套件 13 项通过、旧 scope shell 用例通过。测试属性计数包含平台条件。这些结果只描述旧脚本 |
| docs/及自动化 | 精简后的 README、usage/development/distribution、AGENTS、PR 模板。基线只含 Release Actions。旧版校验脚本用于 release，`scripts/verify-pr.sh` 执行 Bun、Rust 与桌面契约审计 | 旧说明已弱化部分高级交互，迁移优先参照实现和测试。Native 恢复 PR CI，此阶段候选独立于发布 |
| 安装与发行 | NSIS per-user，WebView2，卸载选项、登录项归属和历史目录迁移。`distribution.py` 规划 NSIS/便携与 arm64 DMG，`WINDOWS_ONLY` / `WINDOWS_SETUP_ONLY` 给特定版本豁免。旧 ZIP 主要为 EXE 加 Tauri 资源。`github-release.sh` 绑定标签、构建 run、草稿资产和 SHA | Windows 独立发行要移除版本例外和 DMG 前置。新安装器只管理原生安装，保留标签与旧 Release |
| Scoop / Homebrew | 旧发行和分发文档记录渠道入口。Scoop 清单锁定旧 Windows ZIP、哈希和登录项行为。已核对的 Homebrew tap 尚无 Pinora Cask，旧 macOS DMG 通过 Releases 下载 | 见[渠道快照](baseline.md#ci候选与渠道)。Native 正式发行与渠道安装验收后再适配 |

## 缺陷与实验边界

- WGC/纹理转 CPU、WebView 交接、冻结画面逐屏读取及 UIA 热路径都可能影响首帧时延。旧源码有设备丢失、显示布局改变、渲染比例不稳定的失效处理，相关恢复案例进入验收。
- 滚动拼接依赖可匹配内容。重复纹理、变化内容、小区域和全屏控制窗遮挡是已知边界。导入 GIF 长动画、TIFF 页数、解码内存和剪贴板动画格式含平台特例。
- 启动项所有权、配置迁移恢复、正使用的剪贴板、透明边缘、贴图隐藏后的栈序和屏幕外恢复属于高影响行为。旧回归样例从基线提取。
- 审计时 GitHub open issue 查询为空。旧 UI、Windows/macOS 性能及安装升级未在本环境重新执行，不能据此推断现场没有缺陷。

## 第五阶段 Windows 差异复核

旧版 `1df2a54` 对照原生版 `335cc39`。沿用[迁移矩阵](matrix.md)的 35 项范围，以下按用户可见的差异归并。对照依据为源码、使用指南和回归测试。两版尚未在同一台 Windows 11 设备上逐项实操。

| 工作流 | 旧版依据 | 当前行为与剩余差异 |
| --- | --- | --- |
| 启动与快捷键 | docs/usage.md、src/ShortcutInput.tsx | 原生版以托盘为入口。截图默认 Ctrl+Shift+9，贴图快捷键默认禁用。旧版可录入 Super，原生版不接管 Win 组合键。 |
| 历史画面 | src/SelectionHistoryReplay.tsx、src-tauri/src/selection.rs | 旧版可在选区切换多张历史截图并返回。原生版支持最近 12 个区域坐标、单份手动保留的桌面和独立的最近图片窗口。仍缺选区内多图连续回放。 |
| 历史存储 | src/RecentImages.tsx | 旧版自动暂存、可选目录及迁移。原生版默认关闭，仅显式保存与恢复加密快照，支持只读导入。名称和星标限会话。没有启用自动落盘。 |
| 编辑与输出 | src/AnnotationEditor.tsx、src/output.ts | 原生版独立编辑窗，支持撤销、样式与重新输出。旧版标注上限 100，原生版 512。像素效果修改仍须删除重绘。 |
| 长截图与贴图 | src/ScrollCaptureWindow.tsx、src/ImageWindow.tsx | 支持手动和自动分段、暂停、固定栏、回退与贴图管理。跨屏层级、动态网页接缝、GIF 跨应用粘贴待实测。 |
| OCR 与翻译 | src/RemoteOcrSettings.tsx、src/TranslationSettings.tsx | 原生版可显式保存服务密钥。本机翻译模型和端口限会话。旧版的远程 OCR 样图测试与整套配置保存尚未对齐。 |
| 图床 | src/ImageHostSettings.tsx、src/UploadResultWindow.tsx | 两版支持 MicroBin、七天有效期及 URL、Markdown。原生版每次确认，凭据可独立保存，未沿用旧版整套地址与自动复制偏好的持久化。 |
| 分发与系统 | docs/usage.md、src-tauri/src | 此次限 Windows x64。macOS、旧渠道更新与安装升级验收单列。 |

建议下一轮先补选区内历史回放与远程模型样图验证。涉及自动写盘、服务配置记忆及默认快捷键的行为需另行评估。真实多屏、OCR 语言包、远程服务和长期运行验收见[验证记录](../verification.md)。

## 第六阶段首批差异复查

第三至第五阶段通过 [PR #135](https://github.com/KnowSky404/Pinora/pull/135) 合并至 `854e0e8`。本批针对上述差异中的三项，具体入口见[操作指南](../usage.md)。

| 旧版工作流 | Windows 原生版变化 | 仍有差异 |
| --- | --- | --- |
| 选区切换多张历史截图并返回 | 从截图中打开回放窗口，按原图框选，可翻页、复制、编辑、保存、贴图、识别或扫码。返回保留原选区 | 数据源为会话列表，需要使用者手动恢复加密快照。没有自动读取旧历史目录 |
| 远程 OCR 模型测试 | 在远程 OCR 窗口确认后，仅用生成的随机样图核对返回文字 | 模拟传输已覆盖。实际模型的识别率和收费取决于服务商 |
| 服务配置跨会话使用 | 本机翻译、远程 OCR、远程翻译、MicroBin 各有独立配置。MicroBin 包含自动复制偏好 | 需主动载入，按用途各保留一份。密钥和密码分开存取，不读取旧配置 |

保留 Windows 原生版现有的快捷键策略、历史默认关闭和手动保存快照行为。自动暂存和目录迁移、Win 组合键、像素效果重编辑及真机验收仍在差异清单内。

## 第六阶段第二批（native.7 之后）

本批更新上节的三个差异。最近图片可显式开启自动暂存并迁移本机目录，手动快照仍独立，名称与星标仍限本次会话。支持录制 Win 组合并检查冲突，系统保留组合仍有限制。马赛克、模糊、放大可在原区域修改参数，改变范围需重画，后续重叠的像素效果需先移除。真机验收仍待完成。

## 第七阶段第三至五批

以 native.8 的 f302c21 为起点，补齐折线逐点绘制与重编辑、编号说明和连接线、放大框移动和调色板排序。截图完成动作、默认工具、标注选项展开状态和文件路径贴图可配置。自动暂存仍需启用。分组只在主动保存后跨会话恢复，已关闭贴图的源图与标注对象不随分组保存。

本轮验证覆盖合成多屏投影、静止滚动采样、旧快照和安装程序升级。不同物理显示器、真实滚动页面及系统语言环境仍需真机。第五批设备验收见[验证记录](../verification.md)。
