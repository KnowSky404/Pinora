# Windows · 历史回放的键盘提示 v1

集成基线 develop `078b6595`，C2 / R1。历史回放工具栏使用图标。旧的复制提示没有说明焦点对 Enter 的影响，键盘和辅助技术也无法直接获知当前可用的按法。

| 验收项 | 会话设置 | 按键过滤 | 名称与帮助 | 焦点及路由 |
| --- | --- | --- | --- | --- |
| K1 中英文 11 个图标顺序与动作不变，名称、标识和主键可由 UI Automation 读取 | 0 | 0 | X | X |
| K2 键盘聚焦可看帮助，含逗号和句号翻页、Ctrl+C 与 Enter 的触发条件 | 0 | 0 | X | X |
| K3 截图或剪贴板贴图已占用组合键时省略冲突按法，整图没有替代键时仍可点击 | X | X | X | 0 |
| K4 切换焦点不输出、保留裁剪，禁用翻页按钮随位置更新，按键行为沿用原有保护 | 0 | 0 | 0 | X |

只从传入的本实例已应用偏好中过滤按键。不探测其他进程、主线或操作系统的注册状态，不增加全局注册或新快捷键。筛选只决定如何显示和播报。见[回放按键](windows-history-replay-keys.md)和[先松修饰键时的输出和删除](windows-command-key-release.md)。

High Priestess 只读核对旧提示、焦点和中英文方案。Emperor 在 pinora-replay-labels 的 task/preview-replay-accessibility 维护 HistoryReplay、CommandIcon、SelectionSession 与旧测试的按钮标识。Magician 在 pinora-replay-label-tests 的 task/replay-label-tests 独立编写 ReplayAccessibilityTests。两者基于 8b91ff50，依赖既有回放快捷键保护和稳定按钮标识。Emperor 在 pinora-preview 集成并保留维护补丁的会话状态。Justice 只读独立复核本地和远端最终 HEAD。
