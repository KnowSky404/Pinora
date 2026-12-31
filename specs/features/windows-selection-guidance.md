# Windows · 选区尺寸与操作提示 v1

实现基线 develop `dfed41b`，集成基线 `e1479741`。C2 / R1。冻结时的窗口预选与框选结果可能完全同宽同高。利用尺寸标签说明当前能做什么，省去额外浮层和新设置。

| 验收要求 | 会话阶段 | 焦点与动作 | 测量和布局 | 渲染与裁剪 |
| --- | --- | --- | --- | --- |
| G1 只有可单击的有效窗口预选提示单击或拖动 | X | 0 | X | 0 |
| G2 确认后的提示匹配当前 Enter 和备用操作，Tab、菜单、加载、精调或编辑时收起 | X | X | X | 0 |
| G3 尺寸相同也更新阶段，空间不足或与工具栏、会话通知冲突时只留尺寸 | X | 0 | X | X |
| G4 双语、跨屏与缩放下提示可辨，保留警告和输出原像素 | X | X | X | X |

会话决定预选与加载，操作栏窗口检验实际的默认目标。文案只跟随当前焦点和保存的 Enter 偏好。两者不反向修改输入路由。可用宽度和提示纳入测量缓存，不随每次鼠标移动创建新的文字。高对比度使用系统配色。窗口把当前操作提供给辅助技术，即使画面只能放下尺寸也能查到操作。辅助说明不含图像、窗口标题、尺寸或坐标，进入菜单或编辑时清空。只使用冻结帧的副本或合成图测试，不收集桌面内容。

通知与尺寸标签可能同时贴近屏幕边缘。OverlayWindow 在通知尺寸或操作栏位置改变时提供本屏占用范围。CaptureChromeLayout 依次寻找选区外、靠近通知或操作栏的空位。若只能紧靠两者放下尺寸，先放弃间距。极矮屏幕只剩侧边空位时，标签最后才横向移位。Emperor 在 pinora-preview 负责此调整及 CaptureChromeLayoutTests，另用实际 WPF 通知和尺寸边界检查遮挡与取消后的还原。

High Priestess 只读走查。Magician 在 pinora-selection 的 task/selection-guidance 独占 SelectionSession、OverlayWindow、SelectionSurface 和 SelectionGuidanceTests。交接后 Emperor 为 OverlayWindow 和 SelectionGuidanceTests 补充辅助说明与实测，在 ToolbarVisualTests 补充合成样图，在 pinora-preview 核对多屏、菜单与回放的交互。Justice 独立只读复核本地与远端 HEAD。测试窗口和真实 Windows 11 设备结论分开。
