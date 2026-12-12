# Windows Native 架构

```text
Pinora.App (WPF lifecycle, workflow, UI and Windows clipboard/WIC)
  ├─> Pinora.Platform.Windows (Win32 monitor, GDI, hotkey and positioning)
  └─> Pinora.Core (pixel geometry, budget and frame composition)

Pinora.Platform.Windows ──> Pinora.Core
```

- `Pinora.Core` 使用 `net10.0`，持有物理选区调整、帧及合成规则和版本化截图设置，允许 Linux 执行测试和基准。核心禁止引用 UI、系统 API 或外网服务。
- `Pinora.Platform.Windows` 负责每屏枚举、Win32 热键、物理窗口定位、桌面采集和 WinRT OCR。Win32 和 GDI 资源在线程内获取和释放，平台层返回托管帧，UI 不持有 HDC/HBITMAP。
- `Pinora.App` 组合实例生命周期、托盘和捕获会话。`Workflows` 负责调度、取消、合成与输出。`Presentation` 负责 WPF 窗、DIP 投影、冻结位图和交互。界面与用例采用单向事件，暂不为简单临时窗口增加设置工程或空 ViewModel。
- Core.Tests 只引用 Core，Windows.Tests 以 STA 运行窗口、托盘、热键和输出测试。涉及真实桌面像素与遮罩的测试放入同一集合串行执行。Benchmarks 只引用 Core。包验证工具独立于应用进程。

启动捕获时，UI 线程隐藏贴图。工作线程枚举显示器、等待桌面合成、逐屏捕获并生成冻结的 WPF 位图，在屏幕之间检查取消。每屏遮罩和工具栏共用 `DisplayProjection`，先裁剪到屏幕物理边界、减去屏幕原点，再按该窗 DPI 投影到 DIP。窗口完成初次定位后，DPI 变化会取消会话。选择完成时关闭遮罩、执行像素裁剪，随后复制、保存或打开贴图。图像和贴图状态在进程内持有。选区阶段的显示变化会取消截图，已裁剪进入编辑器的图像可以继续编辑，帧随引用释放。当前捕获上限总计 4800 万像素，贴图同时上限 12 窗且 2400 万源像素。调优依据在 [ADR](decisions/0001-windows-native.md) 与 [性能规范](performance.md) 中。

当前无隐式写入、网络端点和凭据存储。显式保存流程使用同目录临时文件并在正常错误路径删除。异常进程终止可能遗留 `.pinora-*.tmp`，可在确认 Pinora 已退出后手动清除。剪贴板包含用户选择的原图或已合成截图，受 Windows 剪贴板策略和用户同步设置管理。显式保存的设置位于独立应用数据目录。外部图片导入需限制体积、解码尺寸与工作集。

贴图以冻结源图和独立的旋转、镜像、灰度、反色状态为依据。每次从原图在后台生成新 BGRA 位图，每窗仅允许一个变换或复制任务，关闭取消。2400 万像素限制计源图，变换期间还有当前显示图、两份临时像素缓冲和新显示图的开销。缩放按所在屏幕 DPI 换算，分组及窗口状态只保留在内存。

滚动采集用 Win32/DWM 验证选区被单个外部窗口完整覆盖。每次读选区前后检查 HWND、PID 和窗口边界，复用 DIB 获取与清理路径。显示布局变化取消。采样期间控制窗关闭，分段预览时无采样。第一帧来自选区冻结画面。后续帧仅保留上次视口与已确认的图像条带。用行哈希和 KMP 前缀表排除重复内容、双向歧义及少于四种行的重叠，逐像素复核 RGB，忽略 BGRX 保留字节。至少重叠 16 行且达到视口高度的四分之一。与旧版相比暂不启用噪声容差。预览与裁剪均在后台构建，输出复用编辑器。

导入只在用户点击托盘命令后触发。Win32 剪贴板在工作线程仅读取 image/gif、PNG、image/png 的有界内存块，复制后立即解锁并关闭，不反序列化对象。显式选定的文件以只读方式打开。后台用 WIC 指定解码器，输出冻结 BGRA 像素，销毁源流后再交给窗口。GIF 先检查块边界、逻辑画布、帧布局、帧数与预算，再按帧合成并处理恢复背景或前帧。延时小于 20 ms 按 100 ms 处理。UI 计时器只切换已解码位图，隐藏和关闭时停止。
