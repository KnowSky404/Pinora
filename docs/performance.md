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

## Preview 跨屏裁剪与首次读回

[Windows Server 2025 对照运行](https://github.com/KnowSky404/Pinora/actions/runs/52564789773/job/162641067061)使用 4 个逻辑处理器、.NET 10、Release 和两块相邻的 3840 × 2160 合成 BGRX 帧。裁剪的 5 项测试通过。同轮另有 4 项托盘资源测试失败，见 [#264](https://github.com/KnowSky404/Pinora/pull/264)。两条路径在同一进程交替先后，各预热 5 次再测 40 次，计时外执行 GC。首次完整读回使用同一块预分配的输出数组。

| 7680 × 2160 | 建图中位数 / P95（ms） | 含首次读回中位数 / P95（ms） | 建图时调用线程托管分配（B） |
| --- | ---: | ---: | ---: |
| 完整数组合成后建图 | 20.050 / 32.577 | 22.857 / 35.400 | 66,355,944 |
| 直接写入已锁定的后缓冲 | 14.943 / 15.868 | 17.738 / 18.975 | 69,080 |

新版含工作线程及首次读回的进程托管分配平均为 69,201 B。WPF 的原生前后缓冲未计入托管分配，进程私有字节和设备响应仍须实测。CI 默认验证像素、取消与调用线程分配。可单独开启时延采样。

```powershell
$env:PINORA_CROP_BENCHMARK = '1'
try {
    dotnet test apps/windows/tests/Pinora.Windows.Tests -c Release --filter "FullyQualifiedName~Dual4KCrop" --logger "console;verbosity=detailed"
} finally {
    Remove-Item Env:PINORA_CROP_BENCHMARK
}
```

## 静止滚动采样

上述基准还会将两份内容一致、地址不同的 1920 × 1080 BGRX 缓冲区交给 ScrollStitcher.Append。预热 10 次，采样 80 次，使用当前线程分配计数。Debian 13 x64、.NET 10.0.16 Release 下，同一脚本在 c1ca94b 的核心实现测得中位数 3.828 ms，每帧分配 8664 B。在 20d3d7b 测得 0.296 ms，每帧 0 B。单次测量只反映合成静止画面的拼接检查，不含系统采集、动画变化和 WPF 渲染。

先分块检查 RGB，忽略保留字节，内容一致时跳过行哈希。只在内容变化时计算候选拼接，重用前缀表，保留逐像素重叠校验、取消检查及不确定时拒绝拼接的逻辑。无裁剪时复用冻结预览，裁剪后仍独立复制。

## 记录操作结束后的资源变化

在 PowerShell 7 使用上方采样命令。按默认间隔采样时，开头和结尾各保持空闲至少 5 秒。中间执行同一批操作，例如截取 10 张 4K 屏幕局部、给贴图添加和删除大面积模糊、应用后关闭编辑器。比较两版前确认最近图片、桌面回放、贴图数量与关闭后恢复记录一致。每种场景单独采样。

```powershell
python scripts/process_report.py pinora-process.csv --window 10
```

报告仅在本地输出各指标前后两个窗口的中位数、全程峰值和前后差值。内存单位为 MiB，CPU 为相对单核的百分比。两个窗口不允许重叠。若进程提前退出，先核对采样数和时长，缺少末尾空闲段的结果作废。分配器可能保留内存，单次差值不能用于判定泄漏。

## 第八阶段首轮测量

[Windows Server 2025 裁剪对照](https://github.com/KnowSky404/Pinora/actions/runs/49451232978) 使用应用树 `f3fdf9c` 和 1920 × 1080 合成画面，选区从 (100, 100) 开始，尺寸 1600 × 900。EditingTests.LargeCropAvoidsAnIntermediateManagedPixelArray 预热直接裁剪后，用 GC.GetAllocatedBytesForCurrentThread 各测一次。先合成再创建位图的路径分配 5,760,608 B，直接写入位图分配 760 B。此数值只覆盖当前线程的托管分配，不含 WPF 原生像素存储和屏幕采集，不代表端到端提速比例。

[托盘空闲抽样](https://github.com/KnowSky404/Pinora/actions/runs/49451526841) 使用 `25a55b3` 对应的 Release 构建。Windows Server 2025 干净 runner 正常启动 5 秒后，以 500 ms 间隔采集 60 次，实际 30.41 秒。首末各 10 次采样的工作集中位数分别为 87.77 和 87.70 MiB，私有字节为 24.88 和 24.76 MiB，句柄数为 483 和 481，GDI 对象数均为 19，USER 对象数为 21 和 20。单核 CPU 采样峰值在报告精度内为 0.00%。这是短时空闲基线，未操作截图或加载历史，仍需 Windows 11 真机对照与长时压力测试。

## 第八阶段稳定性复核

Windows 贴图变换使用一份完整输出数组和分行输入缓冲。以 1920 × 1080、每像素 4 字节为例，原来两个完整数组共 16,588,800 B。新输入每批 136 行，最后一批 128 行，两份数组合计 9,338,880 B，均不计对象头与原生位图。核心测试按逆向坐标逐像素核对四个旋转方向与镜像，Windows 测试另查最后一行的透明度和像素位置。

[中文压力测试](https://github.com/KnowSky404/Pinora/actions/runs/49454532395) 使用 Windows Server 2025、Release、合成 3840 × 2160 帧和关闭恢复缓存的 PinWindows。预热一轮再执行 60 轮，每轮生成 12 张独立的 800 × 450 局部图，逐张打开，批量隐藏、恢复、关闭并核对所有 HWND 已失效。每 10 轮记录关闭后测试进程私有字节，第 10–60 轮为 158.1、160.8、166.4、171.7、167.6、157.8 MiB。GDI 对象数维持 38，USER 对象数从预热后的 9 增到 13。另执行 3 组每组 30 次双遮罩取消，组末 GDI 和 USER 分别保持 138、33。数值来自测试宿主进程，不能直接与空闲托盘数据比较。

首轮诊断回收后仍有 12 个窗口对象可访问。将创建窗口和保存临时窗口数组的代码放入独立的非内联方法，待方法返回后再检查弱引用。[复测](https://github.com/KnowSky404/Pinora/actions/runs/49454865720) 在相同应用树上执行 1 轮预热和 60 轮操作，末轮私有字节 150.5 MiB。测试宿主排空调度队列并执行三次诊断回收后，存活贴图对象 0/732，私有字节 130.4 MiB，GDI 38、USER 14。应用本身没有强制回收。这个结果覆盖短时窗口生命周期，仍需在用户设备上观察长时间运行、历史缓存及 GIF 同时启用时的表现。

[贴图旋转回归](https://github.com/KnowSky404/Pinora/actions/runs/49454442705) 的单次当前线程托管分配为 9,339,464 B。统计不含预先构造的输入图及 WPF 原生内存。

## Beta 采样汇总

每个版本单独准备一份脱敏 CSV，首行为 `layout,stage,milliseconds`。布局用 `1080p`、`4k`、`mixed`。每行记录同一台设备一次测量，毫秒用十进制小数点。启动耗时由外部计时记录为 ColdStart、WarmStart，分别至少 10 次。ETW 提取 OverlayReady 每组至少 30 次，并覆盖 CopyCompleted、SaveCompleted、PinCreated。建议各动作也重复 30 次。原始跟踪文件不上传。

```powershell
Get-Content -LiteralPath .\timings.csv | python scripts/beta_latency.py
```

退出码 0 表示各组满足最低样本数，1 表示样本不足，2 表示格式异常。单组至少 20 次才显示最近秩 P95。另用 process_report.py 对照空闲与 12 窗关闭后的资源曲线。脚本不判断用户操作耗时、设备一致性或是否允许发布。

## 截图前的贴图排序

[Windows x64 合成对照](https://github.com/KnowSky404/Pinora/actions/runs/52578469170/job/162688807181)使用 f5bc27d 的临时测试，与同一进程中未跳过排序的实现比较。只有零张或一张贴图时跳过窗口层级查询。先预热 5 对，再交替先后顺序运行 40 对，每组连续调用 32 次。时间取每组平均微秒的第 20 和第 38 个顺序统计量，分配取调用线程平均托管字节。

| 额外合成窗口 | 已隐藏贴图 | 每次耗时中位数 μs | P95 μs | 分配 B |
| ---: | ---: | ---: | ---: | ---: |
| 0 | 0 | 7.781 → 0.141 | 14.216 → 0.169 | 4,800 → 48 |
| 0 | 1 | 8.656 → 0.166 | 14.884 → 0.278 | 5,120 → 104 |
| 64 | 0 | 25.253 → 0.131 | 38.625 → 0.166 | 22,488 → 48 |
| 64 | 1 | 24.481 → 0.175 | 40.112 → 0.206 | 22,808 → 104 |

只测截图前的排序与筛选，未隐藏可见窗口。额外窗口为测试自身创建，系统窗口仍在。完整截图还要检查滚动目标、采集画面和显示浮层，体感时延需在 Windows 11 设备上单独测量。

## 动图、整图缩略和关闭恢复缓存

[Windows Server 合成对照](https://github.com/KnowSky404/Pinora/actions/runs/52580537357/job/162696024586)在 c967f08 上独立运行一个 Release 测试宿主。预热 1 轮后连续 30 轮。每轮打开 6 张 320×180 的整图缩略与 6 张同尺寸双帧动图，隐藏、恢复并关闭。按逆序重开最近 10 张，比对原图与动图引用，重复隐藏、显示和关闭，核对旧句柄和快照失效。输入为合成帧，未执行 GIF 解码。

| 轮次 | 私有字节 MiB | 进程句柄 | GDI | USER |
| ---: | ---: | ---: | ---: | ---: |
| 预热 | 67.8 | 562 | 45 | 10 |
| 5 | 81.0 | 573 | 45 | 15 |
| 10 | 86.5 | 573 | 45 | 15 |
| 15 | 90.8 | 599 | 45 | 15 |
| 20 | 92.8 | 601 | 45 | 15 |
| 25 | 87.8 | 583 | 45 | 15 |
| 30 | 90.5 | 583 | 45 | 15 |

最后一轮结束后，测试排空调度队列并做诊断回收，682 个已关闭的窗口均不可达，372 个源首帧只剩最近 10 个。关闭缓存后再次回收，剩余 0 个。两次回收后进程句柄均为 561，GDI 45，USER 15。私有字节有明显预热波动，测量未覆盖真实用户桌面、长时运行或解码峰值。应用不执行强制回收。

常规测试只跑一轮，不采集弱引用存活数。在 Windows 的 PowerShell 中单独复测可用以下命令。

```powershell
$env:PINORA_PIN_STRESS = '1'
try {
    dotnet test apps/windows/tests/Pinora.Windows.Tests -c Release --filter "FullyQualifiedName~ClosedPinCacheRetainsMixedSources" --logger "console;verbosity=detailed"
} finally {
    Remove-Item Env:PINORA_PIN_STRESS
}
```

## 分离测试线程的资源开销

WPF 测试在新建的 STA 线程上执行，结束时在原线程关闭已有的调度器。比较资源趋势时应单独运行目标用例，避免将其他用例的线程开销计入应用。

[对照](https://github.com/KnowSky404/Pinora/actions/runs/52581918094/job/162700750989)和[修复后复测](https://github.com/KnowSky404/Pinora/actions/runs/52582894663/job/162704143799)均用 Windows x64 独立测试进程。每轮新建一个 STA 线程，打开 320 × 180 的合成贴图，等到调度队列空闲后关闭贴图。第 65 轮后执行三次诊断回收，再读取弱引用与进程计数。

| 测试线程退出方式 | 仍存活的窗口 | GDI 对象 | 进程句柄 | 私有内存 MiB |
| --- | ---: | ---: | ---: | ---: |
| 直接退出 | 65 | 265 | 1,064 | 135.1 |
| 对照用例主动关闭调度器 | 0 | 5 | 498 | 46.7 |
| 测试框架统一关闭调度器 | 0 | 5 | 496 | 43.4 |

复现可在单独检出目录使用上述两次运行的提交 `93caefa` 与 `1da36dd`，照对应 CI 的 `StaResourceProbe` 步骤运行。诊断回收仅用于检查引用存活情况。应用的贴图共用 UI 线程，长期占用需另测。

## Preview · 4K 无损 WebP 导出

[Windows x64 对照](https://github.com/KnowSky404/Pinora/actions/runs/52614247171/job/162812069589)使用 [dd95179 的临时夹具](https://github.com/KnowSky404/Pinora/blob/dd95179a9eb07eae5efd4393abb0815691b8bd04/apps/windows/tests/Pinora.Windows.Tests/WebpExportTests.cs)。同一进程、冻结的 3840 × 2160 合成图，预热 5 对后交替顺序测 40 对。两条路径共用预分配的输出流，每轮计时前执行诊断回收。分配取当前线程每次平均值，单位为字节。

| 输入 | 读取与编码 | 分配 | 中位耗时 | p95 |
| --- | --- | ---: | ---: | ---: |
| Bgr32 | 旧版整图 | 33,244,360 | 127.171 ms | 171.938 ms |
| Bgr32 | 分段 | 1,111,224 | 86.226 ms | 151.714 ms |
| Pbgra32 | 旧版整图 | 33,244,264 | 154.291 ms | 156.883 ms |
| Pbgra32 | 分段 | 1,111,224 | 78.633 ms | 80.506 ms |

[W1–W3](../specs/features/windows-webp-strips.md)限制每次编码的临时像素缓冲为 1 MiB。另有固定码流缓冲和少量框架对象。常规 CI 用 4K Bgr32 检查当前线程托管分配小于 2 MiB，另测三种输入格式与整图字节相同、越界与取消不覆盖旧文件。独立使用 libwebp 1.6.0 核对 24 个合成文件的 7,488,539 个像素，四通道一致，覆盖全部 16 种常量掩码。

这些数据不包含原图、输出流、WIC 原生分配、磁盘写入与窗口显示。Windows 11 设备仍需检查实际保存延迟、峰值和取消响应。
