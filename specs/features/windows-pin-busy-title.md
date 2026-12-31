# Windows · 贴图处理状态与输出 v1

定位基线 develop `a8cc15de`，集成基线 `e097b503`，C2 / R1。贴图无可见标题栏。窗口名称面向系统与辅助技术，正常标题过早返回会让用户误判处理进度。

| 验收项 | 操作生命周期 | 窗口名称 | 图像与取色 | 取消 |
| --- | --- | --- | --- | --- |
| B1 复制或变换期间缩放和锁定不覆盖忙标题 | X | X | 0 | 0 |
| B2 输出失败后恢复名称并可重试，关闭时不再更新 | X | X | 0 | X |
| B3 首次出现反色后的普通名称时已能交付当前像素 | X | X | X | 0 |
| B4 忙时不排队，松开再按 F2 读实际视口，原图不变 | X | 0 | X | 0 |

在 Run 结束时先清除忙标记，再刷新窗口名称。原位编辑不参与这个标题约定。保留原有复制、可见性和焦点条件。测试使用可控的等待任务、标题变化的同步观察和内存输出，无轮询重试、真实剪贴板或用户图像。

[合并后首次验证](https://github.com/KnowSky404/Pinora/actions/runs/52945158816/attempts/1) 中静止指针反色后只收到白色。原提交重跑通过。单次失败不足以断定唯一原因，另用可控事件证明忙状态与标题的先后关系，并保留原有静止指针用例。主线 F2 没有 Preview 的忙状态保护，本批不将窗口标题调整列入紧急维护补丁。

High Priestess 只读定位。Magician 在 pinora-busy 的 task/pin-busy-title 交付 PinWindow、PinFrameColorTests 和 PinCopyLifetimeTests。Emperor 在 pinora-preview 跑新旧对照并集成。Justice 只读复核本地与远端 HEAD。
