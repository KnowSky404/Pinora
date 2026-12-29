# Windows Preview · 显示变化后保留暂停长图 v1

基线 570acf2，依赖滚动方向与容量 R1–4 和窗口归属 S1–4，C2 / R2。参考 Beta B04–05。仅在已暂停并显示至少两帧的预览时保留成果，布局变化后只能处理现有像素。采样中、普通选区和仅首帧时仍取消。不改变输出、权限、会话超时或存储。

| 验收项 | 布局状态 | 预览操作 | 工作区定位 |
| --- | --- | --- | --- |
| K1 至少两帧继续裁剪与导出 | X | X | 0 |
| K2 失效后不再采集或发送滚轮 | X | X | 0 |
| K3 预览保持可操作 | X | 0 | X |
| K4 退出、显式取消和超时 | X | X | 0 |

- K1 暂停时保留图像、当前裁边输入和计时。撤销不得少于两帧。撤销后的预览仍仅能处理保留内容，失效前的选区不计入区域历史，不沿用旧屏幕定位。
- K2 显示布局或工作区变化后单向进入只读像素状态。说明无法继续滚动，停用采集、模式和速度，移除继续滚动引导。强制触发按钮事件也不能继续。工作流二次把关。撤销和裁剪过程中重复通知不得取消已保护的结果。首帧和采样中仍按原行为取消。
- K3 以 DialogLayout 既有物理坐标约束复核当前屏幕工作区。重复通知不抢焦点、不重置闲置计时、不改裁边。覆盖同 DPI 断屏、负原点、最小尺寸，真实热插拔及最大化留作设备验收。
- K4 仍能取消、托盘退出，空闲 50 秒提示再等 10 秒放弃。没有后台留存或自动输出，F7 保留内容始终清除。

Magician 在 pinora-transport 的 task/scroll-review-layout 独占 ScrollReview.cs、DialogLayout.cs。ScrollReview.FinishOnly() 为 internal bool，首帧返回 false，至少两帧时限制操作并返回 true，既可在展示前也可在可见时重复调用。Chariot 在 pinora-settings 的 task/scroll-review-layout-tests 独占新增 ScrollLayoutTests.cs，覆盖 UI 边界。Emperor 在 pinora-scroll-recovery 的 feature/scroll-review-on-layout 负责工作流、状态、输出和带显示变更事件的集成测试。各自按本地提交交接，不能并行时由 Emperor 依次接续。Justice 只读独立复核。
