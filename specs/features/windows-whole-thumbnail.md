# Windows Preview · 一步整图缩略 v1

分工基线 2d7f33d，集成基线 a5db0f2，C2 / R2。恢复旧版 v0.7.1-pre.2 的整图缩略入口，保留 Native 的双击关闭、当前位置还原与局部输出约定。沿用现有贴图缩略长边设置，不新增存储或网络访问。

| 验收项 | 手势与菜单 | 位图复用 | 窗口尺寸 | 输出范围 |
| --- | --- | --- | --- | --- |
| T1 一步切换 | X | 0 | 0 | 0 |
| T2 整图免复制 | X | X | 0 | 0 |
| T3 小窗与锁定 | 0 | X | X | 0 |
| T4 局部输出 | X | X | 0 | X |

- T1 静态贴图的“图像与缩放”提供“整图缩略 · Shift+双击”。仅图面左键加单独 Shift 双击在正常态与整图缩略间切换。普通双击关闭、Ctrl 点选、Shift 拖动暂停吸附不变。局部缩略、取色、编辑、处理期间与动图播放或暂停时不执行切换。局部仍可显式恢复。
- T2 一步入口和“裁剪、缩略或精确尺寸”中按完整范围缩略都复用当前显示位图。整图转局部或反复局部缩略保留第一次的完整内容和恢复尺寸。局部像素不能因选择当前全范围升级为完整贴图。
- T3 整图缩略时按已保存的长边上限等比显示，原有小窗口不放大。移动、位置锁定、最大化和恢复沿用[当前屏幕恢复规则](windows-thumbnail-placement.md)。锁定大窗内首次滚轮缩放基于实际显示尺寸。适配低于 1% 或高于 1600% 时，仅允许朝常规范围逐步缩放，向外滚动保持原状。现有局部缩略的尺寸规则保持不变。
- T4 整图下复制、保存、快速保存、识别、扫码使用当前完整显示图，保留普通名称，隐藏重复的“另存完整贴图”。转为局部后五项输出只得选区，菜单明确范围。任意局部不能由整图快捷操作恢复。编辑、旋转和显式恢复整图继续使用原有入口。

Magician 在 pinora-transport 的 task/whole-pin-controls 独占 PinWindow.Controls.cs，提供 WholeThumbnail、CanToggleWholeThumbnail、ToggleWholeThumbnail() 和整图缩略尺寸逻辑。Chariot 在 pinora-settings 的 task/whole-pin-tests 独占 PinThumbnailPlacementTests.cs、PinThumbnailOutputTests.cs。Emperor 在 pinora-whole-thumbnail 的 feature/whole-pin-thumbnail 负责手势、标签、适应倍率、集成、文档及其余回归。按本地提交交接，委派失败则由 Emperor 顺序接续。Justice 对本地与远端最终差异做只读审查。
