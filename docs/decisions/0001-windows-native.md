# ADR 0001 · Windows 原生应用与首版支持范围

采用平台独立的 monorepo。Windows 使用 C#、.NET 10 LTS 和 WPF。Phase 0 的交互窗口使用 WPF 渲染及命令式生命周期，独立的布局与状态供后续视图模型使用。托盘通过 .NET Windows Forms 的系统通知图标接入。领域代码无 WPF 依赖，Win32 放在 Windows 后端，.NET SDK 编译目标为 `net10.0-windows10.0.26100.0`。避免 crate/IPC/FFI 以及预先实施的跨平台运行时。

正式支持范围为处于服务期的 Windows 11 x64，最低 24H2 / Build 26100。这个产品下限采用 Windows 11 的主流版本及 .NET 10 Windows 支持矩阵，供后续 WGC/WinRT 验证及统一设备验收。它高于当前 GDI API 的技术下限。Windows SDK API 编译目标和 `SupportedOSPlatformVersion` 均为 10.0.26100.0，发布 RID 为 `win-x64`，安装器也采用同一最低 build。其他平台待独立评估。Windows Server runner 只作为编译、自动化与候选打包环境。

参考 [Microsoft .NET on Windows](https://learn.microsoft.com/en-us/dotnet/core/install/windows#supported-versions) 和 [Windows 11 release information](https://learn.microsoft.com/en-us/windows/release-health/windows11-release-information)。

未来 macOS 可独立采用 Swift、AppKit/SwiftUI、ScreenCaptureKit 和 Vision。可共享规范、品牌、测试样本和验收数据。

# ADR 0002 · Phase 0 屏幕捕获与物理坐标

Phase 0 用 Win32 GDI `BitBlt` 加 top-down 32 位 DIB 每屏冻结。该工程选择先建立无需 GPU 设备缓存或 WinRT ABI 桥接的可测底座。捕获在工作线程运行，DIB 同步并复制为托管 BGRX 缓冲后立刻释放 GDI 资源。按半开物理矩形合成选区，鼠标始末像素都纳入选区。WPF 在每屏 HWND 的当前 DPI 下投影到 DIP，跨屏空洞填黑。按会话串行。捕获前临时隐藏自有贴图并等待桌面合成，遮罩使用已经获得的画面。

代价是 CPU 回读、逐屏之间的帧时差、HDR/硬件叠加层/受保护内容约束，以及暂时不覆盖窗口单独采集。需在 Windows 11 测出延迟、峰值与兼容边界，随后以相同场景评估 Windows.Graphics.Capture + D3D11 staging。支持窗口捕获的后端更换不应改变选区与输出契约。OCR 与 Direct2D/DXGI 的引入按实际测量另决策。

# ADR 0003 · 原生候选与分发身份

一个 `win-x64` .NET 自包含多文件 publish 目录同时作为安装包和便携 ZIP 的输入。默认不启用单文件、AOT 或裁剪。Windows 候选由 setup、portable 和 SHA256SUMS 构成，独立于 macOS 及外部渠道，按 [分发规范](../distribution.md) 核验。安装标识和目录与旧 Tauri 隔离。Phase 0 使用手动批准的正式发布边界，候选 CI 权限仅为读取源码。正式发布留待设备验收和 Owner 授权。
