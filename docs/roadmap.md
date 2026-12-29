# Pinora 路线图

Windows 当前迭代见 [Beta 工作清单与验收目标](windows-beta.md)。

| 阶段 | 交付重点及完成依据 |
| --- | --- |
| 0 · Windows Native 底座 | Tauri 审计、基线、ADR、Windows 11 x64 项目、托盘至区域截图与三项输出、自动测试、候选和性能设施。记录真机待测 |
| 1 · 基础截图 | 首先收敛 DPI/跨屏正确性和首帧延迟。验证 WGC/Direct3D 与窗口捕获。补足调整选区、窗口和 UIA、放大镜、取色、延时、历史区域及自定义热键 |
| 2 · 贴图 | 导入与剪贴板、缩放旋转翻转、透明度、穿透、颜色/文字、GIF、分组、栈序及恢复。验证多窗口资源 |
| 3 · 标注 | 数据模型、渲染、矩形椭圆线条箭头画笔文字、马赛克/模糊、样式、撤销重做、导出与合成。提取旧基线回归样例 |
| 4 · 扩展功能 | 滚动拼接、本地与远程 OCR、二维码/条码、翻译、图床、近期图片、输出格式/样式与设置，明确数据及网络边界 |
| 5 · 发行 | Windows 11 x64 设备覆盖、性能和稳定性阈值、签名/升级/安装验收、正式 GitHub Release，随后 Scoop |
| 6 · macOS Native | Windows 稳定后，独立规划 Swift、AppKit/SwiftUI、ScreenCaptureKit/Vision 和单独发布 |

具体行为、优先级与迁移取舍见[功能矩阵](migration/matrix.md)。
