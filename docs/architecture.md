# Windows Native 架构

```text
Pinora.App (WPF lifecycle, workflow, UI and Windows clipboard/WIC)
  ├─> Pinora.Platform.Windows (Win32 monitor, GDI, hotkey and positioning)
  └─> Pinora.Core (pixel geometry, budget and frame composition)
           ^
           └── Pinora.Platform.Windows also depends on Core
```

- `Pinora.Core` 使用 `net10.0`，只持有像素矩形、帧及合成规则，允许 Linux 执行测试和基准。核心禁止引用 UI、系统 API 或外网服务。
- `Pinora.Platform.Windows` 负责每屏枚举、Win32 热键、物理窗口定位和桌面采集。Win32 和 GDI 资源在线程内获取和释放，平台层返回托管帧，UI 不持有 HDC/HBITMAP。
- `Pinora.App` 组合实例生命周期、托盘和捕获会话。`Workflows` 负责调度、取消、合成与输出。`Presentation` 负责 WPF 窗、DIP 投影、冻结位图和交互。界面与用例采用单向事件，暂不为简单临时窗口增加设置工程或空 ViewModel。
- Core.Tests 只引用 Core，Windows.Tests 以 STA 调用真实 WPF 编码器及文件输出。Benchmarks 只引用 Core。包验证工具独立于应用进程。

一场会话启动时冻结每屏帧。背景任务生成冻结的 WPF 位图。每屏遮罩投影同一物理矩形。选择完成时关闭遮罩、执行像素裁剪，随后复制、保存或打开贴图。图像和贴图状态在进程内持有。显示变化及退出取消会话，帧随引用释放。当前捕获上限总计 4800 万像素，贴图同时上限 12 窗且 2400 万源像素。调优依据在 [ADR](decisions/0001-windows-native.md) 与 [性能规范](performance.md) 中。

当前无隐式写入、网络端点和凭据存储。显式保存流程使用同目录临时文件并在正常错误路径删除。异常进程终止可能遗留 `.pinora-*.tmp`，可在确认 Pinora 已退出后手动清除。剪贴板包含原始截图，受 Windows 剪贴板策略和用户同步设置管理。未来本地设置采用独立应用数据路径。外部图片导入需限制体积、解码尺寸与工作集。
