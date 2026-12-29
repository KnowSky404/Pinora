# Windows Preview · 逐帧预览与局部取色 v1

基线 a46b589，C2 / R2。B19、B25。Preview 的 GIF 逐帧预览、静态副本与整图缩略可在指针不动时换图。F2 应按当前显示像素取色，不依赖上次 MouseMove。保持原有 M、F2、F3 和 Escape 行为，不对每个视频帧轮询。

| 验收项 | 当前图像 | 指针位置 | 复制 |
| --- | --- | --- | --- |
| C1 换帧后读取新颜色 | X | X | X |
| C2 离开有效图像后不写入 | 0 | X | X |
| C3 保留格式和逐帧状态 | X | 0 | X |

- C1 用两帧纯色图，暂停后在图内按 M、F2、2、F2，指针不动也只按当前一帧复制一次。静态反色完成后检查同一位置。以 WPF 当前显示图为准，包括局部缩略和整图缩略，不回读桌面。
- C2 已有缓存颜色时，图像移开、位置无效或视图不可采样均不能复制上次颜色。关闭取色后不再写入。保持现有剪贴板失败提示。
- C3 保留 F3 选定格式、GIF 的帧位置与播放状态以及 Esc 退出。使用现有注入的 CopyText 和合成图像，不写系统剪贴板。只在窗口可见并有真实布局时测量，禁止改变系统鼠标位置。

High Priestess 只读定位。Magician 在 pinora-transport 的 task/pin-frame-color 独占 PinWindow.cs、PinWindow.Controls.cs。Chariot 在 pinora-settings 的 task/pin-frame-color-tests 只新增 PinFrameColorTests.cs，用实际焦点与窗口定位覆盖 GIF 的 C1、C2、C3。Emperor 在 pinora-pin-color 的 feature/pin-frame-color 负责静态反色和回退范围、旧版对照、文档与集成。以本地提交交接，受阻时由 Emperor 顺序接续。Justice 对本地及 GitHub 实际差异独立复核。
