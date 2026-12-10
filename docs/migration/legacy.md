# Tauri 基线与恢复

基线是本次重构开始前核对的 `origin/main`，提交 [`1df2a5407d04df4bd9cc209a084ea61541417d9f`](https://github.com/KnowSky404/Pinora/tree/1df2a5407d04df4bd9cc209a084ea61541417d9f)。它是原生分支的祖先，此次工作区另有本地 `legacy/tauri` 引用。最近稳定标签 `v0.7.0` 与预发布标签 `v0.7.1-pre.2` 对应已发布资产，保留各自原始提交。

在任何包含该历史的克隆中，用独立 worktree 恢复旧开发环境。

```sh
git fetch origin
git worktree add --detach ../Pinora-legacy 1df2a5407d04df4bd9cc209a084ea61541417d9f
```

在旧 worktree 阅读其开发指南与锁定的 Bun/Rust 版本。该 SHA 也是源码、UI 行为、测试、算法和旧安装器的迁移证据。已发布二进制通过 [GitHub Releases](https://github.com/KnowSky404/Pinora/releases) 获取。

## 数据与并存

旧版 ID 为 `com.knowsky404.pinora`，曾从 `uk.knowsky.pinora` 迁移。配置、标注偏好、截图暂存索引、锁文件、日志和远程服务凭据各有独立生命周期。Phase 0 原生包使用独立安装标识和目录，应用没有持久设置库。旧设置、历史索引、分组、快捷键和凭据不导入。已保存的标准图片继续按普通文件使用。回退时退出并卸载 Native，再从旧 Release 启动所需版本。两个版本同时启动时相同截图快捷键可能被占用，可从 Native 托盘启动截图。
