# Windows 原生操作栏与画布输入

UX-R1 · C2 / R2 · 基线 `0a5fea89ce92d1904d2ec8cb46abb95564af1f7e`。本版取代 [TL](windows-two-level-toolbar.md) 的固定分类、分段排序和全一级默认。保留快捷键、撤销、输出确认、本机处理和设置保存边界。仅改 Windows，不改安装、版本、服务及 macOS。

## 现场与交互决策

源码核实发现，设置已有可点预览，但 ToolbarLayout.Normalize 按固有 Segment 重排，二级按 Group 回填，空组没有入口。截图只认识捕获动作。EditorWindow.SelectTool 与 Begin 依赖上方 LabelText，使用者必须先移开视线填字。目标是从选区直接拿到工具，打开设置就能看到最终位置，手不必在落点与操作栏间往返。

| 需求 | DP1 稳定命令与有序位置 | DP2 兼容读取 | DP3 场景投影与分发 | DP4 可视草稿 | DP5 画布输入 |
| --- | --- | --- | --- | --- | --- |
| UX1 同类默认与任意换组、排序 | X | 0 | 0 | 0 | 0 |
| UX2 保留旧配置和可撤销重置 | X | X | 0 | X | 0 |
| UX3 选区直达，四种实栏与窄屏可用 | X | 0 | X | 0 | 0 |
| UX4 预览定位、可视移动、键盘可达 | X | 0 | X | X | 0 |
| UX5 点图输入文字和连续编号 | 0 | 0 | X | 0 | X |

命令能力与位置分离。投影只读，实际操作和设置预览共享顺序，避免窗口宽度反写配置。菜单与动作混排，支持两层。保留退出、完成、放大镜及面板开关的安全位置。菜单名固定，菜单内可放任意可配置命令。入口多时使用单层紧凑菜单，恢复宽度后回到用户顺序。

## 验收与分工

- UX1/2/3 · Emperor 在 Pinora 的 feat/windows-flexible-toolbar-input 负责 Core、兼容、投影、实栏、分发、对应测试、集成与文档。默认标注下含椭圆，可提到一级、移进保存、与入口交换，重启位置不变。支持 Alpha、PRE 和 v1，非法记录局部回退。显式保存生效，取消和自动记忆样式不提交布局。选区选工具直接在本次标注启用，不改变偏好。完整/紧凑各命令唯一，不误触输出。
- UX4 · Chariot-1 在 chariot-1 的 task/windows-layout-settings 依赖 UX1/3 接口，只写 PreferencesWindow.Toolbar*.cs、PreferencesWindow.xaml、ToolbarSettingsTests。支持点击预览、移入任意空/非空组、提级、组与命令混排、子项排序、键盘和重置，预览无副作用。
- UX5 · Magician 在 magician 的 task/windows-canvas-input 独立修改 EditorWindow.xaml(.cs)、EditorWindow.Selection.cs、画布输入分部、InlineAnnotation.cs、AnnotationLayer.cs、Ui.cs、EditingTests 与新增输入测试。点击即在该图像位置聚焦输入，Enter 提交、Esc 取消、空白文字忽略，编号点击即预览，说明可空，下一点连续编号。草稿与输出、切换、撤销、IME、贴图、缩放和跨屏焦点分别验证。
- Justice 在 Pinora 只读，按原始需求独立制定判据，并复审集成的实际 HEAD、持久化及回退。各实现者提交独立补丁、证据和缺口，由 Emperor 串行集成。Linux 执行锁定还原、Release 交叉构建、Core 和脚本测试。Windows WPF 与 Windows 11 真机证据单列。
