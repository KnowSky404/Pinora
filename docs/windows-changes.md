# Windows 分线变更记录

## main · 0.9.1-rc.6 · 维护候选，未发布

- [输入框返回与遮盖保护 EF1–EF5](../specs/features/windows-field-escape.md) 修复编辑参数或颜色时按 Esc 导致标注丢失的问题。一次 Esc 先返回画布，松开后才能继续取消。输入法和调色板优先。旧版使用者请在复制前确认仍能看见遮盖，并检查实际输出。
- 含 [#341](https://github.com/KnowSky404/Pinora/pull/341) 和前四个维护补丁。RC.5 为 `863fe60bfb1f2341ecaf164661cc51383115a299`，[CI 52966332391 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52966332391) 的清单 SHA-256 为 `fa806899ff7967c6c9d5e7a10067fdfd82e06cc9cebacc683acfe88edb2f8746`。
- 本次继续使用 0.9.1 PATCH，安装身份、配置、数据、运行时和更新方式不变。只验收 RC.6 合并后 main 的新提交与对应 CI 包。升级和回退前请单独备份本地数据。

## main · 0.9.1-rc.5 · 维护候选，未发布

- [先松修饰键时的输出和删除 O1–O6](../specs/features/windows-command-key-release.md) 修复普通截图和标注中按键未完全松开导致的意外复制、保存、贴图或删除。进出历史图片回放、关闭尺寸精调和切换菜单时同样有效。避免在贴图菜单里误复制原文。最近图片中的 Shift+Delete 也不会因先松开 Shift 而移除当前项。旧版请先松开字母键或删除键，再松开修饰键。
- 包含 [#338](https://github.com/KnowSky404/Pinora/pull/338) 的历史图片回放修复及此前三个维护补丁。RC.4 对应 `c9c8c33455835de5ae8987ff2210bcf5fce3cc66`，[CI 52962687985 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52962687985) 清单 SHA-256 为 `f1fa61126075cea36af6ecba69b1b8b0cf7274197a9e34dc9284b0cf90ef4f67`。
- 本轮继续使用 0.9.1 PATCH。安装身份、文件和设置格式不变。只验收本次合入 main 后的新包。

## main · 0.9.1-rc.4 · 维护候选，未发布

- [历史图片回放按键 H1–H4](../specs/features/windows-history-replay-keys.md) 修复 Ctrl+Q 或 Shift+Q 误快存历史图片、Ctrl+P 误贴图的问题。Ctrl+T 现在与按钮提示一致。使用旧版时请先按 Esc 离开回放再按其他组合键。
- 包含 [#327](https://github.com/KnowSky404/Pinora/pull/327)、[#323](https://github.com/KnowSky404/Pinora/pull/323) 和 [#320](https://github.com/KnowSky404/Pinora/pull/320)。上次维护候选 [RC.3](https://github.com/KnowSky404/Pinora/commit/bacf23c46fca86e6ddbe1d2a69971d452b22f4e9) 的合并提交为 `bacf23c46fca86e6ddbe1d2a69971d452b22f4e9`，[CI 52948524696 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52948524696) 清单 SHA-256 为 `8a77b88b3db70bc6912858e78ccd41b4b8d05d59b208b2bceaa27bb1452edc30`。
- 本次仅修改历史图片回放的按键处理。安装身份、运行时、存储和设置保持不变。请重新验收本次提交的完整包。

## main · 0.9.1-rc.3 · 维护候选，未发布

- [重做与待应用标注 H1–H4](../specs/features/windows-annotation-redo.md) 修复重做丢弃修改并让复制跳过效果确认的问题。两种快捷键和按钮行为一致。旧版调整效果后请勿直接重做。点「应用」会清空重做记录，处理完成后请检查效果再输出。敏感内容使用纯色遮盖并检查输出。
- 继承 [#323](https://github.com/KnowSky404/Pinora/pull/323) 和 [#320](https://github.com/KnowSky404/Pinora/pull/320)。RC.2 为 [`84ed826`](https://github.com/KnowSky404/Pinora/commit/84ed82657be39f2511c8f2ed6b24d0701c60d19c)，[CI 52943120648 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52943120648) 清单 SHA-256 为 `786d0fc6d7557e75223d7e50368b23771f0b6b240b7616746322e17f1761761c`。
- 继续使用 0.9.1 PATCH，安装身份、运行时、文件格式和设置不变。以新候选的完整包重新验收。

## main · 0.9.1-rc.2 · 维护候选，未发布

- [色卡与贴图方向保护 L1–L4](../specs/features/windows-pin-card-protection.md) 修复同色应用清空标注、无须恢复方向却失去编辑能力的问题。换色可能清空已有内容时，须先明确确认。
- 继承 [#320](https://github.com/KnowSky404/Pinora/pull/320) 的标注焦点保护。RC.1 为 [`5d8523c`](https://github.com/KnowSky404/Pinora/commit/5d8523cad493cf66fc5c91f458624ead3b86254b)，[CI 52938727097 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52938727097) 清单 SHA-256 为 `815bc55a45f65026cda4d5b9c88552d238c0c87f08867c69dcd17e779abf093a`。
- 相对 0.9.0 仅有兼容修复。保留安装身份、设置格式和运行时。使用新候选号并重新验收。旧版请先另存已标注的色卡，再编辑颜色。无需旋转或镜像时避免使用恢复方向。

## main · 0.9.1-rc.1 · 维护候选，未发布

- [标注属性与画布删除 A1–A4](../specs/features/windows-annotation-delete.md) 修复编辑属性时退格或 Delete 误删遮挡、随后 Enter 意外复制的风险。需要删除对象时，将焦点移回画布或使用垃圾桶按钮。
- 相对 0.9.0 仅有兼容修复，采用 PATCH，安装身份、设置、格式与运行时不变。真机验收待做。回退到 0.9.0 后，在属性区避免使用这两个键并在输出前核对遮挡。

## main · 0.9.0 · 正式版

[下载与发行说明](https://github.com/KnowSky404/Pinora/releases/tag/windows-v0.9.0) · [校验值与验收记录](wiki/Windows-090.md) · [RC.14 至正式版的变更](https://github.com/KnowSky404/Pinora/compare/windows-v0.9.0-rc.14...windows-v0.9.0)

- 以 [0.9.0-rc.14](https://github.com/KnowSky404/Pinora/releases/tag/windows-v0.9.0-rc.14) 为功能基线。原生 Windows 线首个无后缀版本沿用 0.9.0，程序源码仅移除版本号中的 `-rc.14`。安装身份、运行时、设置和历史格式不变。
- PRE.13 和 RC.14 可在「关于」中检查已发布的正式版，再手动下载同类包升级。正式版仅提示更新的正式版。与 Pinora Preview 的安装和数据保持独立。
- [定版 PR #314](https://github.com/KnowSky404/Pinora/pull/314) 合并为 [`d8fe5314ec49d894a00a3a04e832b64dae1f43bb`](https://github.com/KnowSky404/Pinora/commit/d8fe5314ec49d894a00a3a04e832b64dae1f43bb)。公开包来自 [CI 52677099399 第 1 次运行](https://github.com/KnowSky404/Pinora/actions/runs/52677099399/attempts/1)。应用和安装器未签名，安装前请核对正式版摘要。

## main · 0.9.0-rc.14 · 2026-12-30 预发布

[下载与发行说明](https://github.com/KnowSky404/Pinora/releases/tag/windows-v0.9.0-rc.14) · [真机反馈与文件摘要](wiki/Windows-RC14.md) · [完整变更](https://github.com/KnowSky404/Pinora/compare/windows-v0.8.0-pre.13...windows-v0.9.0-rc.14)

- RC.14 发布时原生 Windows 线尚无稳定版。以上一次公开的 0.8.0-pre.13 为兼容基线，新增统一操作栏布局、图上文字与步骤编辑、远程服务配置及样图测试，按 0.y.z 规则递增次版本。下方 RC.1–13 的修复随此版交付。
- 旧 PRE 的更新检查无法发现 RC。升级到正式版请看[安装指南](wiki/Installation.md)。安装身份和用户数据目录不变。与 Preview 分开安装，设置和凭据不自动迁移。应用和安装器未签名。
- [#306](https://github.com/KnowSky404/Pinora/pull/306) 修复近期图片中的日期超出系统日历范围时无法刷新和重开列表的问题。显示和搜索统一使用公历及本地时间。此前使用其他日历年份搜索的用户需改用公历年份。
- 保留 RC13 的样图测试保护，不改写索引或迁移快照。回退后若遇到超出日历范围的日期，请先使用公历再打开。
- 标签指向 [`2805c078b5cc1b75ab8bfcc9cf7d76a220635d96`](https://github.com/KnowSky404/Pinora/commit/2805c078b5cc1b75ab8bfcc9cf7d76a220635d96)。[发布工作流](https://github.com/KnowSky404/Pinora/actions/runs/52670218124)采用 [CI 52627801256 第 1 次运行](https://github.com/KnowSky404/Pinora/actions/runs/52627801256/attempts/1)的原包。

## main · 0.9.0-rc.13 · 未发布

- [#304](https://github.com/KnowSky404/Pinora/pull/304) 修复远程 OCR 测试样图时清空已有结果的问题。拒绝、取消、断网、匹配与不匹配均保留结果。更换模型、服务或密钥仍会清除旧结果。
- 保留 RC12 的当前帧取色。服务配置和凭据格式不变。旧版请在测试模型前先复制需要的文字。按新提交与归档重新验收。

## main · 0.9.0-rc.12 · 未发布

- [#303](https://github.com/KnowSky404/Pinora/pull/303) 修复贴图 F2 在指针静止时复制旧颜色并提示成功的问题。现在以当前帧和图内位置为准，移出可见图面后不写入。
- 保留 RC11 的交付窗口保护。安装、设置和文件格式不变。旧版请在复制前将鼠标移到当前图面内。按新提交与归档重新验收。

## main · 0.9.0-rc.11 · 未发布

- [#297](https://github.com/KnowSky404/Pinora/pull/297) 修复最大化置顶贴图挡住长图编辑、另存和失败恢复窗口的问题。打开交付窗口时暂时隐藏可见的置顶贴图，普通贴图继续显示，关闭后恢复原有层级。
- 保留 RC10 的最大化和非激活还原。安装、设置与文件格式不变。旧版可在截图前先隐藏置顶贴图。按新提交与归档重新验收。

## main · 0.9.0-rc.10 · 未发布

- [#291](https://github.com/KnowSky404/Pinora/pull/291) 修复最大化贴图隐藏后无法再显示、可能导致当前截图未交付的问题。截图恢复、显示全部和切换分组保留窗口状态。标注工具栏随贴图恢复时不抢焦点，按编号找回可主动选中目标。
- 保留 RC9 的同名文件保护。安装、设置和文件格式不变。旧版截图或隐藏前请先还原最大化贴图。已隐藏的贴图可在托盘菜单中重新排列。按新提交与归档重新验收。

## main · 0.9.0-rc.9 · 未发布

- [#289](https://github.com/KnowSky404/Pinora/pull/289) 修复另存图片和导出诊断日志可能覆盖其他进程刚创建的同名文件的问题。已有文件需明确确认，只对本次选定的路径有效。拒绝后可重选，快存仍自动避让。
- 保留 RC8 的折线草稿保护。安装、设置和文件格式不变。旧版本请在独占目录另存，避免并发写入。需按新提交和归档重新验收。

## main · 0.9.0-rc.8 · 未发布

- [#285](https://github.com/KnowSky404/Pinora/pull/285) 修复编辑导出样式时退格误删未提交的折线顶点、回车提前结束折线的问题。返回画布后仍可退格撤点、回车完成。
- 保留 RC7 的附件复查和关窗保护。安装、设置与数据不变。回退后请先在画布完成折线再修改输出样式。

## main · 0.9.0-rc.7 · 未发布

- [#283](https://github.com/KnowSky404/Pinora/pull/283) 修复 MicroBin 错把其他位置的分段内容当成 PNG 文件头的问题。关闭上传窗口时清空链接并停止提供复制操作。有回执时仍可单独复查，无需重新上传。只验证文件头，无法证明整张图片的内容或访问权限。
- 保留 RC6 的贴图复制留存保护。安装、设置与数据不变。若站点返回缺少范围信息的 206，请改用正确的分段或普通 200 响应。回退至旧版后，先独立核对文件再分享链接。

## main · 0.9.0-rc.6 · 未发布

- [#279](https://github.com/KnowSky404/Pinora/pull/279) 修复原位标注贴图时，复制结果可能加入近期图片、覆盖旧记录并写入自动暂存的问题。复制后可继续编辑，只有应用修改才改变原贴图。
- 保留 RC5 的标注按键保护。安装、设置、保存格式不变。已存在的历史与快照不自动删除。回退到 RC5 或更早版本时，请避免在贴图原位标注中使用复制按钮或 Ctrl+C。

## main · 0.9.0-rc.5 · 未发布

- [#267](https://github.com/KnowSky404/Pinora/pull/267) 修复在标注滑块上按 Enter 可能提前复制截图或将修改应用到贴图的问题。滑块上的 Enter 也不会结束折线或应用已选对象的修改。
- 保留 RC4 的清理与共存保护。仅调整按键处理，按新候选重新验收。安装、设置和保存格式不变。回退至旧版后，请避免在调节滑块时按 Enter。

## main · 0.9.0-rc.4 · 未发布

- 修复关闭或迁移自动暂存时，因旧目录无法读取而误报清理成功的问题。即使清理失败，关闭状态和已核验的新位置仍然生效。删除手动快照和贴图分组时也会区分文件缺失与位置异常。
- 保留 [#261](https://github.com/KnowSky404/Pinora/pull/261) 的滚动截图保护。按新候选编号复验。设置、格式和安装身份不变。之前遗留的文件不会自动清除，回退到 RC3 或更早版本时也请单独检查原目录。

## main · 0.9.0-rc.3 · 未发布

- 修复滚动截图首帧与后续采样可能来自不同窗口的问题。冻结前后、开始预览时均检查窗口归属，遇到替换或遮挡时请重新截图。分层、穿透和部分特殊合成窗口改用普通截图，避免采到浮窗下方的其他应用。
- 继承 [#247](https://github.com/KnowSky404/Pinora/pull/247) 的目录隔离和 [#254](https://github.com/KnowSky404/Pinora/pull/254) 的双线安装验证。应用行为改变，递增 RC 编号并重新验收。安装身份、文件格式和设置不变。回退至 RC2 时请避免滚动截图。
- 真机窗口遮挡、WGC、热插拔与升级仍待验。确认同一窗口不代表能识别窗口内部的标签页切换。

## main · 0.9.0-rc.2 · 未发布

- [#247](https://github.com/KnowSky404/Pinora/pull/247) 修复先安装 Preview 后，RC 可能占用其目录或写入子目录，导致 Preview 无法正常升级或卸载的问题。安装前检查默认目录、已登记目录、父子关系和目录联接。
- 沿用原安装身份、数据和卸载路径，不迁移任何文件。安装行为改变，递增 RC 编号并重新验收。旧版发生嵌套时，先备份两版数据，退出后先卸载原 RC，再检查 Preview。请勿整目录删除或覆盖。
- 增加[手动双线安装回归](distribution.md#双线安装与卸载回归)。由 main 核对两线独立的 CI 包，覆盖安装、升级或重装及先卸载任一版。应用、安装器和版本不变，集成后须按新 SHA 重新取包。

## main · 0.9.0-rc.1 · 未发布

- [#242](https://github.com/KnowSky404/Pinora/pull/242) 从 Beta 验收基线进入 RC。原安装标识与用户数据保持不变。
- 双线治理调整 CI、文档和发布预检。保留应用源码与安装器。治理后按新 SHA 重新取包，旧 Beta 真机结论仅作历史参考。

## develop · 0.10 预览线

Pinora Preview 独立安装和更新。版本、验收和发布进度见 [develop 分线记录](https://github.com/KnowSky404/Pinora/blob/develop/docs/windows-changes.md)。
