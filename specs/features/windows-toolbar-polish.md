# Windows 截图操作栏 · 可见性与拖动反馈

UX-R3 · 基线 `ec4746b` · 跨组件 C2，偏好持久化 R2。承接 [UX-R2](windows-global-toolbar.md) 的全局布局。图像和输出沿用物理像素，工具栏布局使用所在屏幕的 DIP。

| 需求 | 选中状态 | 布局可见性 | 设置与预览 | 运行时投影 | 视觉样式 | 验证 |
| --- | --- | --- | --- | --- | --- | --- |
| V1 拖动文字时提示与属性互斥 | X | 0 | 0 | 0 | X | X |
| V2 隐藏、恢复一级、二级与整组 | 0 | X | X | X | 0 | X |
| V3 缩放、收纳与键盘操作 | X | X | 0 | X | X | X |
| V4 分组、色彩与主次反馈 | 0 | 0 | X | X | X | X |
| V5 保存升级与回退 | 0 | X | X | 0 | 0 | X |

- V1 在截取区、贴图和独立编辑器反复选择、拖动、松开和取消。提示与属性由同一选中状态驱动，快捷键说明按需可查，错误可见。用合成图复验窄屏、125% 和多行情况。
- V2 位置与可见性分开保存。隐藏组只影响当前组内项，恢复后仍尊重子项的单独选择。编辑列表保留隐藏项，预览、普通和紧凑工具栏只呈现可见项，空组自动收起。取消和复制始终保留，贴图应用须可达。隐藏不禁用快捷键。
- V3 隐藏默认工具后保留当前绘制模式，下一次选工具仍互斥。短屏滚动、窄屏换行和紧凑菜单均需可用，选区尺寸标签避让浮栏。测试不同宽度和焦点切换。
- V4 参考 Apple [Toolbars](https://developer.apple.com/design/human-interface-guidelines/toolbars)、[Buttons](https://developer.apple.com/design/human-interface-guidelines/buttons) 和 [Menus](https://developer.apple.com/design/human-interface-guidelines/menus)。单色图标按逻辑分段，压低次要装饰，强调唯一的主要操作。聚焦、选中、禁用可区分，沿用 Windows 键盘与高对比度机制。保留用户已排好的顺序，避免动态重排。
- V5 v2 布局可选 hidden 字段只保存稳定 ID。无该字段时延续原布局。重置须保存后生效，取消不落盘。旧版可忽略新字段，旧版重新保存会丢失隐藏偏好。升级前备份 capture.json，回退时退出应用后还原。

## 分工与验收

- Emperor 在 next/windows-toolbar-polish 主工作树负责 V2–5 的 Core 契约、运行时、外观、测试与集成。V2 的 SetHidden / IsHidden 独立于 Place / Swap，Project(includeHidden: true) 供编辑列表使用。
- Magician 在 task/selection-layout（Pinora-Magician）独立负责 V1 SelectionSlot、EditorWindow.Selection 与回归测试。Chariot-1 在 task/toolbar-visibility（Pinora-Chariot1）依赖 Core 契约负责 V2、V5 的设置页、预览、键盘与测试。分支按提交串行集成。
- Justice 在主工作树只读独立验收 V1–5，复核持久化与最终差异。若并行受限则按上述顺序完成，独立审查仍保留。CI 与 Windows 11 真机体验分开记录。不变更发布流程，不合并或发布。
