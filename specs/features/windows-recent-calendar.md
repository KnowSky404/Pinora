# Windows · 近期图片跨日历兼容 v1

基线 main 7e1d17f，C2 / R3。旧版索引、手动快照和自动暂存接受的本地日期可能超出用户日历范围。读取后筛选和重新打开均会格式化时间。沿用[日期搜索](../../docs/usage.md)示例，显示与搜索共用公历年月日和 24 小时制。

| 验收项 | 日期格式 | 筛选 | 持久化 |
| --- | --- | --- | --- |
| D1 支持合法日期 | X | 0 | 0 |
| D2 跨日历搜索 | X | X | 0 |
| D3 可重新打开 | X | X | X |

- D1 显式选择 ar-SA 的 UmAlQuraCalendar。2100 年的本地时间必须可显示，保留秒和本地时区，公历格式 yyyy-MM-dd HH:mm:ss。
- D2 在不同日历下按相同文本查到相同条目，不修改图片、名称、星标、时间、顺序或会话修订号。
- D3 合成旧版 PNG 和合法 Unix 毫秒索引可导入、筛选和重开。核对加密快照保留日期。源文件、时间戳编码、配额及缓存规则不变。

Magician 在 pinora-transport 的 task/recent-calendar-format 只改 RecentImages.cs。Chariot 在 pinora-settings 的 task/recent-calendar-tests 只新增 RecentCalendarTests.cs，覆盖 D1、D2 和窗口重开。Emperor 在 pinora-calendar 的 fix/recent-calendar 负责 ArchiveTests.cs、旧版对照、文档和双线集成。各自本地提交后交接。无法并行时由 Emperor 依次推进。Justice 只读复核实际差异与合并预览。
