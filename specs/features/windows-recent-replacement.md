# Windows Preview · 最近图片顺序和替换确认 v1

基线 7b20992，C2 / R3。保护筛选外的历史和已开启的加密暂存。沿用 Legacy v0.7.1-pre.2 的 docs/specs/capture-workflow-recent-images.md 对记录顺序的要求。保留 Native 配额、启用方式、输出重用和磁盘格式。

| 验收项 | 记录顺序 | 确认提示 | 列表写入 |
| --- | --- | --- | --- |
| H1 时间相同或回拨仍按记录排序 | X | 0 | X |
| H2 列出替换范围与同步影响 | 0 | X | 0 |
| H3 取消、读取失败不动原列表 | 0 | X | X |
| H4 仅成功后按上限替换 | X | X | X |

- H1 最新与最早按 Entries 的正反顺序，筛选后不重新按时钟排序。时间戳仍可显示与搜索。维持像素排序和容量淘汰。确认 DPAPI 保存、恢复与时钟回拨。
- H2 恢复手动快照、导入旧版索引前明确来源、当前总数、其中星标数、被筛选隐藏数和数量上限，说明自动暂存开启后的同步。关闭非空会话记录也先确认。中英文可读，默认取消。不展示文件路径、标题、原图或凭据。不把选择的旧版索引写入系统最近文件。
- H3 确认前不读取图片。取消、损坏或在读取时关闭窗口都不可更改已有记录、筛选与修订号。关闭空会话记录时无需确认。
- H4 成功后清除筛选与排序，只保留最新的可容纳记录，名称和星标保留。沿用退出最近图片后的自动暂存写入，手动快照和旧版原文件独立保留。无新后台任务。

Magician 在 pinora-transport task/recent-order 独占 RecentImages.cs 和新增 RecentOrderTests.cs。Chariot 在 pinora-settings task/recent-replacement-tests 独占新增 RecentReplacementTests.cs。Emperor 在 pinora-recent feature/recent-restore-review 负责 RecentWindow、Ui、现有测试适配、存储和控件集成。测试契约为 RecentWindow.ConfirmAction（可选 Func<string,bool>，替换原有 ConfirmCapacity）和 Task Replace(bool importing, Func<CancellationToken, RecentImage[]> read)。各自仅本地提交交接，不能并行时由 Emperor 依次接续。Justice 只读独立复核。合并前在同步 RC4 清理修复后的 develop 验证。
