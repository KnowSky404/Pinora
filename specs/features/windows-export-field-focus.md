# Windows · 编辑导出样式时保护折线草稿 v1

基线 8df0d80，C2 / R2，B21。未完成的折线保有用户逐点输入的顶点。编辑导出数值时，退格不应误删最后一个顶点，回车不应提前提交折线。先用旧程序和真实 WPF 焦点检查是否丢失未提交内容。仅修正该输入边界。

| 验收项 | 输入框按键 | 折线草稿 | 输出回调 |
| --- | --- | --- | --- |
| D1 编辑数值不删点 | X | X | 0 |
| D2 输入回车不完成折线 | X | X | X |
| D3 回画布后仍能正常完成 | 0 | X | X |

- D1 在独立编辑器画三点折线，展开输出样式，分别将焦点置于圆角、边框、阴影、强度输入框。退格留给字段，顶点数和顺序不变，不能通过既有撤销历史误判成功。
- D2 上述字段和输出颜色文本框的 Enter 不提交折线。截图原位编辑也要保留草稿，不触发输出。保持画布文字、选中标注、输入法、颜色弹窗、滑块和 Esc 原有语义。
- D3 回到画布后，明确按退格仍撤回一个点，回车可完成折线，再次明确输出只执行一次。贴图仍不提供输出样式。使用合成图像和本地回调，不写剪贴板或文件。

后续 Preview 仅对导出面板七个输入框的首次 Esc 作出调整，详见[导出输入框的 Esc 键 E1–E4](windows-export-escape.md)。D1–D3 的折线和回车行为不变。

High Priestess 只读排查。Magician 在 pinora-transport 的 task/export-field-keys 独占 EditorWindow.CanvasInput.cs 和 EditorWindow.xaml.cs。Chariot 在 pinora-settings 的 task/export-field-tests 仅写 AnnotationSelectionTests.cs，覆盖独立编辑器 D1、D2 和回画布的确认。Emperor 在 pinora-poly-input 的 fix/annotation-export-input 负责原位回归、输出与 D3、旧版对照、文档和集成。各自以本地提交交接，不能并行时由 Emperor 顺序接续。Justice 独立复核本地和 GitHub 实际改动。
