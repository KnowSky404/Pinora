# Windows 双线开发与发布

## 先选目标分支

| 工作 | 从哪里切出 | PR 目标 | 允许的版本 |
| --- | --- | --- | --- |
| 当前正式版的文档和发布治理 | main → fix/* | main | 0.9.0 |
| 已发布版本的紧急补丁 | main → hotfix/* | main | 同一维护线的新 PATCH |
| 下一版功能与日常修复 | develop → feature/* 或 fix/* | develop | 0.10.0-alpha.N → beta.N |
| 下一版冻结与验收 | develop 的指定提交 → release/0.10 | release/0.10，最终 PR 到 main | 0.10.0-rc.N |

默认分支保留 main。长期只维护 main 和 develop。Alpha、Beta、RC、GA 是版本阶段，GA 使用无后缀版本。CI 产物、GitHub 草稿与公开发布各有独立的验收和授权。macOS 沿用自己的流程。

1. main 维护 [0.9.0 正式版](https://github.com/KnowSky404/Pinora/releases/tag/windows-v0.9.0)，develop 自 0.10.0-alpha.1 起使用独立 Preview 通道。不得从 develop 发布主线版本。文档和治理改动保留已发布版本与资产。
2. 小步提交，使用 Conventional Commits。PR 写明目标线、用户影响、版本理由、回退和同步计划。投向两条长期线和 release/* 的 PR 运行 Linux 与 Windows CI，按目标校验版本阶段。合并前核对实际 HEAD、本地与远端独立审查和 CI，变更后重验。短分支合并后再清理，保留未合入工作。
3. 先在最早受影响的维护线修复。把修复提交用 `git cherry-pick -x <sha>` 带到从 develop 切出的 fix/*，解决冲突后另开 PR，记录来源与测试。冻结线也受影响时单独同步。保留各线版本、日志和安装身份。仅适用于旧版的修复记录免同步原因。不要整线互合。
4. Beta 范围冻结、阻断项清零、上轮验收完成后，从明确的 develop SHA 切短期 release/X.Y，首个提交改为 X.Y.0-rc.1。复核与 main 的累计差异和修复覆盖。当前维护线完成交付后才允许该分支通过 PR 进入 main。不要用长期 develop 作为合并后自动删除的源分支。新 RC 必须在 main 重新取包验收。此时 develop 可开始下一 MINOR。GA 后不常驻同版本的 release 分支。
5. 使用仓库规则保护 main、develop，禁止删除和强推，要求 PR 以及 Linux core and Windows cross-build、Windows x64 tests and candidate 两项检查。启用前核查 GitHub 实际配置，工作流本身不能代替服务端保护。

## 版本、更新和回退

唯一版本源为 [PinoraVersion](../apps/windows/Directory.Build.props)。功能迭代递增 MINOR，兼容修复递增 PATCH，阶段内新候选递增 N，从 1 开始。日常 PR 可沿用当前开发版本。版本比较、历史例外和资产契约见[发布策略](windows-release-policy.md)和[分发说明](distribution.md)。

| 来源 | 标签示例 | 安装与更新 |
| --- | --- | --- |
| main | windows-v0.9.0-rc.1、windows-v0.9.0 | Pinora，沿用原有安装身份 |
| develop | windows-preview-v0.10.0-alpha.1 | Pinora Preview，独立安装和数据目录 |

旧 RC 只识别 windows-v 前缀。新 Alpha/Beta 使用独立前缀，禁止复用旧标签。预览必须领先 main 和两类历史记录。维护候选只和原 windows-v 历史比较，允许 0.10 预览期间发布 0.9 修复。历史 Tag、草稿和已发布资产均不可覆盖。Preview 转 RC 时手动安装 Pinora，数据和凭据不自动复制。

## 从提交到交付

- 维护[分线变更记录](windows-changes.md)，按同线上一版本整理新增、修复、兼容性、迁移和已知问题。附 PR、完整 SHA、CI run/attempt 和证据。跨线时不要直接采用 GitHub 自动选取的上一标签。
- 仅用目标分支当前 HEAD 的成功 push 或手动 Windows Native CI 完整包。PR 包只做开发验证。按[清单](verification.md)记录真实 Windows 11 验收、三包 SHA-256 和 SHA256SUMS 文件摘要。提交、产物或重跑次数变化都重新核对，旧验收不自动继承。
- 仅 Owner 从最新 main 手动启动草稿工作流，选 candidate_branch。develop 仅提供指定 SHA 的版本元数据与已验证产物，CI 定义和固定运行时须与 main 一致。草稿作业使用 main 脚本，复查分支头、版本、历史、摘要。发布前再次核查目标 SHA、渠道、说明、签名状态和 Owner 授权。任何一项缺失均停止。禁止直接从标签或短分支发布。
- 回退使用同线 revert PR。已公开版本保留原记录，发更高编号修复。设备端先退出、备份本线数据，再按相同身份卸载并重装经验证的旧包。不要将新版设置直接覆盖回旧版。跨线异常先停用 Preview，验证原 Pinora 数据完整。

## 双线启用验收 · v1

基线 5dc35ee，C3 / R3。G1–G2 先进入 main，G3–G5 只进入 develop。具体交接 SHA、证据和未测项随两次 PR 记录。

| 验收项 | 分支与 CI | 发布预检 | 客户端渠道 | 安装与数据身份 | 版本源 |
| --- | --- | --- | --- | --- | --- |
| G1 拒绝错误目标阶段 | X | 0 | 0 | 0 | X |
| G2 预览不阻塞维护，拒绝错包 | X | X | 0 | 0 | X |
| G3 更新不越过用户选择 | 0 | 0 | X | 0 | X |
| G4 共存且卸载互不影响 | 0 | 0 | 0 | X | X |
| G5 由同一基线得到两条可构建线 | X | 0 | 0 | 0 | X |

先确定版本源和标签，再并行实现更新与身份，最后在两个分支分别验证。独立安装增加磁盘用量，换来直接停用预览且无需迁移现有数据。

- Emperor 负责 G1/G2、G5，使用 Pinora 与 pin-alpha 工作树，独占工作流、Python、构建属性、清单、文档和集成。G5 依赖前四项。
- Magician 在 pin-channel 的 task/channel-routing 负责 G3，按 G2 标签约定交付更新检查、设置和测试。
- Chariot 在 pin-identity 的 task/preview-identity 负责 G4，按身份约定交付运行时、Inno、打包和冒烟测试。
- Justice 只读审查本地差异和 GitHub PR 实际 HEAD，不写文件。不可用时顺序推进无依赖工作，保留独立审查门禁。

## 0.9.0 RC2 安装兼容性 · v1

基线 main a0a9318，C2 / R3。Preview 已检查两个安装位置，RC1 只检查目标目录中的程序。在 Preview 先安装时，RC 仍能写入它的父目录、子目录或缺少程序的目录，导致 Preview 的升级与卸载保护阻止后续维护。RC2 只修复安装前检查，保留既有身份、启动行为与卸载恢复路径。

| 验收项 | 安装位置规范化 | Preview 登记校验 | 写入前拦截 | 隔离烟测 |
|---|---|---|---|---|
| I1 相同目录或任一侧为父目录均拒绝 | X | X | X | X |
| I2 链接绕行和无法核对的登记均拒绝 | X | X | X | X |
| I3 两种安装包在独立位置安装、重装、卸载，保留异线与非应用文件 | 0 | X | X | X |

先用模拟 Preview 登记、临时目录和两种安装包验证 I1–I3，再复验修复。Chariot 在 pinora-isolation-tests 的 task/rc2-isolation-tests 独占 scripts/test-windows-candidate.ps1。Emperor 在 pinora-main 的 fix/windows-preview-install-isolation 负责 Inno、版本、文档和集成。Justice 只读核对本地与远端 HEAD。已存在的嵌套安装先退出并备份，保留旧版 RC 自身卸载路径。真机测试另行记录。

## 双线真实安装包开发复核 v1

基线 8748a86。复杂度 C2，风险 R3。I1–I3 以模拟另一版登记验证路径边界。本轮在一次性 Windows Server runner 补双真实安装器回归。仅用于 DEV，不能替代 G4、Windows 11 PRE 或发布批准。只从 main 手动发起，不改现有 ci.yml、release.yml、版本、安装器或发布权限。

| 验收项 | 来源校验 | 安装顺序 | 版本与文件核对 | 卸载后启动 |
|---|---|---|---|---|
| C1 只运行已核验的包 | X | 0 | 0 | 0 |
| C2 两版安装互不覆盖 | X | X | X | 0 |
| C3 原位升级保留另一版 | 0 | X | X | 0 |
| C4 卸载一版后另一版仍可用 | 0 | 0 | X | X |

- C1 使用本仓库 main 和 develop 当前集成提交各一份 Windows Native CI 完整包。输入为运行编号与独立记录的 SHA256SUMS 摘要。可同时提供两个较旧的同线已合入版本作升级起点，只允许同分支祖先的成功 push，版本必须更早。拒绝 PR、跨仓库、错分支、错工作流、失效或多份归档、运行时变更及任意 URL。仅使用受审查的 main 脚本核对来源、完整包身份及摘要。下载凭据只交给准备步骤。执行安装器的步骤不注入令牌。
- C2 双向安装，轮换默认目录、自选兄弟目录、自包含和轻量版。核对每版独立登记、开始菜单目标、程序标识和启动。测试前已有安装或相关目录时停止。只使用全新的 GitHub 托管 Windows runner。
- C3 从指定旧版本原地升级或在未提供旧版本时覆盖重装，省略 /DIR。检查安装位置不变、版本、构建提交、部署模式以及无关标记文件。不得把同版本重装报告成跨版本升级。
- C4 每种安装顺序分别先卸载一版。只从本次已核验目录启动固定卸载器，不执行注册表命令。检查另一版登记、快捷方式目标、程序文件及标记未改，重新执行 --startup-smoke-test，最后卸载余下版本。失败停止，销毁一次性 runner。实际托盘同时运行、快捷键冲突、历史、登录项、凭据和用户数据仍需独立设备验收。

Emperor 在 pinora-main 的 fix/windows-channel-verification 负责调度、准备脚本、适用文档及集成。Magician 在 pinora-pair-tests 的 task/channel-pair-suite 独占 scripts/test-windows-channels.ps1。Chariot 在 pinora-pair-input 的 task/channel-pair-input 独占 scripts/test_channel_artifacts.py。共同接口为 scripts/channel_artifacts.py 的 prepare 与 extract，以及临时目录下的 selected.json。各自交接本地提交。High Priestess 只读比较实施方案，Justice 独立复核信任边界、失败路径及本地与远端 HEAD。
