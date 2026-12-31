# Windows · 标注时的全局快捷键冲突 v1

实现基线 develop `a06d1d8`，集成基线 `4c220f46`。C2 / R1。全局截图和从剪贴板贴图的快捷键可能优先触发。标注阶段保留可点击命令，省略冲突的快捷键。

| 验收项 | 已应用的全局绑定 | 按钮与帮助 | 菜单与替代按钮 | 当前标注说明 |
| --- | --- | --- | --- | --- |
| A1 复制、另存、快存、贴图和撤销省略冲突键，按钮功能不变 | X | X | 0 | 0 |
| A2 重做按 Ctrl+Y、Ctrl+Shift+Z 的顺序选择首个未分配键，无可用键时仍有命令 | X | X | 0 | 0 |
| A3 工具栏、分组、窄屏菜单与读屏同步。原位应用贴图的帮助保留 Enter | 0 | X | X | 0 |
| A4 取消直接另存后的状态说明读取按钮主键。普通操作和输入优先级不变 | 0 | X | 0 | 0 |
| A5 创建副本按钮和选择提示按同一规则说明 Ctrl+D | X | X | 0 | X |

按打开编辑器时已应用的全局配置保守过滤。全局键暂未注册成功时仍可能自动重试，因此不根据某一瞬间的系统注册结果重写提示。Enter 在草稿、焦点和宿主不同时存在不同语义，保留原位贴图的帮助，但不把它当作固定主键。沿用原有键盘路由，不添加钩子、系统探测或设置。

Magician 在 pinora-gesture 的 task/editor-gesture-conflicts 负责 EditorWindow、InlineAnnotation、Ui 的 EditMark 和 ToolbarShortcutTests。交接后 Emperor 在 pinora-preview 复用快捷键提示、补齐文档、验证和集成。Justice 独立只读复核本地与 GitHub 最终 HEAD。用合成画布检查控件、实际菜单与 UI Automation 属性。系统全局热键、物理键盘及读屏器需 Windows 11 现场验证。
