# 截图与贴图统一编辑 SPEC（v0.3.1）

后续 [v0.3.2 SPEC](pin-rendering-toolbar-v032.md) 更新空白双击关闭、保存入口、结果背景及工具栏布局；本文件保留 v0.3.1 设计记录。

## 目标与现状

基线 origin/main=1f3c211。用户提出的 12 项要求全部纳入本轮，交付包含 PR、rebase 合并、Windows x64 NSIS 和 MicroBin 下载校验，不运行 Actions。

代码核实：按钮与快捷键最终进入同一截图后端，但入口前置处理有差异；报错来自 ImageWindow 对隐藏、复用 WebView 的 CSS viewport/DPR 与原生布局的握手，不能据此认定捕获失败。继续核实具体根因并保留像素/身份/尺寸检查。选区当前没有蒙层，这是上一轮明确实现的行为，本轮恢复选区外变暗。贴图当前使用 contain 与原生窗口缩放，需修正默认显示比例并保持 PNG 原像素。原右键只有关闭菜单；标注工具被整体折叠，文字在工具栏输入，向量只支持追加而不能选择编辑。

## 用户可见行为

1. 主界面按钮、快捷键、托盘汇合到共享截图流程；允许不同来源元数据，不能维护两套捕获/显示逻辑。隐藏窗口握手使用已验证原生尺寸与稳定 WebView 比例，不能靠延长超时或放宽真实几何错误掩盖问题。
2. 框选时选区外显示半透明暗层，选区内保持原亮度；提交后原亮度图交接到结果窗，不把暗层烧入图片，不残留桌面蒙层。
3. 新贴图默认与截图选区相同物理像素比例；原图 PNG、Canvas backing 和导出维持原分辨率。滚轮主动缩放可改变显示比例，但不能重采样存储图。混合 DPI/负坐标保留校验。
4. 截图候选和贴图使用同一操作栏。贴图右键显示/隐藏该栏；移除原生“关闭”菜单路径。完成按钮为对勾：候选完成保持原关闭/按设置复制语义；贴图完成关闭贴图。Esc 保留对应完成/取消交互；双击已存在标注进入编辑，不再意外关闭贴图。
5. 设置新增“完成截图时复制到剪贴板”，默认 true，旧设置缺失字段迁移为 true。关闭后完成截图不写剪贴板；复制失败保留窗口和不复制完成的恢复入口。
6. 一级栏直接显示移动/选择、文字、形状、马赛克、撤销、重做、保存 PNG/JPG、贴图、完成图标。箭头/方框/椭圆收进同一个形状按钮的二级栏；文字二级栏仅字体、字号、颜色；形状二级栏含形状、线宽、颜色。移除一级复制和总“标注工具”按钮。
7. 一级栏不常驻文字说明；图标有 aria-label，hover/focus 显示提示。二级参数保留可访问名称；错误与输出反馈按需显示。
8. 文字选中后点击图片出现原位输入框，输入后确认/失焦落笔；Esc 取消当次文字。坐标与字体参数按原图像素计算。
9. 已有文字、箭头、方框、椭圆和马赛克可命中选择、拖动移动；双击文字继续输入，双击形状选择并调整对应参数。撤销/重做覆盖新增、移动和编辑。贴图后的标注保留可编辑对象，不能只留下无法编辑的扁平 PNG。原始底图、向量和渲染结果的身份、内存与生命周期需同步保护。

## 并行责任与集成

- capture agent：截图两个入口核实、选区暗层、DPI/贴图画质与相关几何回归；独占 SelectionWindow/SelectionOverlay/selection.css、对应测试及 core window/selection 测试。原生 image_window 和前端 ImageWindow 由主 agent 集成，提供具体补丁建议，避免同时写入。
- annotation agent：独占 AnnotationEditor.tsx、annotation.ts 及相关测试；新增共用 IconButton 如需要。实现平铺图标/二级工具、原位文字、选择移动/双击编辑、有界历史与可序列化编辑文档。主 agent 配合 ImageWindow 接口和 CSS。
- settings agent：独占 App.tsx/App.test.ts、contracts.ts、core config、native settings；实现新开关、默认/旧配置迁移、保存/恢复与相关测试。向主 agent 提供 close_image 读取设置所需接口。
- 主 agent：ImageWindow.tsx/test、image-window.css、native image_window/annotations 与 IPC/capability/build 清单、标注源图/文档在候选和贴图间的安全交接，SPEC/版本/验证记录、浏览器 QA 和完整交付。子 agent 不自行提交、推送、合并。

## 验证与证据边界

定点验证覆盖入口一致、隐藏 viewport/DPR、选区暗层、原物理像素贴图、旧设置默认和关闭不写剪贴板、图标栏/右键、原位文字、命中移动/双击编辑、撤销重做、贴图后文档保留、旧代/错误输入/内存预算与失败原子性。执行 Bun 类型/lint/格式/测试/构建、Rust core 测试和 Windows target clippy/交叉编译。Browser plugin not available，复用 Playwright 模拟 IPC 验证 125% DPI、常规窗口、小图贴图操作栏及无标注区域像素。

浏览器模拟不证明 Windows WebView2、系统剪贴板、混合 DPI 原生焦点与窗口位置。真机需按钮/快捷键交替截图、不同 DPI 屏幕、小字/细线对比、右键标注及完成开关、覆盖安装逐项验收。无 Windows/macOS 真机则明确保留该边界。构建必须来自最终合并 SHA，NSIS 完整性、提取 exe 字节一致、AMD64/GUI 和下载 SHA-256 均独立核实。安装包不自动签名或发布 release。

按 AGENTS 完成真实本地 Codex review；自动机器人合理间隔复查，确认无任务才记录 not_triggered。绑定 HEAD rebase merge，核实树/补丁等价，安全同步主检出，清理本任务 worktree/分支，保留发布验收证据。

## 实施核实

两个入口已共用 capture_region，无需再造捕获逻辑；本轮修复结果窗口显现/DPR握手，保留尺寸、session/generation与焦点校验。贴图默认以物理尺寸放置，右键展开/收起工具区保持原图矩形，layout-only变化不重复ready。已有对象在工具栏收起时也可直接拖移，双击先展开工具栏再编辑，空白仍拖动整个窗口。Portal按钮拦截pointerdown，避免React事件冒泡导致图片层捕获指针截走按钮点击。

源底图与当前向量文档由native按editor generation/pin label管理，提交先完整验证PNG及文档再替换渲染图；贴图继承源图和向量。向量只在当前会话保留，近期图片和磁盘文件为扁平格式。原生总内存预算计入底图及文档；历史只保存有界向量快照。

验证结果见[验证记录](../verification.md#v031-截图与贴图统一编辑2026-11-12)。Windows实际触发条件与视觉效果仍须真机确认。
