# Windows · 置顶贴图与截图交付窗口 v1

基线 main 98a4b60634f71e21242f8700eff58a8e093a4078，C2 / R2。RC10 已修复最大化贴图在截图后不能重新显示和工具栏抢焦点的问题。核查后续交付期间，已恢复且置顶的贴图会不会完整挡住无法退出的模态窗口。怀疑是现有窗口兼容性问题，必须先在 Windows 测试中复现。

| 验收项 | 窗口层级 | 弹窗期间可见性 | 退出恢复 |
| --- | --- | --- | --- |
| D1 编辑器可见可操作 | X | X | 0 |
| D2 保存及取消后能继续 | 0 | X | X |
| D3 保留原有贴图状态 | X | 0 | X |

- D1 调用实际 CaptureController.Deliver 和真实窗口。覆盖长图交付所用的 Edit、Save 取消及文件错误恢复。使用合成纯色置顶最大化贴图。通过原生 Z 序、物理交集及启用状态判断原贴图是否完整盖住编辑器。保持编辑器可用，禁止将编辑器设为永久置顶。
- D2 在另存回调中检查覆盖条件。覆盖确认使用原流程，无真实地址、文件覆盖、服务或剪贴板。失败时原有裁剪可继续使用。若证实遮挡，最小范围处理 CaptureController 交付的模态窗口和保存选择期间的可见性，复用既有贴图恢复路径。
- D3 保留原可见性、顺序、最大化、置顶和非激活还原语义。嵌套弹窗不得提前恢复，退出后不得重新显示已关闭贴图。编辑器成功新建的置顶贴图需处于旧贴图前，保留原有输入焦点。普通输出、授权规则、历史、内容、设置及安装行为不变。不引入新的输出操作或持久化状态。

High Priestess 只读定位。Chariot 在 pinora-settings 的 task/capture-dialog-visibility 只写新增的 CaptureDialogVisibilityTests.cs，负责 D1 原生层级复现与 D3 退出后状态。Magician 在 pinora-transport 的 task/capture-dialog-scope 只写 CaptureController.cs，负责 D1–D3 最小修复，独立提交，须先验证旧版再集成。Emperor 在 pinora-dialogs 的 fix/visible-capture-dialogs 负责 D2、集成、候选版本和说明。按本地提交交接，受阻时 Emperor 顺序接续。Justice 只读复审，若确认阻断须在 main 修复后单独同步 develop。
