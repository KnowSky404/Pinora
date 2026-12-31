# Windows · Esc、输入框与标注保护 v1

基线为主线 0.9.1-rc.5（`863fe60bfb1f2341ecaf164661cc51383115a299`）。C2 / R3。错误取消会丢失刚画好的遮盖，之后主动复制可能取到没有遮盖的原选区。这里只修正取消范围和同一次按键的重复触发，不增加存储或自动输出。

| 验收项 | 组字和色盘 | 字段焦点 | 按键状态 | 标注与输出 |
| --- | --- | --- | --- | --- |
| EF1 七个导出字段和绘图色值框中，首次单按 Esc 仅回到画布，保留输入及选项 | 0 | X | X | 0 |
| EF2 组字及颜色弹层优先处理。焦点转移失败也不清除无效输入或折线 | X | X | 0 | X |
| EF3 原位截图、独立编辑与贴图保留遮盖。用户明确复制后才输出黑色像素。取消输出可重试 | 0 | X | 0 | X |
| EF4 按着 Esc 时改变焦点、按下再松开 Shift，或先松开 Shift，均不继续退出。完全松开后可再次取消 | 0 | X | X | X |
| EF5 截图会话由编辑器返回，首次 Esc 后按 Ctrl+C 获取的合成图遮盖区中心为黑色，未退回原始桌面 | 0 | X | 0 | X |

先让输入法和弹层处理，再判断输入框。转移焦点会改变事件接收者，因此必须在这次 Esc 改变焦点前识别是否重复。保留文字与编号的单条取消、画布的再次取消和重试。原图、实际剪贴板和磁盘写入不能用编辑器内存状态代替，需在 Windows 11 按[设备清单](../../docs/verification.md)验证。

High Priestess 在 RC.5 走查风险。Magician 在 pinora-maint-escape 的 task/main-escape-tests 仅移植 ExportEscapeTests，在主线已有交互下替代 Preview 的导出摘要与跨屏导航。Emperor 在 pinora-main 的 hotfix/protect-field-escape 负责按键测试、修复、验证及文档。Justice 独立只读复核两个最终 HEAD 及完整差异。Preview 已有 [#332](https://github.com/KnowSky404/Pinora/pull/332) 与 [#335](https://github.com/KnowSky404/Pinora/pull/335) 的输入框返回逻辑，在此以独立 PR 回移连发修复。

Preview 以 develop `7059ed3cde5080dfa8151d0bd187183c6e53d176` 为基线，由 Emperor 在 pinora-preview 的 fix/sync-field-escape 从 [#346](https://github.com/KnowSky404/Pinora/pull/346) 合并提交 `369e2b22c87d05d1943d7eda855c158e1eb85adf` 单独拣选。保留预览版版本、导出摘要、画布切换与颜色错误反馈测试。Justice 独立只读复核。
