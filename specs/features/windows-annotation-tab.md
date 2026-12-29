# Windows Preview · 键盘往返贴图和原位标注工具栏 v1

分工基线 ab27dce，依赖[放置](windows-keyboard-labels.md)和[轮选](windows-keyboard-label-selection.md)。C2 / R2，关联 B21。贴图的画布和工具栏分属不同的 WPF 窗口，跨屏截图也只有一块遮罩包含工具栏。允许在这两种布局里从所属画布切换到工具栏。

| 验收项 | 焦点来源 | 工具栏导航 | 返回画布 |
| --- | --- | --- | --- |
| J1 正反向 Tab | X | X | 0 |
| J2 切换工具后回原屏 | X | 0 | X |
| J3 窄窗菜单与属性 | 0 | X | X |
| J4 输入框和拖动 | X | 0 | 0 |

- J1 仅当前编辑器所属画布获得键盘焦点且工具栏在另一个窗口时，按 Tab 或 Shift+Tab 将焦点移到工具区正向首个或反向末个可用控件。尊重 WPF 可见性、禁用项与顺序，不固定按钮名称。同窗原生导航保持。
- J2 保留出发画布。E 沿用展开或收起详情的行为，返回该画布，包括另一块屏幕。焦点刚转到副屏直接用 E 也不能跳回主屏。导航不改图像、不写入历史、不触发输出。
- J3 贴图可从画布进入宽窄工具栏，继续在工具、折叠菜单和属性中导航。沿用原有菜单 Esc 行为，回到画布后可放置文字、提交、选择和修改。入口测试只在起点建立画布焦点，中途走真实 WPF 按键路由与焦点导航。
- J4 保持文本框、滑块、弹窗、输入法和已有操作的按键语义。拖动、等待效果、不可用工具区、额外修饰键均不启动跨窗导航。无新全局快捷键。

High Priestess 只读定位双窗路径。Magician 在 pinora-transport 的 task/annotation-tab-route 独占 EditorWindow.xaml.cs 和 EditorWindow.Options.cs 的路由。Chariot 在 pinora-settings 的 task/annotation-tab-tests 独占新 AnnotationTabTests.cs 的贴图和同窗回归。Emperor 在 pinora-annotation-tab 的 feature/annotation-tab 处理跨屏测试、说明与集成，各以本地提交交接。并行不可用时由 Emperor 依次接续。Justice 只读复核最终差异。
