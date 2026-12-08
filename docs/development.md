# 开发与构建

安装 [.bun-version](../.bun-version) 和 [rust-toolchain.toml](../rust-toolchain.toml) 指定的版本。原生开发需要对应平台的 [Tauri 构建依赖](https://v2.tauri.app/start/prerequisites/)。公共校验可以在 Linux 上运行。

```sh
bash scripts/verify-pr.sh origin/main HEAD
bun run tauri dev
```

在对应平台本地构建候选包。

```sh
bun run tauri build --ci --target x86_64-pc-windows-msvc --bundles nsis -- --locked
bun run tauri build --ci --target aarch64-apple-darwin --bundles dmg -- --locked
```

发布入口、资产和校验由 [Desktop packages](../.github/workflows/release.yml) 定义。先确认源提交、发布授权、设备证据和回退方案。
