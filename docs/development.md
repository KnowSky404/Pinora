# 开发指南

## VPS 公共开发

使用 README 中的固定工具链与完整公共检查命令。`cargo test --locked` 默认只检查公共 crate；明确用 `-p pinora` 才会编译 GUI runtime，并需要当前 OS 的 Tauri 系统依赖。无图形 Linux 不执行截图/原生窗口测试：替代证据是公共几何/配置单测、浏览器 UI 验证、原生 CI 构建以及手工设备验收，四者分别记录。

```sh
pnpm format
cargo fmt --all
pnpm dev
ss -lntp 'sport = :1420'
```

远程开发临时目录、包管理器缓存、浏览器截图、Cargo target、Vite build 输出应配置到远程挂载存储。示例（先确认 mount 和空间，目录由调用者创建）：

```sh
export TMPDIR=/path/to/mounted/task-tmp
export TMP="$TMPDIR" TEMP="$TMPDIR"
export CARGO_TARGET_DIR=/path/to/mounted/pinora-target
pnpm install --frozen-lockfile --store-dir /path/to/mounted/pnpm-store
pnpm build --outDir /path/to/mounted/pinora-dist
```

原生打包时 Tauri 的 `frontendDist` 必须指向实际 Vite 输出。普通工作站/CI 使用默认 `dist/`，不要提交生成目录。如当前 pnpm 无法直接安装到远程 `node_modules`，可在挂载目录的独立安装目录复制 `package.json` 与锁文件、完成安装，再将项目的 `node_modules` 链接到该目录。不要把依赖复制回本地；不搬迁全局凭据、已有工具或应用数据。

## Windows / macOS

先按 Tauri 官方 prerequisites 安装本机依赖，使用 `pnpm tauri dev` 启动。macOS 授权对象可能是开发终端或打包后的 Pinora，请分别验证。窗口只有 UI 加载后才有功能；浏览器的 `isTauri()` 分支禁用全部原生操作。

修改 IPC 时同步检查 Rust serde 字段、`src/contracts.ts`、UI 调用和对应 capability / build manifest。新增平台功能先更新公共接口与状态记录，再实现 Adapter；不能返回空结果表示成功。

配置文件为对应系统应用配置目录中的 `settings.json`，仅在用户保存设置时写入。测试未知版本、损坏或冲突时使用独立测试目录，不要修改或删除真实配置。全局快捷键插件在主线程初始化，注册和注销从工作线程执行；不要在事件循环中阻塞等待这些操作。

图标来自仓库内的自有 SVG，修改后运行：

```sh
pnpm tauri icon src-tauri/icons/icon.svg --output src-tauri/icons
```

## CI 与凭据

`.github/workflows/ci.yml` 固定 Node、Rust、pnpm、runner 系列及 action SHA。Linux 不构建桌面依赖；Windows/macOS 执行 native clippy 和 Tauri bundle，使用 `--locked`。Intel 通过 macOS runner 编译 x86_64 target，不因此宣称在 Intel 硬件运行过。Hosted runner 镜像与 OS SDK 会随供应商更新，不承诺二进制逐字节一致。

推送前检查 `git diff --check`、公共检查与敏感文件；保持原子 Conventional Commit。不提交 `.env`、证书、密钥、个人截图；已有登录用于 GitHub 操作，不复制到项目。未来签名凭据只放 GitHub Secrets。默认没有签名、公证、发布或更新步骤。

通过 `gh run list --workflow ci.yml` 查看运行，再使用 `gh run view RUN_ID` 和 `gh run download RUN_ID -n ARTIFACT_NAME -D DEST` 获取内部包。不要用未经验证的旧运行给新提交背书。真机验收按 [验收清单](risks-and-acceptance.md) 记录 OS、版本、提交、屏幕组合及结果，避免提交包含私人内容的截图。
