# Windows Native 开发

安装 [global.json](../global.json) 固定的 .NET 10 SDK。Windows 开发机使用 Windows 11 x64（24H2 / Build 26100 起）。WPF 目标 `net10.0-windows10.0.26100.0` 指定 Windows API 基线，当前仅使用 Win32，无需发布 WinRT 投影程序集。运行目标为 `win-x64`，Windows Server 2025 用于 CI 构建和自动化。

```sh
# Linux
dotnet restore apps/windows/Pinora.sln -p:EnableWindowsTargeting=true --locked-mode
dotnet build apps/windows/Pinora.sln -p:EnableWindowsTargeting=true -c Release --no-restore
dotnet test apps/windows/tests/Pinora.Core.Tests -c Release --no-build
python3 -m unittest discover -s scripts -p 'test_*.py'
```

```powershell
# Windows
dotnet restore apps/windows/Pinora.sln --locked-mode
dotnet build apps/windows/Pinora.sln -c Release --no-restore
dotnet test apps/windows/Pinora.sln -c Release --no-build
dotnet run --project apps/windows/src/Pinora.App -c Release
```

NuGet 依赖变化使用同一 SDK 重新生成并审查锁文件。编译器告警视为错误。应用默认启动到系统托盘。[模块依赖](architecture.md)与[截图契约](../specs/features/region-capture.md)是后续迭代依据。

## CI 与候选

[Windows Native CI](../.github/workflows/ci.yml) 响应 PR、`main`/`next/**` push 和手动运行。Linux 对 Core 运行单测、Windows targeting 构建和分发规则测试。Windows runner 验证相同版本的 WPF 编译、核心/Windows 测试、两种安装包与 ZIP、安装内容和两种运行模式的进程启动。检查通过后上传保留 30 天的 Windows 候选，并提供仅含轻量安装器和校验清单的下载。

用 Windows PowerShell 7、Python 3.11+ 和 Inno Setup 7.1.1 在干净 Git 检出中重现候选。使用全新输出目录。

```powershell
$compilerDir = Join-Path $env:TEMP 'pinora-inno'
./scripts/install-inno.ps1 -Destination $compilerDir
./scripts/build-windows-candidate.ps1 -Compiler (Join-Path $compilerDir 'ISCC.exe')
./scripts/test-windows-candidate.ps1
```

烟测需要隔离 runner 或 VM，采用临时目录安装。正式设备测试与草稿批准流程见 [验收](verification.md)和[分发规范](distribution.md)。
