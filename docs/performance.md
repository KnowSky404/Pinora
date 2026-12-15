# 性能基准

CPU 裁剪基准以已冻结的合成图像运行，预热 5 次并采样 40 次。报告中位数、p95 和每次托管分配，覆盖 1080p 与两块 4K 显示器。它与屏幕读取、渲染或端到端耗时独立。

```sh
dotnet run --project apps/windows/benchmarks/Pinora.Benchmarks -c Release
```

在 Windows 11 x64 用 PerfView/ETW 捕获 `Pinora-Native`。采集 AppReady、DesktopFrozen、OverlayReady、SelectionReady、CopyCompleted、SaveCompleted 和 PinCreated。AppReady 从应用对象创建计时。冷/热启动从启动进程到 AppReady 用外部计时补全。OverlayReady 从捕获入口开始，以最后一块遮罩 ContentRendered 计时。SelectionReady 从首块遮罩 ContentRendered 到选区确认，包含实际鼠标操作时间。复制、保存和贴图阶段的事件计时从对应动作开始。只记录时长、数量以及失败 HRESULT。

```powershell
./scripts/sample-windows-process.ps1 -ProcessId (Get-Process Pinora).Id -Samples 120 |
    Export-Csv -NoTypeInformation pinora-process.csv
```

在同一设备记录系统 build、显示缩放与布局、电源模式、GPU/驱动、应用 SHA 及历史对照版本。输入用公开或合成画面。至少测量 10 次冷/热启动和 30 次截图，分别覆盖 1080p、单 4K 和混合 DPI 双屏。用 WPR/WPA 的 DWM/GPU Activity 检查遮罩拖动丢帧与提交延迟。比较空闲、持续截图、12 窗贴图及关闭后 GDI/USER/总句柄、工作集、私有字节与 CPU 曲线。记录受保护内容失败、取消、GPU/CPU 路径、异常，以及回到空闲后的趋势。

历史 Tauri 比较使用相同分辨率、输入、快捷键路径、硬件和采样口径。首期仅报告实际测量，性能门限待有可重现的 Windows 基线后确定。

## 第四阶段合成图像测量

Debian 13 x64，.NET 10.0.16，Release，按上方命令加 `--no-build` 运行各自已编译的版本。时间单位为毫秒，分配单位为字节每次。

| 提交 | 选区 | 中位数 | p95 | 托管分配 |
| --- | --- | ---: | ---: | ---: |
| 484766d | 1080p 整帧 | 7.75 | 31.84 | 8,295,828 |
| 44a7824 | 1080p 整帧 | 0.00 | — | 0 |
| 44a7824 | 1600 × 900 局部 | 1.47 | 21.59 | 5,760,076 |
| 484766d | 双 4K | 14.14 | 198.81 | 66,355,369 |
| 44a7824 | 双 4K | 14.30 | 46.95 | 66,355,272 |

0.00 表示低于显示精度。整帧命中复用路径时消除了像素副本。双屏中位数相近，尾延迟波动较大，需在相同 Windows 设备上复测。

## 静止滚动采样

上述基准还会将两份内容一致、地址不同的 1920 × 1080 BGRX 缓冲区交给 ScrollStitcher.Append。预热 10 次，采样 80 次，使用当前线程分配计数。Debian 13 x64、.NET 10.0.16 Release 下，同一脚本在 c1ca94b 的核心实现测得中位数 3.828 ms，每帧分配 8664 B。在 20d3d7b 测得 0.296 ms，每帧 0 B。单次测量只反映合成静止画面的拼接检查，不含系统采集、动画变化和 WPF 渲染。

先分块检查 RGB，忽略保留字节，内容一致时跳过行哈希。只在内容变化时计算候选拼接，重用前缀表，保留逐像素重叠校验、取消检查及不确定时拒绝拼接的逻辑。无裁剪时复用冻结预览，裁剪后仍独立复制。
