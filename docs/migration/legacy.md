# Tauri 基线与恢复

基线是本次重构开始前核对的 `origin/main`，提交 [`1df2a5407d04df4bd9cc209a084ea61541417d9f`](https://github.com/KnowSky404/Pinora/tree/1df2a5407d04df4bd9cc209a084ea61541417d9f)。它是原生分支的祖先。最近稳定标签 `v0.7.0` 与预发布标签 `v0.7.1-pre.2` 对应已发布资产，保留各自原始提交。

在任何包含该历史的克隆中，用独立 worktree 恢复旧开发环境。

```sh
git fetch origin
git worktree add --detach ../Pinora-legacy 1df2a5407d04df4bd9cc209a084ea61541417d9f
```

在旧 worktree 阅读其开发指南与锁定的 Bun/Rust 版本。该 SHA 也是源码、UI 行为、测试、算法和旧安装器的迁移证据。已发布二进制通过 [GitHub Releases](https://github.com/KnowSky404/Pinora/releases) 获取。

## 数据与并存

旧版 ID 为 `com.knowsky404.pinora`，曾从 `uk.knowsky.pinora` 迁移。配置、标注偏好、截图暂存索引、锁文件、日志和远程服务凭据各有独立生命周期。原生包使用独立安装标识和目录。M1 后的本地工作流将设置保存在 `%LOCALAPPDATA%\Pinora Native\capture.json`。用户可选择旧 v1 文件导入兼容的截图热键、默认格式和 JPEG 质量，历史、分组和凭据留在旧版。[导入限制与恢复](windows-local.md)已保存的标准图片继续按普通文件使用。回退时退出并卸载 Native，再从旧 Release 启动所需版本。两个版本同时启动时相同截图快捷键可能被占用，可从 Native 托盘启动截图。

## 保留方案与回退顺序

- 继续保留现有 `v*` 标签及对应发布。用户回退优先使用稳定 `v0.7.0`，其提交为 `0a1fa1e26a906bbaa807ba4a636a52c062309422`。仅需复现 Windows 预发布差异时，用 `v0.7.1-pre.2`（`9367eb666beda8b1178bf0f749bf320a334a3bf0`）。
- 建议在 Owner 确认旧版维护计划后，以 `1df2a5407d04df4bd9cc209a084ea61541417d9f` 建立受保护的 `legacy/tauri`。若只需固定审计快照，可另行批准创建指向同一 SHA 的注释标签 `archive/tauri-baseline-2026-12-12`。归档标签避开旧工作流的 `v*` 触发模式。当前可用现有 Git 历史及已发布标签恢复。
- Native 源码的审计前回退点为 `16c7c03ded2c0f42a2d6667705a37cb4241b16ec`。文档合入后可通过回退该 PR 的提交撤销。应用回退先退出 Native，若用安装包则卸载，保留用户显式保存的截图。再安装或解压同渠道的旧版，按历史清单核对哈希，验证既有设置、历史及登录项。安装与回退真机结果待记录。
