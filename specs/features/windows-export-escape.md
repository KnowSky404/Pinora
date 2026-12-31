# Windows · 导出输入框的 Esc 键 v1

设计基线 develop `e097b503`，集成基线 `0de0703c`，C2 / R2。用 Esc 离开导出数值框时可能意外退出整次编辑。原位标注会回到未经遮盖的选区，下一次确认可能送出原始像素。Esc 本身不会复制。这次调整只进入 Preview。

| 验收项 | 组字与调色盘 | 焦点边界 | 画布与历史 | 输出 |
| --- | --- | --- | --- | --- |
| E1 导出区七个输入框中首个裸 Esc 仅回画布，长按不继续退出 | X | X | X | 0 |
| E2 独立及原位编辑都保留遮盖、参数和撤销记录，明确复制才输出 | 0 | X | X | X |
| E3 输入法与调色盘优先，回到画布后新按 Esc 沿用原有语义 | X | X | X | 0 |
| E4 无效参数留待修正，无法转移焦点时不关闭或输出 | 0 | X | X | X |

更新[导出字段与折线 D2](windows-export-field-focus.md) 中对 Esc 的约定，仅涉及圆角、边框、阴影、不透明度、边框色、阴影色与背景色输入框。增加一次主动按键以避免误退出，保留画布文字、标注属性、导出参数校验、按钮和贴图的原有操作。只跟踪已显示界面的本地输入事件，不安装系统钩子。

High Priestess 从用户流程定位。Magician 在 pinora-escape 的 task/export-field-escape 先交付 ExportEscapeTests，随后修改 EditorWindow 的 CanvasInput 与 Options。Emperor 在 pinora-preview 做旧版对照和集成，核对 D1–D3 及已选标注键盘规则。Justice 独立只读复核本地与远端 HEAD。
