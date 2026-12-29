# Windows · 原位标注滑块与 Enter v1

基线 4e3d62f，C2 / R3。按 B21 键盘路径验证一次无修饰 Enter 是否在用户调节线宽或马赛克强度时意外完成输出。RC4 已验证滑块触发了复制或贴图回调。RC5 只修复这一按键边界。测试只用合成位图和本地回调，禁止写入系统剪贴板。

| 验收项 | 滑块焦点 | 标注草稿 | 输出回调 |
| --- | --- | --- | --- |
| F1 调参不复制或应用贴图 | X | 0 | X |
| F2 未完成的标注保留 | X | X | 0 |
| F3 返回画布仍能正常完成 | 0 | X | X |

- F1 截图与贴图原位编辑中，Tab 到线宽或效果滑块后按 Enter，应留在控件，不复制、不提交整张贴图。用中英文界面和真实 WPF 键盘焦点触发两种回调，不能仅验证按键映射。
- F2 调节已选标注的宽度或效果时，不让滑块的 Enter 替用户应用、删除、结束当前标注或折线。方向键仍可调值。保留文本输入、输入法、颜色弹窗和快捷键优先级。
- F3 回到画布后，明确的 Enter 完成一次且仅一次复制或贴图应用。保留独立编辑器和其他按钮的行为，不改变默认输出策略。

Chariot 在 pinora-settings 的 task/annotation-focus-tests 独占新增 AnnotationFocusTests.cs，负责 F1 和 F3 对照。Magician 在 pinora-transport 的 task/annotation-focus 独占 EditorWindow.CanvasInput.cs 和 AnnotationSelectionTests.cs，负责共用按键边界与 F2。Emperor 在 pinora-slider 的 fix/annotation-slider-enter 先验证未修复应用，复核风险后整合、更新版本、文档和验证。各自提交交接，失败时由 Emperor 依次接续。Justice 对最终本地与远端实际差异只读复核。
