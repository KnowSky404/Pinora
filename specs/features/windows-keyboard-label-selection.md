# Windows Preview · 键盘轮选文字和编号 v1

分工基线 b2124a1，依赖[键盘放置 A1–A4](windows-keyboard-labels.md)。C2 / R2。连续放在中心的两项标注可能重叠，允许从最近一项向前逐个选回，再沿用已有的微调、撤销和属性编辑。不引入新的持久状态或全局快捷键。

| 验收项 | 画布焦点 | 候选过滤 | 选择与撤销 |
| --- | --- | --- | --- |
| V1 仅选择工具响应空格 | X | 0 | 0 |
| V2 跳过屏外和被遮盖内容 | X | X | 0 |
| V3 按层级轮选、移动和撤销 | 0 | X | X |
| V4 保留待应用修改和控件输入 | X | 0 | X |

- V1 按 V 进入选择工具时保留当前聚焦的所属画布。选择模式下在画布单按空格，从最新一项向下轮选文字或编号，抵达底部后回到最上方。其他工具的空格行为、Tab 顺序不变。有中英文操作提示。
- V2 只遍历绘制边界完全落在当前画布可见图像内的文字或编号。按复制标注的同一规则，若后续黑色遮盖或像素效果的边界与标注相交，跳过整条，属性框不得新载入其内容。常规文字或编号互相重叠时仍可轮选。无符合条件的项则保持原选择，不改变文档。
- V3 以当前选中对象为起点。若未选或已选非文字和编号，从最上方开始。只选择不写历史。复用属性栏、方向键 1 像素、Shift 10 像素、Esc 和撤销重做，移动后仍能继续轮选。
- V4 跟随鼠标切换选择的规则，先应用有效编辑，拒绝越过无效草稿或未应用的像素效果。控件焦点、输入法、拖动、修饰键和长按空格不触发轮选。选取过程中不复制、输出或传输。

High Priestess 对照 A1–A4 和现有 B21 流程识别缺口。Magician 在 pinora-transport 的 task/label-select-layer 独占 AnnotationLayer.cs 与新 LabelOrderTests.cs，交付 NextLabel(Mark? selected, Rect visible)。Chariot 在 pinora-settings 的 task/label-select-tests 独占新 KeyboardLabelSelectionTests.cs，按 V1–V4 使用现有输入路由验证。Emperor 在 pinora-label-select 的 feature/keyboard-label-selection 负责编辑器、提示、跨屏键盘焦点、文档和集成。各自以本地提交交接，失败时由 Emperor 顺序接续。Justice 只读核对远端与本地最终差异。
