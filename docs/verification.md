# Windows 设备验收

## Windows 0.10.0-alpha.11 · 候选验收计划

[Preview Alpha.11 候选 P1–P5](../specs/features/windows-alpha-11.md) · [开发提交与 CI 记录](windows-alpha-11.md) · [使用指南](usage.md)

本次验证只使用版本 PR 合并后 develop 当前提交的完整 CI 归档。确认三个文件、SHA256SUMS、构建提交和执行次数。此页记录检查范围，最终合并提交与产物摘要写在版本 PR。实机验收另存到对应提交的验收记录。

1. 从 Alpha.10 按同类型升级，保持主线安装。检查托盘、更新来源、默认数据目录和快捷键占用，分别覆盖轻量、自包含安装和便携版。退出并备份后试同渠道回退。
2. 合成图框选、调尺寸和预设、进出回放、标注和取消另存。先松修饰键、退出输入框和移动焦点时，确认画布遮盖和剪贴板内容。核对导出像素、快存文件数、贴图数量与图库移除范围。
3. 在最近图片中切换记录状态、筛选、排序、星标、名称和实际像素。检查暂存加载失败与写入未同步时的提醒和清理确认。逐张本机识别，进入翻译后层层返回。用合成文本测试取消与失败，远程请求须在用户确认后才发出。
4. 用键盘和讲述人按中英文操作，检查主按钮焦点、按下状态、小窗口、混合缩放、多屏切换和输入法。复核贴图忙状态，关闭或取消后不残留窗口。继续执行下方各分项和安装、资源、隐私、兼容性检查。

**待实测。** CI 和合成样图仅作开发验证。记录受支持 Windows 11 x64 的版本、设备、环境、逐项实测、失败与未测项及负责人结论。切换提交或重打包后重新核验。

## Preview · 最近图片排序与选择

[G1–G4](../specs/features/windows-recent-selection.md) 的 Windows 11 真机验收待测。使用时间、名称和尺寸相同但内容不同的合成图，在最近图片中选中其中一张，打开实际像素并向下滚动，输入新名称但不保存。依次切换四种排序，核对原图、草稿、滚动位置和当前选择。再在筛选结果中多选、切换排序并贴图，核对次序与未选图片。取消全部选择后切换排序应保持空选。重置筛选后仍能使用首张图片。

M1 后新增选区调整、标注、导出、设置与 OCR 的[缺陷及现场清单](migration/windows-local.md)。下文保留历史候选记录。

## Preview · 本机翻译重试

[T1–T4](../specs/features/windows-translation-retry.md) 的 Windows 11 真机和真实本机服务验收待测。输入合成文本，完成首次翻译，选中跨行片段后重试。核对等待时的上次译文标签、取消和复制原文，再模拟超时、服务停止和恢复。确认失败后仅复制原选段，成功后复制新译文。修改任一翻译参数、关闭后重试，确认旧结果不会重现。

## Preview · 翻译原文检查

[I1–I4](../specs/features/windows-translation-input.md) 的 Windows 11 真机和受控服务验收待测。使用空白、中文与符号混排的合成原文，在 32768 和 32769 字节处核对提示、读屏说明与发送状态。空白或超限时不应进入发送确认。取消固定样例测试后核对状态。缩短原文后确认核对窗口列出完整范围。仅选一小段不改变字节数。

## Preview · 折线和输出快捷键

[P1–P4、B1](../specs/features/windows-annotation-keys.md) 在 Windows 11 真机待测。分别在跨屏截图、原位贴图和白板上单击三点，移开鼠标后按 V、点另一工具或从菜单切换。只保留三点，撤销一次应移除整条折线。再测一点换工具、颜色无效、历史容量已满、窄屏展开、退点、Esc 和中英提示。按住 Ctrl+C、Ctrl+S，复制失败或取消保存时不应自动再触发。松开重按可重试，文字输入中的复制应正常。

## Preview · 操作栏快捷键

[操作栏快捷键 S1–S4](../specs/features/windows-toolbar-shortcuts.md) 的 Windows 11 真机验收待测。框选后展开「保存与分享」，确认另存、快存在右侧显示 S、Q。开始标注后复查 Ctrl+S、Ctrl+Shift+S。再试白板和贴图原位标注。检查菜单缩到「更多」后保留列对齐，中文英文标题不会重复按键。听读屏器播报可用性、禁用说明及操作键，再核对 Esc、焦点、工具重排和实际输出。

## Preview · 贴图处理状态与输出

[贴图处理状态与输出 B1–B4](../specs/features/windows-pin-busy-title.md) 的 Windows 11 真机验收待测。用合成图观察窗口的辅助功能名称。复制还未完成时按 L 或 1 并重试取色，确认提示和名称仍对应处理中。完成后松开再按 F2 只复制一次。反色前后核对颜色。复查失败重试、关闭、最小化、指针离开图面及滚动条处的输出限制。

## Preview · 重做与待应用标注

[H1–H4](../specs/features/windows-annotation-redo.md) 的 Windows 11 真机验收待测。在白板、原位截图和贴图上分别选中合成图中的马赛克。调大色块或切换椭圆，保留当前控件焦点，按 Ctrl+Y 或 Ctrl+Shift+Z。核对参数、焦点和选择，点击复制后先返回编辑，检查无输出。再确认应用，与直接应用后的像素比较。分别测试有无历史记录、改回原值、普通重做、未提交文字、无效颜色、输入框内原生重做与折线撤点。另测跨屏轮选文字、折线换工具和长按输出，确认保护逻辑不影响已有行为。

## Preview · 选区尺寸与操作提示

[选区尺寸与操作提示 G1–G4](../specs/features/windows-selection-guidance.md) 的 Windows 11 真机验收待测。中英文悬停有效窗口，单击同一个框。检查提示从选窗变为当前 Enter 动作，两种完成偏好都要覆盖。禁用智能选窗、打开取色或回放时不提示单击选窗。按 Tab、打开菜单、精调、进入标注、跨屏拖动后核对焦点和尺寸。用 100%–200% 混合缩放、高对比与窄屏核对文字、原始输出和警告。结合讲述人检查窗口的帮助文字，核对菜单打开或开始编辑时不再提示操作键。整窗预选时按 Ctrl+F6，确认通知没有挡住尺寸标签。改到屏幕边缘再确认选区，复查通知换边。

## Preview · 回放来源提示

[回放来源提示 R1–R4](../specs/features/windows-replay-origin.md) 的 Windows 11 真机验收待测。在两台不同缩放的显示器上用合成图测试 Ctrl+F6 与 F7。按 E 标注再按 Esc 返回。在回放中按 F8 后重复操作。检查所有屏幕都能分辨来源和 F5 键。试一次滚动截图和一次清除后的 F7，核对警告旁仍有来源和 F5，改变选区后恢复常规提示。核对复制使用旧画面，F5 才重新冻结。检查实时画面没有回放标识。

## Preview · 导出输入框的 Esc 键

[导出输入框的 Esc 键 E1–E4](../specs/features/windows-export-escape.md) 的 Windows 11 真机验收待测。在独立编辑和截图原位标注中画黑色遮盖。展开导出样式，逐个聚焦圆角、边框、阴影、不透明度和三种颜色输入框，按住 Esc 确认只回到画布。检查草稿、历史与遮盖，手动复制核对黑色像素。再试折线、无效参数、中文组字、弹出调色盘和多屏窗口。回到画布后另按一次 Esc 应执行原有画布操作。

## Preview · 托盘命令可用性

[托盘命令可用性 U1–U4](../specs/features/windows-tray-availability.md) 的 Windows 11 真机验收待测。中英文和高对比度下，分别展开、最小化和关闭设置，再试区域截图、翻译、白板、导入与最近图片。切换到截图、长图和导入期间，检查「取消导入」、子菜单和延迟操作。菜单打开后进入忙碌，点击文件导入，再立即恢复空闲，原点击不应补执行。核对鼠标恢复、取消、定位上次快存和退出依然可达，冲突热键恢复后菜单和实际注册一致。

## Preview · 快捷键注册失败时的定位

[快捷键注册失败时的定位 H1–H4](../specs/features/windows-shortcut-registration.md) 的 Windows 11 真机验收待测。在独立测试账户中分开启动两个通道，固定其中一个已注册的截图键。在另一个通道为截图或贴图设置该组合，保留另一项可用。从其他设置页点保存。分别核对中英文动作、按键、焦点、原快捷键和未保存的延时设置。改键、禁用或释放注册后重试，再检查同一窗口设置重复键时的本地校验。

## Preview · 绘图颜色输入框的 Esc 键

[绘图颜色输入框的 Esc 键 P1–P4](../specs/features/windows-ink-escape.md) 的 Windows 11 真机验收待测。在独立编辑器、框选标注和贴图原位标注中先加黑色遮盖。打开绘图工具的自定义颜色输入框，分别试有效和无效色值。按住 Esc 不应退出编辑，检查原遮盖、颜色输入和未完成折线。测试调色盘、中文输入法与无法切换焦点。主动复制后核对遮盖像素，贴图原图仍可放弃或应用修改。

## Preview · 另存取消后的提示

[另存取消后的提示 C1–C4](../specs/features/windows-save-cancel-hint.md) 的 Windows 11 真机验收待测。框选后按 S 另存，取消对话框。检查原图仍在、没有文件和新增的最近图片记录，复制或重新保存一次应只有一次输出，PNG 像素应与原图一致。再分别把 Ctrl+C 和 Ctrl+S 用作全局组合键，确认只省略冲突提示。用已有编辑器、贴图和退出流程复查不会弹出第二个编辑器，记录中英文与系统保存对话框状态。

## Preview · 标注时的全局快捷键冲突

[标注时的全局快捷键冲突 A1–A5](../specs/features/windows-editor-shortcut-conflicts.md) 的 Windows 11 真机验收待测。分别将 Ctrl+C、Ctrl+S、Ctrl+Shift+S、Ctrl+T、Ctrl+Z 和 Ctrl+D 绑定到全局截图或贴图。正常、分组、窄屏菜单与读屏名称不再列出冲突组合，功能可点击。选中文字检查创建副本提示，回到画布应用贴图。轮流占用 Ctrl+Y 与 Ctrl+Shift+Z，再同时占用，核对重做的替代提示。复查取消另存时的状态提示。覆盖中英文、高缩放和实际注册失败场景。

## Preview · 加星和改名后的图库选择

[加星和改名后的图库选择 R1–R4](../specs/features/windows-recent-metadata-selection.md) 的 Windows 11 真机验收待测。单选大图，按实际像素查看并滚动，在名称框输入并选择部分草稿。两次切换星标，核对名称、选段与滚动位置。改名后仍保留预览。非连续多选加星、取消加星并批量贴图，核对顺序和上限。在「仅星标」中取消星标，或改名让图片离开当前结果，再按 Delete，确认相邻记录不受影响。

## Preview · 先松修饰键时的输出和删除

[先松修饰键时的输出和删除 O1–O6](../specs/features/windows-command-key-release.md) 的 Windows 11 真机验收待测。用合成图和空目录。框选按住 Ctrl+Q、Ctrl+P、Shift+C、Ctrl+Enter、Ctrl+空格，先松修饰键，保持动作键至少一个系统连发周期。换屏重选与切出再返回时，不应有新文件、贴图或剪贴板变化。核对普通保存和快存各只接受首次请求。

按 G 精调，分别在坐标输入框与收起下拉列表的预设名称框按住 Ctrl+Q，先松 Ctrl，按住 Q 用 Esc 返回。分别从选区按 Page Up 进入回放、从回放按 Esc 退出，切换时重复同样的松键顺序。检查预设的普通输入和下拉列表操作不变。确认不快存选区或整张旧图，松开 Q 再按可快存。在选区与标注菜单聚焦快存，按 Ctrl+Enter 先松 Ctrl，长按不触发，松开后新按一次生效。输出等待中松开 Ctrl+S，取消后第一次重新按下可再次另存。 预设框内复测中文组字和退出。标注的文字工具中按住 Shift+空格先松 Shift，不应进入画布输入，单按空格仍可输入。

标注时按住 Ctrl+Shift+C 或 Ctrl+Shift+T，先松 Shift，切换贴图工具栏和画布，未发生输出。选中纯色遮盖，依次按住 Shift+退格和 Shift+Delete 后先松 Shift。核对选中对象与导出像素。图库单选后以同一顺序测试删除。完全抬起后重新按下应正常工作。复验输入法组字、连续文字、调整尺寸、方向键、讲述人和真实多屏缩放。

在贴图右键菜单分别聚焦快存和二级菜单中的「复制原文」，图库则聚焦单选记录的「移除」。分别按 Ctrl+Enter、Shift+Enter 和带修饰键的空格，先松修饰键并长按。确认没有文件、剪贴板或记录变化。松开重按 Enter 应仅执行一次。只使用虚构文字测试覆盖原文，主动选择「复制原文」仍会复制包括遮盖处在内的全部文字。

## Preview · 历史图片回放按键

[历史图片回放按键 H1–H4](../specs/features/windows-history-replay-keys.md) 的 Windows 11 真机验收待测。开启临时会话，只使用两张不同尺寸的合成图，快存指向空目录。截图时按 Page Up 回放。默认整图和反向拖选后，试 Ctrl+Q、Shift+Q、Ctrl+P、Shift+C、Ctrl+Shift+C 和带修饰键的 Enter、空格。检查仍是同一选区，无新增文件、贴图或复制。按住 Ctrl+Q、Ctrl+P、Ctrl+Enter 或 Ctrl+空格时先松 Ctrl，长按不得产生动作。完全松开后再按一次，应恢复正常。分别按 Ctrl+T、Ctrl+C、Ctrl+S、Ctrl+Shift+S 核对选中范围和单次输出。另验拖选、按钮焦点、长按、输入法组字、有死键布局的重音组合、翻页、Ctrl+A 和 Esc 回到冻结画面。

## Preview · 从最近图片连续识别文字

[从最近图片连续识别文字 O1–O4](../specs/features/windows-recent-ocr-return.md) 的 Windows 11 真机验收待测。只使用合成图。在有筛选、非默认排序和未提交名称时，以实际像素滚动预览并识别，关闭子窗，检查焦点、选段和预览位置。换图继续，核对新结果不含上一次文字。分别试空结果、取消识别和打开翻译后逐层关闭。图库仍开放时从托盘退出，应提示先结束当前操作并保留子窗。正常关闭图库和取消整个会话均恢复贴图，随后可以退出。应用停止时不重显贴图。核对历史没有新增，复制、另存、编辑与贴图仍按原路径执行。

## Preview · 最近图片空状态与存储提示

[最近图片空状态与存储提示 V1–V4](../specs/features/windows-recent-empty-state.md) 的 Windows 11 真机验收待测。用简体中文和英文，在浅色、深色、高对比度及 540 × 480 小窗检查四种空状态。未开启时不自动勾选。开启后用合成图复制、保存或贴图。关闭重开仍可看到图片。取消停用或清空，核对列表和筛选保持不变。测试无匹配、未选择、暂存不可读及写入失败，恢复后核对当前提示。 写入挂起时再筛选到无匹配项并清除选择，窄窗口仍应显示暂存警告、匹配数及恢复方式。

## Preview · 自动暂存警示与清理确认

[自动暂存警示与清理确认 Q1–Q4](../specs/features/windows-cache-warning.md) 的 Windows 11 真机验收待测。只在隔离测试目录和新配置中用合成图模拟读失败、写入挂起。中英文 540 × 480 单选、多选、滚动以及筛选无匹配都应看得到风险与恢复方法。警示下初始视口不要只露出半个清空按钮。用 Tab 和 Shift+Tab 在上限与清空之间往返，放大后应看到整行。检查高对比度、讲述人和键盘焦点。取消缩容、清空、批量移除、快照恢复和旧版替换，核对筛选、名称和临时文件不变。恢复写权限后关闭窗口重试。检查退出与重启结果。忘记失效目录时，原文件应保留。

## Preview · 主按钮的键盘焦点

[主按钮的键盘焦点 F1–F4](../specs/features/windows-primary-focus.md) 的 Windows 11 真机验收待测。中英文切换浅色、深色以及系统高对比度，检查设置「开始截图」「保存」、图库「编辑」和测试配置「应用到草稿」。在边缘位置滚动、缩放，Tab 与 Shift+Tab 往返，焦点框清晰且不裁切，焦点与默认操作可分辨。分别移开鼠标和悬停，按住空格时文字与内圈仍可见，松开仅执行既有动作。使用合成图片及临时配置，不连接真实服务。

## Preview · 首次截图与入镜范围

[首次截图与入镜范围 S1–S4](../specs/features/windows-first-capture.md) 的 Windows 11 真机验收待测。分别用中文和英文，从托盘打开设置，在 540 × 360 与默认尺寸下检查「开始截图」和入镜说明，不滚动应能看全。核对高对比模式与讲述人、Tab 往返、录制与冲突定位。分别保存立即、5 秒延时，另留未保存的 17 秒草稿。用合成内容检查按钮和已注册截图键会截入设置窗口的可见部分，从托盘截图则会隐藏设置。核对倒计时取消、取消框选、草稿保留和保存行为。

## Preview · 设置中的版本标识

[设置中的版本标识 D1–D4](../specs/features/windows-settings-edition.md) 的 Windows 11 真机验收待测。并排打开两个版本，在 540 × 360 和默认尺寸下切换中英文。检查预览版侧栏的两行文字、十个导航项和键盘焦点，复查明暗和高对比度。打开「关于」，选择「仅正式版」。检查标识不变、帮助文字和讲述人说明一致，未主动查询。分别保存和取消，核对下次进入时的筛选和本机身份。

## Preview · 历史回放的键盘提示

[历史回放的键盘提示 K1–K4](../specs/features/windows-replay-accessibility.md) 的 Windows 11 真机验收待测。用两张合成图进入回放，切换中英文。在小窗口和混合缩放屏幕用 Tab、Shift+Tab 与讲述人检查 11 个图标，包含首尾禁用的翻页按钮。实际翻页、局部裁剪、回到整图，核对名称、提示、首选按键及 Enter 行为。分别把本实例全局快捷键设成 Ctrl+A、Ctrl+T、Ctrl+C、Ctrl+S、Ctrl+Shift+S，重开回放，确认提示省略冲突键，按钮仍可点击。恢复设置后再测一次。

## Preview · 输入框返回与遮盖保护

[RC.6 输入框返回与遮盖保护 EF1–EF5](../specs/features/windows-field-escape.md) 待 Windows 11 真机验收。用黑色遮盖合成白块，在绘图色值和导出输入框首次按 Esc，保持按键并按下再松开 Shift。核对原位标注、贴图和独立编辑的遮盖和草稿。明确复制后检查黑色像素。取消另存后重试，精调和菜单各退一层。松开 Esc 后再按可继续取消。

## Preview · 按住 F2 时的取色与重试

[按住 F2 时的取色与重试 FC1–FC6](../specs/features/windows-color-key-release.md) 的 Windows 11 真机验收待测。用合成色块在贴图和选区按 M 取色。按住 F2 并按下、松开 Ctrl，移动到另一色块，剪贴板不应更新。贴图复制或变换中按 F2，完成后继续按住，仍不得写入。用 Ctrl+F2 先松 Ctrl 复验，松开 F2 再按时读新颜色。另测剪贴板占用和释放、Ctrl+M、Ctrl+退格及图库的 Shift+F2。在选区、放大镜菜单和贴图里分别试 Ctrl+M，单按仍可切换放大镜、重选和改名，方向键连续移动可用。核对真实键盘、跨屏激活与输入法。

## Preview · 截图与标注快捷键

[K1–K4](../specs/features/windows-capture-guide.md) 的 Windows 11 真机、讲述人和新用户试用待验。在 540 × 360 和默认窗口大小下检查中英文、深浅色与高对比度。用键盘展开速查，滚动到最后一行，再收起，确认未丢失设置草稿。分别切换 Enter 和双击选区偏好，核对保存前后提示及真实截图行为。首次使用者应能独立完成一次复制、一次标注和一次重选。

## 色卡与贴图方向

在 Preview 上额外用 Shift 双击进入整图缩略，核对同色应用和恢复相同方向后缩略状态不变、仍输出原分辨率，恢复后可继续修改原有对象。

[L1–L4](../specs/features/windows-pin-card-protection.md) 的 Windows 11 真机验收待测。将 `#fff` 贴为色卡，按 E 添加遮盖后应用，缩略到不含遮盖的区域。分别用 `#FFFFFF` 与 `rgb(255,255,255)` 应用，检查原图、原文、区域和可编辑对象。恢复方向不应改变未旋转的贴图。另测镜像、旋转和灰度后恢复方向。

换色时核对中英文警告，直接按 Enter、取消、改动输入都不能清除已有内容。关闭重开合成色卡后再试，确认仍受保护。明确勾选后换色，检查新纯色、六种格式及原文。验证无标注的纯色卡可直接换色。在屏幕底边、125% 和 200% 缩放下展开警告，检查按钮可见或能滚动到达。用合成图，记录主题、缩放与键盘操作。

## 标注属性与画布删除

[A1–A4](../specs/features/windows-annotation-delete.md) 的 Windows 11 真机验收待测。请在截图、贴图和白板分别选中一项标注，聚焦效果滑块、椭圆选项或收起的角度列表，按 Delete、退格键。在滑块上再按 Enter，应保留对象、参数和焦点，不复制或应用贴图。回画布后明确删除、撤销和复制，检查遮挡区域。再核对垃圾桶、文字原生删除和折线退点。使用合成图，记录中英文、混合缩放和系统剪贴板结果。

## Phase 0 验收

本轮仅在 Debian 13 x64 复验候选资产。Windows 11 x64 真机验收逐项待执行。使用下方已核对的同一候选，记录测试日期、Windows edition／版本／build、CPU 架构、GPU 与驱动版本、显示器分辨率／刷新率／布局／缩放、HDR、运行时准备状态，以及每项结果和证据链接。每条记录绑定源 SHA、版本和实际使用的资产 SHA-256。

| 真机案例 | 通过条件 | PR #104 候选真机状态 |
| --- | --- | --- |
| 干净 Windows 11 x64（最低 24H2 / Build 26100） | 未预装 .NET Desktop Runtime 时，安装与解压 ZIP 均可启动。两者 tray 可见，退出后无进程，安装器卸载管理文件和快捷方式。旧 Tauri 和已保存图片仍可用 | 未验证 |
| 轻量安装器 | 在没有 x64 .NET 10 Desktop Runtime 的系统上提示依赖并停止。在装有 10.0.x 的设备上可安装、启动与卸载。从自包含版切换时先卸载旧版，清理已捆绑的运行时 | 未验证 |
| 双实例与热键 | 同会话仅一个 Pinora。占用 Ctrl+Shift+9 时托盘可发起。退出释放快捷键。高频触发仅有一套遮罩 | 未验证 |
| 捕获与取消 | 现代浏览器、普通桌面程序、普通视频与全屏应用捕获。Esc/右键/显示变化后无悬挂窗。单像素、全屏及反向框选准确 | 未验证 |
| 混合 DPI、多屏 | 100%/150%/200% 用例，屏放主屏左侧或上方，跨屏与空洞裁剪准确，无视觉位移 | 未验证 |
| 色彩与输出 | 用合成 RGB 方块比对 PNG 和剪贴板的尺寸、角落像素和通道。剪贴板占用和保存目录不可写时能够恢复 | 未验证 |
| 自身窗口与贴图 | 置顶、拖动、锁定后拖动标题栏与边缘、穿透后按编号单独取回、Ctrl+滚轮调不透明度、GIF 滚轮调速与 Shift 缩放、关闭，多贴图在截图中不出现并能恢复。不同 DPI 显示器之间移动，重复触发无残留窗口 | 未验证 |
| 资源与性能 | 使用[性能规范](performance.md)记录启动、响应、资源、连续截图和多贴图恢复。受保护内容、HDR、旋转和显示器切换分别记录 | 未验证 |
| 安装及回退 | 核对签名状态、SHA-256、独立安装目录、更新时退出。卸载不影响无关文件。用旧 Release 回退并检查原设置与已保存图像 | 未验证 |

## 原生骨架的 Windows 11 x64 复核

M0 后的骨架沿用上述九项设备清单。PR #104 的哈希属于历史候选。新构建需另记 run、实际检出 SHA 和包摘要。当前 Windows 11 x64 真机结果均为**未验证**。

1. 在普通权限的 24H2 设备上从托盘与物理键盘分别触发截图，重复触发只显示一组遮罩。预占热键后启动，确认托盘状态、截图与退出，释放后重启可用。
2. 副屏置于左侧或上方，分别用 100%／150%／200% 缩放。检查重叠窗口悬停与单击选窗、退格重选、双击复制，放大镜滚轮缩放、方向键微调后 F2 复制颜色。跨屏正反拖选，检查逐屏边缘、终点屏工具栏、单像素、空洞填黑和输出尺寸。对照合成色块核对通道。
3. 在拖选和等待输出选择时分别按 Esc、右键、切换缩放或拔插副屏。检查窗口释放、贴图恢复、重新截图和 UI 响应。高负载下按[性能规范](performance.md)采集首帧与资源曲线。

## PR #104 Windows 候选校验

2026-12-12 核对 PR #104 的通过记录。CI run `48919444241` 第 1 次尝试，PR head 为 `f74c20ea455488f1aa6ffa16a458f31169374b11`，Windows job 实际检出并构建 GitHub 生成的 PR 合并测试提交 `0fd7cdb51a11a3ee449266dcd718b5e47b580b02`。候选版本为 `0.8.0-native.2`，RID 为 `win-x64`，自包含运行时为 `10.0.16`。 [CI run](https://github.com/KnowSky404/Pinora/actions/runs/48919444241) · [Windows job](https://github.com/KnowSky404/Pinora/actions/runs/48919444241/job/150454671813)

完整归档 `pinora-windows-x64-1`（artifact ID `16592847677`，128,902,561 字节）已下载。归档 SHA-256 `e3f318f4a85ec6cdafd89e102b05cc9a98ee1e6acd6ca0ae59ff129167294a2f` 与 GitHub 记录一致。解包后以 `sha256sum --strict --check SHA256SUMS` 复验三个包，均通过。清单自身摘要也已记录，完整归档摘要覆盖清单字节。 [完整候选归档](https://github.com/KnowSky404/Pinora/actions/runs/48919444241/artifacts/16592847677)

| 文件 | 字节 | SHA-256 | 校验结果 |
| --- | ---: | --- | --- |
| `Pinora-0.8.0-native.2-windows-x64-portable.zip` | 73,846,292 | `8093e5c0d28d8726db01fec24a103943bc220c171c345fbad11f63624f999ce2` | 通过 |
| `Pinora-0.8.0-native.2-windows-x64-setup-lite.exe` | 2,961,728 | `4ad4a547136ffd7d75cfe9dd50e23f0221c8e9affb08bdb3f9e39bb7a2446f35` | 通过 |
| `Pinora-0.8.0-native.2-windows-x64-setup.exe` | 54,312,152 | `14194f27eafa79bdcf63af435f2307f63503181f6eccaa6d25e7d9deda67b547` | 通过 |
| `SHA256SUMS` | 338 | `a85bebced0323c0ba32a8df81875eecda8f6c1830ef748112ae6114e80294ffd` | 已记录 |

对同一解包目录执行分发契约验证，检查通过。便携包内记录的源 SHA、版本、RID 与运行时均匹配，同时检查了资产集合、Windows x64 PE、便携 ZIP CRC 和负载要求。

```sh
python3 scripts/distribution.py verify "$candidate_dir" --commit 0fd7cdb51a11a3ee449266dcd718b5e47b580b02
```

Windows runner 的两种安装器及便携版自动烟测已通过。页面顶部的真机项目仍待执行，安装回退与端到端性能也未验证。候选哈希复验已完成，P0 继续等待设备证据，M1 和发布门禁维持关闭。

## 验证记录

- Tauri 基线的 13 项 Python 测试与 scope shell 测试通过。
- Linux Debian 13 x64 锁定恢复与 Release 交叉编译通过，0 警告、0 错误。Core 测试 7 项通过，Windows 资产契约测试 9 项通过。WPF 和分发工作流分别通过源码编译、PowerShell 语法检查及 actionlint。
- 原生 Windows runner 验证范围为编译、WPF 编码/文件测试、打包和自动化启动/卸载。真机清单保留为发布前证据。

### Linux 核心性能

环境为 Debian 13 x64、Xeon Platinum 8573C（5 vCPU）、.NET Runtime 10.0.16 Release。每组 40 次采样。此处仅测量从已冻结的托管缓冲区裁剪，Windows 桌面延迟、GPU 路径和资源增长见真机清单。

| 场景 | 中位 | p95 | 托管分配 |
| --- | ---: | ---: | ---: |
| 1920 × 1080 | 4.30 ms | 17.50 ms | 8,294,828 B/次 |
| 两屏 3840 × 2160 合成 | 19.96 ms | 73.04 ms | 66,355,396 B/次 |

### 精确选区与取色（Windows 11 未验证）

在负原点与混合 DPI 桌面测试 Size 的五种比例、溢出、空洞、跨屏移动及 Esc 还原。循环 13 个裁剪后切换显示布局，检查区域失效。用纯色格图核对六种格式、屏幕边缘中心像素和剪贴板被占后的重试。代码回退点为 #106 合并提交 `6c2bd8b`。

### 贴图视图与管理（Windows 11 未验证）

在不同缩放的屏幕间移动贴图，比对实际像素、旋转后水平翻转、滤镜叠加、Ctrl+C 与原图。创建 12 窗，分组隔离后截图及取消，核对隐藏状态。断开副屏后用托盘取回，变换中关闭，观察工作集和句柄。回退点为 #107 的合并提交 `90542ab`。

### 标注效果与白板（Windows 11 未验证）

在 50%、100%、200% 预览下反向拖选矩形和椭圆，检查边缘、重叠、撤销、重做、取消和超限提示。确认编辑、贴图、保存和剪贴板输出一致。用黑字透明白板检查 PNG 透明度、JPEG 和 OCR 白底。重复关闭处理中窗口并复查句柄和工作集。回退点为 #108 的合并提交 `cc7c238`。

### 离线识别（Windows 11 未验证）

用旧版 QR、EAN-13、反色旋转 QR 以及同屏多码验证，另备其余八种格式的独立样本。验证无结果、超限、关闭后重试及剪贴板被占。断网检查中英混排、语言包缺失、词框与旋转文字。含网址结果仅供手工复制。回退点为 #109 合并提交 `49e26f3`。

### 滚动采集（Windows 11 未验证）

从 #110 合并点 `875582a` 继续。实测负坐标单屏选区、跨屏拒绝、手动与自动双向滚动、无变化暂停、单步撤销、无空位时隐藏实时预览、重复纹理、固定页眉、突然遮挡、窗口替换、显示器拔插、热键冲突和预览取消。检查编辑后像素与上下裁剪、连续多段内存峰值和退出后 GDI 回收。严格匹配会拒绝噪声或动态内容，需记录拒绝率。

### 文件导入与 GIF（Windows 11 未验证）

在 #111 的合并点 `210491d` 之后，验证文件访问被拒、格式伪装、输入超过 32 MiB、首帧回退、透明局部帧、有限循环、变速与暂停。用合成图验证剪贴板锁占用、原始动图与单帧跨应用粘贴。反复隐藏、截图与关闭，核对内存及计时器。扩展导入见下文。

### 快速保存（Windows 11 未验证）

以 #112 合并提交 `ab7beef` 为回退点。验证旧版配置无模板和带模板的导入预览，Unicode、重名、权限拒绝、目录联接、重定向、取消以及并发创建同名目标。核对快存的 JPEG 质量和 PNG 像素，验证成功及正常错误路径不残留临时文件。

### 本次会话的近期图片（Windows 11 未验证）

回退点为 #113 的合并提交 `8d21ad3`。确认默认关闭，开启后分别输出遮盖图、透明白板和上下裁剪后的长图。误关贴图后从列表重新贴图，检查未泄露裁剪行和原始标注。核对 OCR、扫码、失败和取消不会新增图片。验证移除、缩容、清空、关闭功能与退出重启不改旧库或已保存文件。

### 本机翻译（Windows 11 和真实模型未验证）

回退点为 #114 的合并提交 `e8b8d2f`。使用合成文字和模拟服务，检查打开窗口和切换语言不发请求、仅选区文字预填、无图像及凭据、手工发送、复制及清空。验证端口无效、服务未启动、重定向、响应截断、超限、延迟、取消、关闭与再试。检查退出后配置不保留，代理和外部服务未收到内容。真实模型的语言质量、端口占用和超时交互需另验，不使用私人图文。

### 截图热键录制（Windows 11 未验证）

回退点为 #115 的合并提交 `f1f6126`。验证录制、取消、失焦、重新打开、旧版快捷键导入和禁用。验证 F12 被拒绝、AltGr 与非美式布局、同一组合被其他应用占用、长按单次触发、写入失败后旧热键仍生效、退出释放。在启动时制造冲突，确认托盘仍可截图，释放冲突后重新保存可恢复。

## 窗口吸附和冻结画面（Windows 11 未验证）

回退点为 `2970dfe`。验证负坐标和不同 DPI 下相对尺寸、同名覆盖、跨屏保存与重放、保留后清除、刷新时取消、慢 UIA、被遮挡窗口、拖动抢占及放大镜边缘。真实应用控件树与设备切换待验。

## 文件、文字和色卡贴图（Windows 11 未验证）

回退点为 `13b8c55`。复验旧版 TGA 方向、调色板、坏包、预乘透明度、ICO 选帧、TIFF 首页、DIB 和纯文本原文。实机需核对资源管理器拖入、跨应用剪贴板、特殊字体和设备权限。

## 贴图窗口控制（Windows 11 未验证）

回退点为 `c3d2c4f`。测试负坐标吸附、恢复点击、托盘取回、单像素裁剪边缘、取消保留及关闭再贴。检查跨 DPI 拖动、实际点击落点、截图排除、分组切换的真实堆叠顺序和不同缩放下取色。

## 贴图快捷键、快存位置与登录启动（Windows 11 未验证）

回退点为 `a8b0e0d`。验证热键交换、任一注册失败后旧组合、托盘、保存失败和禁用。验证变量转义、不存在的目录、重解析点与权限。用隔离账户试装两个 Native 安装器及便携版，核验登录、系统禁用、异主条目保护和卸载。自动化只验证归属函数与候选烟测，不更改实际用户启动项。

## 进阶标注与输出样式（Windows 11 未验证）

回退点为 `dfb6b5c`。验证透明画布效果叠加、独立编号、旋转后擦除、边框尺寸、白底 JPEG、PNG/WebP 透明度及超限取消。以独立解码器核对 WebP 与输入像素，真实编辑交互与超长画布待验。

## WGC 与固定栏滚动截图（Windows 11 未验证）

回退点为 `50b9967`。验证 WGC 不支持、无硬件、超时、取消和显示变化，记录实际进入的路径。滚动回归含向上、向下、固定栏仅保留一次、1/64 和 2/64 像素列变动及重复区域。真实 HDR、旋转屏、混合 DPI 及动态页面仍待验。

## 本机加密历史快照（Windows 11 未验证）

回退点为 `4cb8706`。Windows 回归覆盖两张合成图、恢复截断、过量拒绝、取消、残留文件、密文篡改与清除。合成旧库覆盖越界路径、摘要不符与成功只读导入。待验磁盘满、跨账户拒绝、重启恢复及真实旧库。

## 远程 OCR 与远程翻译（Windows 11 未验证）

回退点为 `b78c52f`。模拟处理器检查 OCR 与文字请求隔离、无效地址、取消、过大正文与未完成结果。Windows 随机临时凭据检查隔离、轮换和删除。实机待验企业凭据策略、系统证书及经授权的真实服务。

## MicroBin 上传与回执（Windows 11 未验证）

回退点为 `4d610f7`。模拟服务覆盖三种认证、单次提交、回执注入、PNG 签名、迟到响应、只重查附件与剪贴板默认关闭。未向真实图床发送内容。实机待验兼容版本、站点策略、网络超时和剪贴板占用。

## 编辑器缩放与显示器切换

PR #126 增加 WPF 回归，模拟 100%、150%、200% 及双轴比例不同的 DPI 切换，核对三档显式缩放和回到 Fit。Windows 11 实机未验证。将像素网格截图在各档和混合 DPI 屏幕间移动，检查 100% 一对一显示、鼠标标注对位、导出尺寸及 Fit 适配。

## OCR 框选与翻译（Windows 11 真机待验）

核对混合 DPI 下适配和原图大小的反向框选、中文与英文断行、空选区禁用复制和翻译、按位置分列后粘贴。检查重新识别清除旧框选，翻译预填仅包含所选文字，发送前无网络访问，原文和译文分别复制选段，超出 32 KiB 禁用本机发送。

## 最近图片（Windows 11 真机待验）

在混合 DPI 下检查实际像素预览和缩略图。按尺寸、日期和操作组合搜索，排序后多选并取消移除，确认筛选外的记录保留。检查超限批量贴图没有新增窗口，清空会话不会删除快照。恢复快照后核对原始像素、时间与「已载入」标识。

## 设置中心（Windows 11 真机待验）

核对四页切换时保留草稿，互换含禁用的组合、同键提示、全局热键被占用后的回退，取消后旧值仍在。确认带延迟的截图、自动放大镜与 M 切换、关闭智能选窗后的 W 和 U、关闭双击复制后的 Enter。重启后复核，旧 v1 文件缺少新字段时行为不变。

### 设置文件兼容性复核

应用提交 `0da99894c3d4a8f58681077445828c6240f8ce5f`，基线 `6fdf13c857c38a45682c08e8c7531209c42599af`。[测试运行](https://github.com/KnowSky404/Pinora/actions/runs/49259550306) 使用相同源码，仅调整 CI 触发条件并去除安装包步骤。锁定依赖后运行 `dotnet build apps/windows/Pinora.sln -c Release --no-restore`、`dotnet test apps/windows/Pinora.sln -c Release --no-build` 及 `python -m unittest discover -s scripts -p 'test_*.py'`，核心 66 项、Windows 98 项、脚本 11 项通过。

另用独立 .NET 控制台程序在临时目录编译基线 CapturePreferences（仅重命名类型）并引用新核心程序集。基线写入 WebP、质量 78、延迟 7、Ctrl+Q 与 F19 以及示例目录，新版读取默认开关符合预期。枚举三个开关全部 8 种组合逐一保存，新版读取与写入一致，基线读回原有字段相等。JSON 仅新增三个布尔字段，无临时文件残留。旧版若再次保存将丢弃新开关，升级后恢复其默认值。未更改配置路径、旧版导入白名单、原子替换方式或登录启动行为。未接触用户真实设置。

## 贴图默认值、外观与工具记忆

- 基线 `cc9d2ee`（#131），应用及测试提交 `3bf1e6d2d9f34ce709e7058c875bcb25ed0edc7f`。[验证运行 49263372652](https://github.com/KnowSky404/Pinora/actions/runs/49263372652) 使用 `446e8b88eade9622b752fb4427cfc80d8f2cda8e`，应用和脚本目录与被测提交一致。临时工作流只运行编译和测试，未打包，产物数量为零。
- Linux 执行锁定还原、Release 交叉编译和核心测试。Windows x64 执行 `dotnet test apps/windows/Pinora.sln -c Release --no-build`，核心 69 项、Windows 102 项通过。两端脚本测试各 11 项通过。新增覆盖设置页保存与清除、贴图隔离与解锁、主题选择逻辑、标注切换和文件保护。
- 持久化专项复核采用独立临时控制台，编入基线 CapturePreferences 并引用被测核心库。旧文件默认值、三种主题与五个布尔选项的 96 种组合、旧版回读公共字段、损坏文件保留和正常写入后临时文件清理通过。样式只允许已知工具和有限范围的参数。关闭记忆不会自动写盘。旧版重存丢失新增字段及外部并发修改风险已记录在迁移说明。
- 待 Windows 11 24H2+ 真机检查。保持贴图开启，切换系统应用模式并检查托盘、菜单、贴图、历史和编辑器的对比度。在不同 DPI 的屏幕上验证实际像素、吸附和锁定。重启应用检查样式恢复与清除。自动化未验证真实系统主题变化事件和视觉效果。

## Windows 0.8.0-native.6 贴图与操作栏

- 代码 `aadc541819c72151e200a98d66c881d820ef3711`，对比 `17f8bc6`。本地 Release 交叉编译零警告，核心 71 项、Python 分发脚本 11 项通过。新增 Windows 用例覆盖连续恢复与缩容、边框样式、缩略比例、操作栏边缘约束及设置保存。
- 持久化独立复核使用基线配置类与当前核心库，验证缺省读取、旧文件样式保存及 120 组对齐、数量、尺寸、线型双向读写，无临时文件残留。样式自动保存允许旧版缺省字段并拒绝未知字段。贴图缓存仅在进程内，取消保留和退出清空。调低上限不可恢复已淘汰项。
- 预览版仅面向 Windows x64，沿用四项资产契约和既有安装器。真机待验包括多屏 DPI 下左右贴边、缩略图还原、连续恢复动画与文字贴图、从 native.2 升级和系统主题联动。自动化不替代 Windows 11 设备验收。

## 截图放大镜、选区边框和导出默认值

- 应用和测试提交 `680ca8f54aa82c4c65035908b20d21b1b1a28e8e`，基线 `f4706de`。[运行 49271564487](https://github.com/KnowSky404/Pinora/actions/runs/49271564487) 使用临时测试提交 `2dd21e4fd0e23ff550be57a99cee04e5930b75db`，已核对 apps 与 scripts 一致。仅执行测试，未打包。
- Linux 锁定还原、Release Windows 交叉编译及核心测试通过。Windows x64 执行 `dotnet test apps/windows/Pinora.sln -c Release --no-build`，核心 74 项和 Windows 108 项通过，两端脚本测试各 11 项通过。覆盖禁用快捷键、倍率与格线、坐标及提示、页面校验、独立选区画笔、导出尺寸和识别原图路径。
- 独立配置检查使用 native.6 的配置和标注类型及新核心程序集。324 组范围、倍率、标记、提示、坐标和开关组合双向读写通过。旧配置保留自动开启状态，未设置导出样式时不修改源像素。确认样式记忆可以更新，非法透明度不会替换原文件，正常保存无临时文件残留。
- Windows 11 真机待验包括不同 DPI 屏幕交界处的取色、极小贴图的提示排布、浅色选区尺寸文字对比度及剪贴板透明度的跨应用表现。

## 标注调整、会话历史和滚动截图

- 基线 `e9fb973`（#134），被测代码 `f58cb3b693670dacc2f7b5e645166dfd8ac60abb`。[运行 49299189532](https://github.com/KnowSky404/Pinora/actions/runs/49299189532) 使用临时测试提交 `632c02eb8af9d7f986200e5403cf11351d0617b2`。apps 与 scripts 比较一致，未打包，产物数量为零。
- Linux 完成锁定还原、Release 交叉编译和核心测试。Windows x64 执行 `dotnet test apps/windows/Pinora.sln -c Release --no-build`，核心 76 项、Windows 111 项通过。两端各 11 项脚本测试通过。覆盖旋转图形两端拖动、复制编号与遮盖限制、历史图片命名和星标筛选、双向撤销后继续拼接、速度选择。
- 隐私复核单独检查 RecentArchive 的写入与加载流程。快照仍只保存版本、条目数、时间、尺寸和像素，未新增名称、星标或持久化开关。关闭历史时清空会话列表，滚动撤销队列独立限制为 8 帧且不超过 1600 万像素。
- 待 Windows 11 真机检查混合 DPI 与高倍率编辑手柄、中文输入法命名、真实网页在不同速度下的拼接接缝和回滚定位。

## 第四阶段窗口、键盘与裁剪

- 基线 `484766d`，被测代码 `44a7824a550e2f33f199d6bf8a33f49b9033629a`。[运行 49316423872](https://github.com/KnowSky404/Pinora/actions/runs/49316423872) 使用临时提交 `8fbe1a9922f629644d48171fd9eb64091434d225`。测试前 apps 与 scripts 树一致，跳过打包，产物为零。
- Linux 完成锁定还原、Release 交叉编译和 77 项核心测试。Windows x64 执行 `dotnet test apps/windows/Pinora.sln -c Release --no-build`，77 项核心测试和 116 项 Windows 测试通过。两端各通过 11 项脚本测试。裁剪分配见[性能记录](performance.md)。
- 临时测试将该提交的 ReviewCompact.txt 复制为 apps/windows/tests/Pinora.Windows.Tests/ReviewCompact.cs，独立执行 `dotnet test apps/windows/tests/Pinora.Windows.Tests -c Release --no-restore --filter FullyQualifiedName~ReviewCompact`。1 项通过，覆盖中英文与深浅主题下的编辑器、历史、上传、远程 OCR、翻译和设置共 24 组最小尺寸渲染。检查背景资源及前五个窗口的预览或输入区高度，编辑器展开两组选项。
- Windows 11 真机待验包括跨不同缩放比例的屏幕拖动窗口、运行中切换高对比度、讲述人焦点朗读及实际截图的延迟和内存变化。

## 第五阶段贴图恢复与资源回收

- 基线 `8a09344`，被测代码 `f2209136b31b511ba6ba32d44483108edbc05978`。[运行 49317778368](https://github.com/KnowSky404/Pinora/actions/runs/49317778368) 使用临时提交 `3727494020fcc5648d61e0daa3fd0b86d593abe5`，apps、scripts 树一致，未打包，产物为零。
- Linux 锁定还原、Release 交叉编译和核心测试通过。Windows x64 运行 `dotnet test apps/windows/Pinora.sln -c Release --no-build`，核心 77 项、Windows 120 项通过。两端各 11 项脚本测试通过。新增覆盖标题栏可达性、重复隐藏后单独找回与关闭、最小化和暂停、10 轮满额贴图关闭后 HWND 与预算回收。
- 临时提交的 Churn.txt 复制为 apps/windows/tests/Pinora.Windows.Tests/Churn.cs 后独立运行 `dotnet test apps/windows/tests/Pinora.Windows.Tests -c Release --no-restore --filter FullyQualifiedName~Churn --logger "console;verbosity=detailed"`。共 51 轮，每轮 12 窗共享 320 × 180 合成图及双帧动画，隐藏、显示、等待调度器空闲、关闭。采样前主动执行垃圾回收并等待终结器。

| 轮数 | GDI | USER | 进程句柄 | 托管内存（字节） |
| ---: | ---: | ---: | ---: | ---: |
| 1 | 38 | 9 | 535 | 3,764,128 |
| 11 | 38 | 12 | 544 | 4,808,848 |
| 21 | 38 | 12 | 550 | 5,127,920 |
| 31 | 38 | 14 | 558 | 5,128,080 |
| 41 | 38 | 14 | 556 | 5,128,144 |
| 51 | 38 | 14 | 556 | 5,128,144 |

最后三次采样趋稳。数据包含测试宿主，未覆盖实际 GIF 解码、长时间驻留或独立大图的峰值。Windows 11 真机仍需验证混合 DPI 热插拔、不同置顶状态的堆叠顺序、隐藏途中系统调用失败和自然回收下的长期资源变化。

## 第五阶段输出恢复、导出与请求取消

- 基线 `6dd3d08`，应用及测试代码 `335cc39f854d9cd2795c2456fab7e64c4e80a87a`。[运行 49407604463](https://github.com/KnowSky404/Pinora/actions/runs/49407604463) 使用临时提交 `7b2451b666928f622383c7a9fc57af3912c5e794`，apps、scripts 树一致，未打包，产物为零。
- Linux 锁定还原、Release 交叉编译及 79 项核心测试通过。Windows x64 运行 `dotnet test apps/windows/Pinora.sln -c Release --no-build`，核心 79 项和 Windows 126 项通过。两端各通过 11 项脚本测试。新增覆盖分块边界、取消、剪贴板重试次数、已取消保存的目标保护、恢复窗口样式、迟到结果和上传取消顺序。
- 将临时提交中的 ExportCheck.txt 复制为 apps/windows/tests/Pinora.Windows.Tests/ExportCheck.cs，运行 `dotnet test apps/windows/tests/Pinora.Windows.Tests -c Release --no-restore --filter FullyQualifiedName~ExportCheck --logger "console;verbosity=detailed"`。使用固定随机种子和带透明度的 BGRA 画面，64 × 64 预热后测量 3840 × 2160。旧整图读取与新分块路径共用合成算法，输出逐像素相同。单次样式合成所在线程的托管分配由 66,797,240 降为 34,656,920 字节，减少约 48.1%。未测 WPF 非托管内存、进程峰值及完整保存时延。
- 尚需 Windows 11 真机复验第三方剪贴板锁、磁盘空间耗尽、系统 OCR 语言包及真实服务断网与慢响应。CI 使用合成图和模拟传输，未提交真实服务请求。旧版差异见[第五阶段审计](migration/audit.md)。

## 第六阶段首批回放和服务配置

- [PR #135 检查](https://github.com/KnowSky404/Pinora/actions/runs/49434295837) 与 [main 合并后检查](https://github.com/KnowSky404/Pinora/actions/runs/49434827691) 通过。合并点 `854e0e8b3fa0e56e5befa2ff53142e4e9843fda7` 与被合并的 `e73b376` 文件树一致。默认 CI 执行安装包和便携包烟测，未发布版本。
- 第一轮应用代码 `00a45e787dba4a0a53c32965ed0e1f9e0a020d0d` 的[运行 49435394617](https://github.com/KnowSky404/Pinora/actions/runs/49435394617) 通过。回放验证覆盖打开后返回、重新打开并选取较早图片、原桌面帧保留、反向裁剪、透明通道和切图重置。模拟 HTTP 处理器核对发送的 PNG 与合成图一致、识别提示中无答案、取消时不发送、错误答案不通过。
- 持久化与隐私专项复核覆盖 ServiceProfile、ProfileCommands、WindowsSecret 的原有隔离方式及远程 OCR 请求。使用独立于产品测试的 ReviewProfiles.txt，在一次性 Windows runner 上先断言合成服务的密钥和四个配置槽为空，写入合成数据后逐一回读，检查超限写入保留原值、删除配置不影响其余槽和密钥，最后清理测试数据。未接入实际服务，未使用用户数据。发现并修订旧提示中对凭据管理器写入范围的描述。
- 最终代码 `91b8c974c6b9634625b3f3db893b33f45146a0ce` 对应[运行 49435712174](https://github.com/KnowSky404/Pinora/actions/runs/49435712174)，临时提交 `6016d390a4edc107a79215939875f6e8110cd448`。apps 与 scripts 树比较一致，产物为零。Linux 锁定还原、交叉编译和核心测试通过。Windows 运行 `dotnet test apps/windows/Pinora.sln -c Release --no-build`，79 项核心和 130 项 Windows 测试通过。两端各 11 项脚本测试通过。
- 临时测试将该提交的 ReviewProfiles.txt 复制为 apps/windows/tests/Pinora.Windows.Tests/ReviewProfiles.cs，执行 `dotnet test apps/windows/tests/Pinora.Windows.Tests -c Release --no-restore --filter FullyQualifiedName~ReviewProfiles`，1 项通过。在四种服务窗口的最小尺寸下通过 WPF 调度器点击载入，核对模型、用户名、自动复制偏好、凭据清空及结果区状态。真实模型识别、网络异常、混合 DPI 回放和不同 Windows 账户策略下的凭据可用性仍待验。

## Windows 0.8.0-native.7 预览发布

[PR 136](https://github.com/KnowSky404/Pinora/pull/136) 合并后，[main 构建](https://github.com/KnowSky404/Pinora/actions/runs/49437564147) 对应 941902999e38e4f048c220b3893c51fb8140ec9b。79 项核心、130 项 Windows、11 项脚本及候选安装包和便携版烟测通过。本地下载 Actions 归档返回 403，改在 [GitHub 托管运行器](https://github.com/KnowSky404/Pinora/actions/runs/49438135610) 校验两个归档摘要，执行分发校验、比较两份轻量安装包并生成 SHA256SUMS。通过 GitHub API 核对草稿及[公开预览版](https://github.com/KnowSky404/Pinora/releases/tag/windows-v0.8.0-native.7)的四个文件名、大小及摘要，标签指向上述 main 提交。未签名，未在实体设备上安装。

## 第六阶段第二批

应用提交 8d952357b1ee736f3b09bf2e09366a0134311e5c 与[验证树 bec6104](https://github.com/KnowSky404/Pinora/actions/runs/49438835066) 的 apps 和 scripts 无差异。Linux 交叉构建通过，核心 81 项通过。Windows x64 执行 `dotnet test apps/windows/Pinora.sln -c Release --no-build`，核心 81 项、Windows 134 项通过。两端执行 unittest discover -s scripts -p 'test_*.py'，各 11 项通过。覆盖损坏暂存保护、迁移、Win 注册冲突、三种效果逐像素对比、取消、撤销与重做。未打包或发布本批内容。

另在临时提交 bec6104d5586ba88e06d0186765f4f0be4d30747 将 ReviewCache.txt 复制为 Windows 测试项目的 ReviewCache.cs，运行 `dotnet test apps/windows/tests/Pinora.Windows.Tests -c Release --no-restore --filter FullyQualifiedName~ReviewCache`，1 项通过。使用合成图和隔离凭据，检查窗口启用状态、目标被文件占用时旧凭据和原文件不变、重新打开及关闭删除、无关凭据保留。未发现该失败路径覆盖旧图。未验证跨账户解密隔离。仍需 Windows 11 真机检查跨盘迁移、断盘和权限变化、非美式键盘、系统热键拦截与混合 DPI 下编辑交互。

## 第七阶段第一、二批 · Windows native.8

[PR 138](https://github.com/KnowSky404/Pinora/pull/138) 的检查页记录各次提交及候选包烟测。首轮 13dec83 在新测试中直接调用按钮导致异步延续离开 STA，改由 Dispatcher 调度输入。PinWorkflowTests 使用合成图片检查实际选区边缘像素和对勾输出、分组隔离、原位标注写回与放弃修改、GIF 单帧转发与定帧。桌面测试不代表真实混合 DPI、热插拔、中文输入和 GIF 跨应用验收。

本地执行 dotnet build apps/windows/Pinora.sln -p:EnableWindowsTargeting=true -c Release --no-restore、dotnet test apps/windows/tests/Pinora.Core.Tests -c Release --no-build、python3 -m unittest discover -s scripts -p 'test_*.py'。交叉编译无警告，82 项核心和 11 项脚本通过。另核对旧版读取设置的宽度约束，为零时省略字段，测试覆盖往返和负值拒绝。未更改安装归属或分发工作流。20 个旧验证分支按历史合并，应用源文件逐个匹配主线已有版本，保留主线的 CI 配置。

## 第七阶段第三至五批 · 合并前验证

- 基线为 f302c219e379e76223d887dd8bf153c6c9157471。首轮 20d3d7bb7d9ed70d6e1f209e1087e19a64198785 对应[运行 49445894741](https://github.com/KnowSky404/Pinora/actions/runs/49445894741)，83 项核心、145 项 Windows、11 项脚本及一次独立持久化复核通过。
- 本地执行 `dotnet build apps/windows/Pinora.sln -p:EnableWindowsTargeting=true -c Release --no-restore`、`dotnet test apps/windows/tests/Pinora.Core.Tests -c Release --no-build`、`python3 -m unittest discover -s scripts -p 'test_*.py'`。编译无警告，83 项核心和 11 项脚本通过。合成性能见[性能基准](performance.md)。
- 临时验证树追加 ReviewHistory.txt 和一次性 CI 步骤，未向分支加入临时工作流或上传候选资产。独立测试使用直接写入的 v1 二进制结构和 DPAPI 加密生成旧数据，核对无名称和星标的旧记录、取消写入保留原字节、保存历史不改动分组文件及删除分组不影响新快照。未使用真实私人图片或旧用户目录。正式测试另覆盖损坏文件和不合法的分组数据。
- 在 Windows 干净运行器上先执行 `./scripts/test-windows-candidate.ps1`，再执行 `./scripts/test-windows-candidate.ps1 -Native7Directory <旧安装包目录>`。仅接受已发布的两份 native.7 EXE，先核对各自 SHA-256，再安装旧版并启动，覆盖为相同类型的分支构建。复核卸载注册版本、安装目录文件摘要、启动退出及卸载保留无关文件。预览版号沿用 native.8 供测试，未更新公开安装包或标签。

### 尚待 Windows 11 实机确认

| 环境 | 操作及通过标准 |
| --- | --- |
| 125% 与 150%、175% 与 200% 混合缩放 | 跨屏拖选至左侧仅余一列像素，检查上下边框和手柄，复制后对比物理像素宽高。热插拔时应取消旧选区，下一次可正常截取 |
| 中文输入法与小屏贴图 | 输入步骤说明后切换系列，旋转折线后移动中间顶点，拖动放大框并撤销，导出时无控制点、无多余文字 |
| 浏览器或文档长页 | 固定顶栏、慢滚、停顿、撤销、动态广告和重复行，逐段检查接缝。用 ETW 记录长期运行内存与端到端时延 |
| 不同账户及升级 | 合成图片验证账户隔离，跨盘迁移时拔盘恢复，已安装 native.8 的个人设置及开机启动项在后续正式升级时仍有效 |

最终应用提交 `d77095bbf3abb88b64e7305268aef9fa2ce20fe3` 与[运行 49446178072](https://github.com/KnowSky404/Pinora/actions/runs/49446178072) 的验证树 `539e16b71e5566ddc4a31341ce51761cdc36ded0` 对比，apps、scripts 无差异。83 项核心、147 项 Windows、11 项脚本、1 项独立兼容性检查通过。两种安装版的全新安装及同类型覆盖升级、便携版启动、卸载检查均通过。独立检查在候选包构建后复制 ReviewHistory.txt 为 Windows 测试项目下的 ReviewHistory.cs，执行 `dotnet test apps/windows/tests/Pinora.Windows.Tests -c Release --no-restore --filter FullyQualifiedName~ReviewHistory`。不更改安装器规则、包识别信息或正式发布流程。

## 第八阶段首轮

第七阶段经 [PR #139](https://github.com/KnowSky404/Pinora/pull/139) 合并。[主线检查](https://github.com/KnowSky404/Pinora/actions/runs/49450946717) 对应 `bc2609c69501acae3306984e6c57ed1e316701ca`。本轮未调整产品版本、安装器、存储格式或发布工作流。

### Windows 11 现场验收

以下均待真机复核。使用合成测试图，记录候选 SHA、安装类型、系统 build、显示器排列与缩放、语言、主题、操作、预期及实际结果。证据只保留不含私人信息的局部画面或汇总数据。

| 场景 | 验收方法 |
| --- | --- |
| 选区和回放 | 在主屏左侧放一块不同缩放的屏幕。分别截取整屏、右下角一个像素、跨屏空隙。保存桌面后切换测试图，用 F7 回放并确认整屏，核对颜色、尺寸和边缘。刷新后应输出新图 |
| 小屏和键盘 | 在 200% 缩放下切换中英文、浅深色及高对比度。检查设置选中条、截图栏换行、悬停提示、Tab 焦点与 Enter。右键菜单仅有文字，菜单各级能用键盘操作 |
| 贴图及大图 | 在 4K 图片上绘制长折线和多块模糊，删除部分效果并撤销。原位编辑按 Ctrl+T 应用，再打开并取消，图像保持不变。用[资源报告](performance.md)记录前后窗口，分别测试启用和关闭最近图片 |
| 升级与恢复 | 在隔离账户从已安装的 native.8 升到下一候选，复查快捷键、开机自启、分组、自动暂存及加密快照。回退前备份重要图像，旧版不支持 v2 历史和新增工具设置。记录失败后的可恢复性 |

### 自动化证据

- [运行 49451232978](https://github.com/KnowSky404/Pinora/actions/runs/49451232978) 的检出为 `1ec4063aa36a6ae71c0a16b8a471ba813d5f68d4`，与 `f3fdf9cb73fc54f1fe8f632117161554eeb85b7d` 的 apps 和 scripts 一致。83 项核心、150 项 Windows、11 项脚本与 1 项独立历史兼容检查通过。新增 F7 同坐标回放、带偏移及跨屏像素对照和大图托管分配测试。自包含、轻量安装和便携启动通过，两个安装器分别从 native.7 同类型升级到仍使用 native.8 版本号的测试构建并卸载。没有覆盖已有发布资产。
- [运行 49451526841](https://github.com/KnowSky404/Pinora/actions/runs/49451526841) 的检出为 `546c0613b463fdddc06866498530f6350a449c0f`，与 `25a55b33fe5c3d1a4ef19066cb352de548bc5dd2` 的 apps 和 scripts 一致。Windows Release 编译、13 项脚本测试和[空闲采样](performance.md)通过。两个验证分支只用于测试，临时工作流未纳入交付分支。
- 本地 Linux 使用固定 SDK 10.0.405，执行 `dotnet build apps/windows/Pinora.sln -p:EnableWindowsTargeting=true -c Release --no-restore`、`dotnet test apps/windows/tests/Pinora.Core.Tests -c Release --no-build` 和 `python3 -m unittest discover -s scripts -p 'test_*.py'`，零警告、零错误，83 项核心与 13 项脚本测试通过。

## 第八阶段稳定性复核

[PR #140](https://github.com/KnowSky404/Pinora/pull/140) 的合并提交为 `9789344172a99047748341aaf8e94ade89c2ae9f`，[主线运行](https://github.com/KnowSky404/Pinora/actions/runs/49453658846) 通过。以下工作以此为基线。

- 源提交 `fb9a3b3611106b52c063d029839c576d4bb8e0d9`。本地用固定 SDK 10.0.405 执行首轮相同的 Release 交叉编译、核心和脚本测试，零警告、零错误，85 项核心和 13 项脚本测试通过。
- [初次 Windows 回归](https://github.com/KnowSky404/Pinora/actions/runs/49454095053) 发现异步效果编辑和移动放大框两项失败。原缓存按图层复用 DrawingVisual，任务切换线程后触发 WPF 访问异常。已改成每线程弱键缓存，并用两个独立 STA 线程操作同一冻结绘图对象，确定性覆盖线程切换。
- 安装验证脚本复核范围为 `e2923e8`、`3285fb7`。对照公开 Release 的 SHA256SUMS、GitHub 资产摘要和脚本中固定的两种 native.8 EXE 哈希。复核发现测试文件会与严格文件清单冲突，已在核实文件内容后临时移出再恢复。保持原有安装器、分发校验器、产品标识和发布流程不变。
- [最终 Windows 与 Linux 验证](https://github.com/KnowSky404/Pinora/actions/runs/49454442705) 检出 `a3ef3948afb6c419ec9a66a5afc2f0026529ff81`，与上述源提交相比，apps 和 scripts 仅有 Directory.Build.props 中的临时测试版本号不同。85 项核心、155 项 Windows、13 项脚本及 1 项独立历史兼容检查通过。便携启动、两种全新安装、错误哈希拒绝、跨类型覆盖拦截、两个旧版的轻量和自包含同类型升级、安装文件逐项比较、卸载与无关文件内容保留全部通过。临时版本号 0.8.0-native.9 仅用于判断升级是否生效，没有发布、打标签或修改开发分支版本。
- [中文界面复测](https://github.com/KnowSky404/Pinora/actions/runs/49454865720) 检出 `cfeb209048b6612c3fc0a866bbb893ae9da6909a`，apps、scripts 与源提交一致。临时工作流设置 PINORA_LANGUAGE=zh-CN，将 Stress24.txt 加入 Windows 测试项目，执行小屏面板、分组、贴图和连续取消等 13 项专项测试，全部通过。[资源结果](performance.md)单列记录。
- 以上验证使用 Windows Server 2025 托管运行器。Windows 11 实体混合 DPI 双屏、真实用户账户升级后的快捷键与开机启动状态、长期内存曲线仍按首轮现场清单待验。

## 截图二级栏、主页和贴图边框

- 基线 `084800c6cb523da23be6f122e1bfed1c3f15a4ec`，应用与测试树 `564cb27a7eb1a2c5e5fd751e2354927b5c51f94f`。本地执行 `dotnet build apps/windows/Pinora.sln -p:EnableWindowsTargeting=true -c Release --no-restore`，零警告、零错误。
- 设置兼容性单独复核。将基线和本批 Pinora.Core 分别编译到临时目录，用独立控制台逐项断言 CapturePreferences.Save / Read，未访问真实用户目录。基线默认文件升级后贴图与选区宽度为 1/2，自定义 7/4 保持不变。新版显式无框保存为 0/1，新版和基线均可读回。旧版省略的 0 无法与缺失字段区分，升级后如需无框须重新选 0。更早仅允许正数的读取器可能拒绝显式 0。沿用 v1、原子替换和原有校验，无自动重写、目录迁移或安装器变更。
- 设备待验。在 Windows 11 24H2 及以上，主副屏分别设 100% 和 150% 或 200%，检查跨屏绘制与实际复制坐标，拖动和收起工具栏后再撤销，取消保存并返回选区。检查真实托盘双击、深浅色和高对比度子菜单，贴图在工作区边缘滚轮缩放、锁定、双击关闭及恢复。确认屏幕边线为单像素且不进入输出。
- [Windows CI](https://github.com/KnowSky404/Pinora/actions/runs/49478516478) 验证提交 `d51dbe18bab9604c61e461e0c27faa2d22288b2d` 与上述应用提交仅工作流不同。Windows x64 执行 `dotnet test apps/windows/Pinora.sln -c Release --no-build`，核心 85 项、Windows 159 项通过。`PINORA_LANGUAGE=zh-CN` 复跑 InlineInteractionTests 和 PinWorkflowTests 共 10 项通过。`python -m unittest discover -s scripts -p 'test_*.py'` 通过 13 项。临时工作流跳过打包与安装冒烟，未发布。

## 设置入口、热键恢复与共用标注栏

基线 `5f9b9c4382493fcb264c9456df928d473e3c0854`，应用与测试提交 `f5190470f4a11e5754cb66481b01d05ed6e94c1d`。本地执行 `dotnet build apps/windows/Pinora.sln -c Release --no-restore -p:EnableWindowsTargeting=true` 零警告零错误，核心测试 85 项、Python 分发测试 13 项通过。

- [Windows 回归](https://github.com/KnowSky404/Pinora/actions/runs/49490711121) 在 `8487c886b312c7ee9eb8f4472a6052eb8c58411d` 执行 `dotnet test apps/windows/Pinora.sln -c Release --no-build`，核心 85 项、Windows 161 项通过。zh-CN 重跑 InlineInteractionTests、DesktopInteractionTests、PinWorkflowTests 共 19 项通过。实际发送 Ctrl+Shift+9 后截图遮罩在前台，Esc 后退出。相同按键在[上一版便携包](https://github.com/KnowSky404/Pinora/actions/runs/49489268381)也能成功，未复现用户环境中所有组合失效的情况。
- [冲突恢复](https://github.com/KnowSky404/Pinora/actions/runs/49490773093) 在 `7bc71c0c259a9c4a7248623631d8e441b30b9378` 预占自定义 Ctrl+Alt+K，再启动应用并释放占用。无需重启即可截图。Ctrl+Alt+J 触发剪贴板文字贴图。两次测试提交与应用提交仅临时工作流和按键脚本不同。
- [工具栏预览](https://github.com/KnowSky404/Pinora/actions/runs/49490713750) 用测试入口渲染合成白板上的中文浅色工具栏，核对命令、折叠、颜色与贴图应用按钮。设备待验包括不同中文输入法、混合 DPI 跨屏选区、贴图贴边展开和深色模式。未打包或发布。

## Windows 设置与截图工具栏

在 Windows 11 24H2 及以上使用隔离账户与合成图复查：

| 场景 | 验收方法 |
| --- | --- |
| 关于与更新 | 修改一个设置但先不保存，从托盘打开关于，确认复用窗口并保留输入。核对当前版本及检查中的状态。使用断网和恢复检查错误与重试。查看发布链接目标。 |
| 登录启动与提示 | 安装版切换登录启动后取消设置，核对当前用户的注册项。通过 Windows 启动应用禁用后返回系统页，确认显示已注册但禁用并能打开系统页。用便携版和其他安装归属复查开关不可用。核对普通提示的定时关闭、错误的手动关闭及关闭动画随系统设置变化。 |
| 颜色与输出 | 用中英文和键盘操作色块及滑杆，分别输入有效值和无效值，检查预览、取消和保存。加载有旧全局样式的 Native v1 设置，直接复制、保存、快存和贴图应保留原图尺寸。为单张图主动加边框，再核对导出尺寸。 |
| 截图放大镜 | 框选前使用 M，框选后用工具栏切换。修改倍率、取样范围、网格线及中心标记，核对 F2 复制的仍是冻结底图颜色。用混合 DPI 跨屏、小屏及键盘检查选项菜单。 |

## 截图工具栏与标注工具 · 0.8.0-pre.13 候选

[截图操作栏一期](https://github.com/KnowSky404/Pinora/pull/146)的[主线 CI](https://github.com/KnowSky404/Pinora/actions/runs/49990820355)对应 00981869263ee65d975bec7c11b94c2625754bf4，通过 Windows WPF、核心、Python 与两种安装器和便携包启动验证。本候选加入按工具 ID 选择标注、冻结首帧和设置快捷键页的「开始截图」。工具栏重排与自定义层级另验。

下面是真机待验项。记录同一候选的源提交、版本、资产 SHA-256、系统 build、缩放与显示器布局。

1. 从托盘、配置的热键和「快捷键 → 开始截图」触发选区。多屏以 100%、150% 和 200% 缩放并设置负坐标，观察首帧和跨屏选区。打开设置确认未保存的内容仍可编辑。
2. 在屏幕顶边和窄屏检查尺寸标签、截图栏和「更多」。切换两个 Enter 默认动作，用 Tab、Esc 和 M 检查焦点、取消和取色。在中英文与高对比度下复查。
3. 分别进入内联标注、独立编辑器和贴图编辑。按 V 选择，使用撤销和重做，比对复制、保存与贴图的像素尺寸和颜色。使用合成内容核对纯色遮盖后的输出。
4. 解压便携包或使用与旧版同类型的安装器。检查启动、退出、设置保留与「关于」中的版本号。记录旧预览版更新检查的结果。

## Windows 自由编排和画布输入 · UX-R1

[方案与验收定义](../specs/features/windows-flexible-toolbar.md) · 独立分支 `feat/windows-flexible-toolbar-input`。基线 `0a5fea89ce92d1904d2ec8cb46abb95564af1f7e`，代码测试树 `c852380c13bab15e32dc12f29c3b2e296ad96e7f`。以下为代理验证，未代表用户或设备验收。未修改安装、版本、工作流或发布状态。

| 项目 | 已获得的证据 | 尚需验收 |
| --- | --- | --- |
| UX1 命令归属与排序 | ToolbarLayoutTests 通过，四场景、移动到每一组与一级、空组、组与命令混排、隐藏槽位、溢出顺序和去重 | Windows 实际绘制、焦点与菜单可读性 |
| UX2 保存与兼容 | CaptureToolbarMigrationTests 通过，PRE/Alpha/v1/v2、畸形及重复项、回退、显式保存后重读、样式后台写入。独立持久化审查通过 | Windows 实际设置窗口保存、升级重启和隔离备份回退 |
| UX3 场景分发 | Core 场景投影和宽度边界通过。CaptureToolbarTests、AnnotationToolbarTests、InlineInteractionTests 已编译 | WPF 运行及选择输出像素、菜单关闭和多屏验收 |
| UX4 可视化编辑 | ToolbarSettingsTests 编译通过，覆盖中英文、紧凑预览、空组、提级、拖放位置逻辑、键盘及草稿 | Windows 真鼠标拖动、键盘操作和辅助技术 |
| UX5 文字与步骤 | CanvasInputTests 与 EditingTests 编译通过，包含普通画布、模拟双屏、贴图、空白、取消、上限及成图检查 | WPF 运行、中文输入法合成、跨屏及缩放实机验证 |

Linux 固定 SDK 10.0.405，锁定还原成功，Release 交叉编译 0 警告、0 错误，Core 174/174，Python 27/27，差异空白检查通过。测试平台提示未设置 VSTEST_ARTIFACTS_DIRECTORY，已使用用户临时目录。

```sh
dotnet restore apps/windows/Pinora.sln -p:EnableWindowsTargeting=true --locked-mode
dotnet build apps/windows/Pinora.sln -p:EnableWindowsTargeting=true -c Release --no-restore
dotnet test apps/windows/tests/Pinora.Core.Tests -c Release --no-build
python3 -m unittest discover -s scripts -p 'test_*.py'
git diff 0a5fea8..c852380 --check
```

**独立审查记录**　Magician 的 `fc30abd` 以 `954e359` 集成，Chariot-1 的 `6949228` 与操作栏运行代码及测试合入 `fbf1db3`。Justice 对 `fbf1db375ecc667ab93bbfde28f976c678854845` 的首次独立审查暂缓通过。非操作屏的放大镜没有挂载、折叠工具默认无可见变化，均已在 `ae8b9d8` 修复。v1 显式空 groups 会覆盖有效回退字段，已在 `f5ff34d` 修复并补测。Justice 随后对 `0a5fea8..c852380c13bab15e32dc12f29c3b2e296ad96e7f` 的实际 Windows 源码及测试进行独立只读复核，覆盖布局读写、样式记忆、预览与真实分发、画布输入和输出路径。持久化与隐私审查通过，未发现新阻断。尚无远端审查和 Windows 运行证据。

### Windows 11 交互清单

先按[开发指南](development.md)在隔离 Windows x64 桌面执行完整解决方案测试。另在 Windows 11 24H2 或更新版本记录系统构建号、代码 SHA、屏幕位置及缩放、主题、语言和输入法，只用合成画面。

1. 未配置用户及旧自定义用户各打开一次设置。分别在 540 和 780 DIP 宽度将椭圆拖到一级、与菜单交换、拖入「保存与分享」，移出最后一项后再加回。在未保存时取消，重新操作并保存重启。验证换组后的椭圆只进入绘制，另存与上传仍各走原流程。
2. 以 290 和 900 DIP 的合成视口及长自定义布局核对换行、紧凑菜单和键盘焦点。切换历史可用性、禁用放大镜、按住 Esc、移回宽屏。确认紧凑投影不改变已保存顺序，复制、贴图应用和返回仍可达。
3. 在 100% 与 150% 或 200% 双屏分别点文字、选中文候选、编辑和粘贴。第一次 Enter 只应确认候选或当前标注。确认 Esc、撤销、E/V、连续编号、空说明、取消当前编号、右下角和滚动后落点。按 E 收起详情再展开，切换样式和输出选项。
4. 在贴图与独立编辑器重复，核对 50% 和 200% 预览下导出的物理像素，确认没有输入框、光标或选区边线。分别检查保存取消和错误恢复、深浅主题、高对比度及讲述人朗读。

## Windows 全局操作栏与智能属性 · UX-R2

[设计与分工](../specs/features/windows-global-toolbar.md) · 试用基线 `34860612307fb978feadc564d9440610683e679e`。版本 0.9.0-alpha.1，按 0.y.z 新功能提升次版本。保留设置路径、应用标识、安装器和发布工作流。G1–G7 代码核查以 `fd9f961537e69e01da43a2a46a2c98c5c7e02f4d` 为准，后续精确提交及 CI 以 [PR #234](https://github.com/KnowSky404/Pinora/pull/234) 记录为准。

- 使用固定 SDK 10.0.405 和上节锁定还原、Release 交叉构建、Core 与脚本命令。全局布局移除分场景投影，原四种排列测试合为一项全量迁移遍历，增加旧预设升级及用户显式保存用例。
- 在 `d5ed80e` 的[首轮 CI](https://github.com/KnowSky404/Pinora/actions/runs/52271102485) 中，Core 172/172，Windows 237/238。初始关闭自动展开时，手动打开的编号属性没有完成首次布局。改为同步控制容器可见性，测试核对面板和布局完成后的实际控件。
- Justice 独立审查持久化和隐私，Hermit 对照远端 PR 差异复核。已处理放大镜模式草稿漏报、旧版同序布局写回、贴图穿透恢复及边缘编号说明旋转。修复分别见 `a228da3`、`41de931`、`fd9f961` 和 `1727905`。G8 最终复核、CI 与 Lite 清单以 PR 记录为准。

### Windows 11 设备验收清单

1. 保留原设置备份。从 3486061 的 Lite 升级，检查新预设或已有自定义项，移动椭圆至保存菜单再重启。同等可用宽度下核对截图、原位标注、贴图、独立编辑行的顺序和灰态提示。窄屏核对更多菜单和 Tab。
2. 测试中文输入法、Ctrl+Z、连续编号、字号、旋转、选中后重新编辑，核对 100% / 200% 两屏边缘，比较输出与落点。关闭自动展开，按 E 再检查属性。
3. 在 540 DIP 设置、历史和发送窗核对未保存提示、服务窗口独立确认、无结果恢复、多选批量范围。仅使用合成图和受控端点，取消确认，检查无请求。测试高对比度和讲述人。
4. 多个分组开启穿透，打开设置后从托盘恢复，确认窗口位置与锁定不变。记录 Windows 版本、源提交、Lite 校验值、升级和回退结果。托管 Windows CI 不能代替此项验收。

## Windows 截图操作栏与拖动反馈 · UX-R3

[验收矩阵与分工](../specs/features/windows-toolbar-polish.md) · [PR #235](https://github.com/KnowSky404/Pinora/pull/235) · 试用基线 `ec4746b`。沿用 0.9.0 操作栏预览线，第二轮试用包为 0.9.0-alpha.2。保留原有顺序和应用标识，未修改发布工作流。

- V1 在真实 WPF 控件树内使用合成图，覆盖文字按下、移动、释放、重复选择、错误恢复和按钮命中。选区、贴图与窗口编辑器独立测试，包含 300 DIP 窄栏及 1.25 倍布局变换。V2/V3 在中英文设置中覆盖单项、整组、紧凑栏、隐藏后恢复、快捷键和取消草稿。V4 通过 RenderTargetBitmap 生成 810/320 DIP 的箭头、文字和选中属性行样例，仅渲染合成控件，Actions 单独保留七天。V5 验证布局重读、空菜单、畸形字段及后台样式更新。
- [第一轮 CI](https://github.com/KnowSky404/Pinora/actions/runs/52276189965) 通过 176 项核心、260 项 Windows、27 项分发脚本及包烟测。检查样例后调整展开状态、选中工具图标、色板和应用按钮。[第二轮](https://github.com/KnowSky404/Pinora/actions/runs/52276946753) 有 1 项旧断言依赖主按钮描边。改为验证贴图应用可见且独占主样式。最终精确提交、Actions 结论和制品链接见 PR。
- Magician 的 `0d8d613` 集成为 `37a250c`，Chariot-1 的 `a25b890` 集成为 `435ada1`。Justice 于 `2587cad`、`88a594d` 复核可见性、键盘、隐私、CI 隔离及持久化。修复贴图收纳后主操作、异常 hidden 类型、手输色值与 RGB 同步、弹层 E 键及主样式断言，复核 `72b731c` 通过。限制自定义颜色按钮的最小宽度并补测后，Justice 再次复核 `ec4746b..21d7713a7655cb217b6bb87376ffbad08a9b5ffd` 应用及测试，未发现阻断。
- 本地按上节命令执行锁定还原、Release 交叉编译、Core 178 项与 Python 27 项。渲染比例和模拟缩放不能替代真机。仍需 Windows 11 混合 DPI、实际鼠标、中文输入法、高对比度、旧版覆盖安装与备份还原验收。未签名、未授权发布。

## Windows 设置与标注 v1

[验收矩阵](../specs/features/windows-settings-diagnostics.md) 对应基线 `4a76d8c` 至代码 HEAD `897b61c63c0616ac00e8d4e96d3bed7f577677e3`。Linux、SDK 10.0.405。Emperor 集成 Magician 的 `e32cd18` 和 Chariot 的 `f9bd714` 后执行以下检查。

- `dotnet restore apps/windows/Pinora.sln -p:EnableWindowsTargeting=true --locked-mode` 通过，`dotnet build apps/windows/Pinora.sln -p:EnableWindowsTargeting=true -c Release --no-restore` 通过，0 警告、0 错误。
- `dotnet test apps/windows/tests/Pinora.Core.Tests -c Release --no-build` 通过 178 项，`python3 -m unittest discover -s scripts -p 'test_*.py'` 通过 27 项。另以临时 net10.0 测试工程链接未改动的 CaptureMetrics.cs、CaptureDiagnostics.cs 和 CaptureDiagnosticsTests.cs，`dotnet test /tmp/pin-diag/check.csproj --no-restore` 通过 3 项。该工程沿用 Core.Tests 的测试依赖，不加载 WPF。
- Justice 独立审查上述代码 HEAD，FR1–6、诊断字段白名单、内存上限、手动导出与失败清理静态通过。审查提出的聚焦提示和下拉项 Enter 路由已在 `6981cad`、`897b61c` 修复并复审。未执行远端审查、Windows 自动化、安装包或用户验收。

| 验收项 | 自动化证据 | Windows 11 待验 |
| --- | --- | --- |
| FR1 | DesktopInteractionTests 已编译 | 热键初始、重绑、交换后截取与取消，核对截图内容、原页、草稿、滚动位置及托盘行为 |
| FR2、FR6 | SettingsCenterTests、ToolbarSettingsTests 已编译 | 短窗和高 DPI 的侧栏末项、滚轮、拖动边缘、隐藏恢复与窄屏预览 |
| FR3 | 日志逻辑 3 项通过，DiagnosticsSettingsTests 已编译 | 停止后导出、取消、占用文件下保全原文件、清空和重启 |
| FR4、FR5 | ContextualOptionsTests、SelectionLayoutTests 已编译 | 选区、贴图及独立编辑器的文字和编号、字形输出、悬停、下拉按键、颜色和撤销 |

## Beta.2 可靠性检查

按[计划中的五个场景](windows-beta.md)执行。各行记录同一候选的提交、运行编号、包摘要、系统构建及脱敏证据。自动化结果不代替真机结论。

| 编号 | 自动化入口 | 补充实机检查 | Windows 11 |
|---|---|---|---|
| B02 | PinThumbnailOutputTests | 缩略后重裁、复制、保存、识别及显式完整图 | 待测 |
| B03 | B03EffectOutputTests | 三种宿主内修改效果，核对输出、取消及计算失败 | 待测 |
| B04 | ScrollReviewTests | 固定栏初始化时立即暂停、重绑热键、无浮钮、手动及自动暂停，托盘放弃 | 待测 |
| B05 | ScrollReviewTests | 第 55 秒改裁边，第 61 秒仍在，另测全程闲置 | 待测 |
| B06 | HistoryEffectTests | 拔盘或磁盘满，清空后无编辑重试、取消退出、重启及迁移 | 待测 |

## Beta.3 高频流程

[计划 v1](windows-beta.md) 基线 e135b25，C2 / R3。Emperor 在 next/beta-daily 负责 B07–08 输出、托盘及集成。Chariot 在 pin-settings 负责 B09–11 设置和预览。Magician 在 pin-editor 负责 B12 编辑器和输入。各自维护对应测试，依赖上一轮输出契约，Justice 独立只读复核。下列真机结果均待记录。

| 编号 | 自动化入口 | Windows 11 补测 |
|---|---|---|
| B07–08 | WorkflowRecoveryTests、QuickSaveTests | 快存冲突、重名定位、取消另存后复制，核对通知无路径 |
| B09 | AppearanceControlTests | 开设置后改画笔并切换主题，关闭重启检查记忆和显式清除 |
| B10 | DesktopInteractionTests | 即时、延迟、热键重绑、托盘隐藏与草稿恢复 |
| B11 | ToolbarSettingsTests | 短窗口键盘恢复隐藏命令，记录五人中独立找到命令的人数 |
| B12 | CanvasInputTests、ContextualOptionsTests | 中文候选、重编辑、编号说明、下拉与撤销逐步验证 |

## Beta.4 找回与信任

[计划 v1](windows-beta.md) 基于 Beta.3，C2 / R3，涉及源文字、外发范围和历史淘汰。Emperor 负责 pin-history 的 B14、pin-scroll 的 B18 及 next/beta-recovery 集成。Chariot 在 B14 提交后于 pin-history 负责 B13、B15 贴图和托盘。Magician 在 pin-ocr 负责 B16–17 识别与传输。每人维护对应测试。Justice 独立只读审查。工作分支从 2ba5fba 拆出，依赖 B02、B03、B06，集成基线 7c29b4c。以下为真机待验项。

| 编号 | 自动化或检查入口 | 真机场景 |
|---|---|---|
| B13 | PinRecoveryMenuTests | 混合状态下拔副屏，按组找回单张 |
| B14 | RecentGalleryTests | 十张筛选后缩至一张，核对星标、取消、确认和重启 |
| B15 | PinSourceTextTests | 遮盖虚构号码后复制图像与原文，关窗恢复 |
| B16 | OcrSelectionTests | 词框空选、部分文本、扫码多结果和缺失语言包 |
| B17 | 远程 OCR、翻译和上传确认 | 受控服务验证确认前无传输、取消与回执丢失，复查不重复提交 |
| B18 | ScrollToleranceTests | 上下滚动、固定栏、动态干扰和撤销续接 |

## Beta.5 · RC 前回归

B19–B22 按[设备验收模板](windows-beta-acceptance.md)逐项填写。C2 / R3，集成依赖 Beta.4。Emperor 在 pin-rc 负责 DisplayProjectionTests、延迟汇总与诊断回归，Chariot 在 pin-history 负责 B21 的设置、最近图片及辅助功能测试，Justice 只读复核最终变更。B19 使用合成像素，B20 脚本验证样本格式与统计，B21 验证 UI 自动化，B22 由现有安装冒烟与新增快存日志测试覆盖部分场景。全套 Windows 11 设备结果仍待采集。

## Windows 0.9.0-rc.1 阶段切换

[0.9.0-beta.1 集成构建](https://github.com/KnowSky404/Pinora/actions/runs/52487633078)来自 main 的 `91430cab04feeea7ea0eac36b01c312126fd7956`。Owner 反馈手动测试未发现问题，要求直接进入 RC。未逐项提供设备环境、包型及测试范围。此反馈仅归属 Beta 构建，未公开发布 Beta。

RC.1 需要独立记录 main 构建、包摘要及 Windows 11 实测结果。复用[验收模板](windows-beta-acceptance.md)的设备与任务清单，另测从 Beta 覆盖到 RC.1，核对版本提示、历史恢复、快捷键、配置和卸载回退。未完成验证的项目保留待测状态。

## 双线治理 G1–G5

- G1/G2 在 main、develop、release/X.Y 交叉输入版本。拒绝错分支、错 SHA、失败或 PR run、错误摘要、复用版本及畸形标签。存在更高 Preview 时允许新的维护补丁。草稿验证只在 Owner 授权下进行。
- G3 对混合标签检查更新，稳定版不显示预览，RC 不显示 Alpha/Beta。预览设置缩窄范围后保存、重启、取消分别检查，断网后仍可使用应用。
- G4 在隔离 Windows 11 x64 上按两个顺序安装、覆盖、卸载两线。核对默认与自选目录、开始菜单、开机启动、托盘、设置、凭据、最近图片、快捷键冲突恢复、同目录拒绝和跨线卸载后的数据完整性。用合成数据，不上传私人内容。
- G5 分别记录分支、SHA、版本、run/attempt、完整资产摘要、测试结果和设备信息。开发验证与实际真机签收分开。

## Windows 0.10.0-alpha.2 · R1–R3、R5

- 用隔离 Windows 11 账户和合成数据。在中英文、540×360、150% 缩放与高对比度下检查三项摘要、键盘导航、无嵌套滚动、取消恢复、保存重开和手动载入。服务地址、用户名和密钥不应出现在摘要或日志中。
- 使用受控 HTTPS 测试端和可计数代理，覆盖直连、系统绕过、手动代理成功、拒绝、407、证书失败、取消以及 MicroBin 登录、上传、附件复查。确认前业务请求为零，连接失败不自动绕过手动代理，本机翻译不进入代理。确认过程中变更策略应阻断本次发送。
- 用旧配置和损坏记录验证兼容性，模拟工作窗口另存冲突、凭据拒绝、文件写入失败和恢复失败。重启后检查中断标记、人工确认恢复以及不同安装身份独立。
- 按[迭代计划](windows-remote-services.md)记录独立测试人数、完成时间与数据范围理解。自动化通过不代表真机验收或发布授权。

## Windows 0.10.0-alpha.3 · R4、R5

- 使用合成配置和受控 HTTPS 服务。在草稿测试三种用途，确认前和拒绝时零请求。确认后仅 HEAD 基础地址，无服务凭据、Cookie、正文或重定向。验证手动代理、系统绕过、TLS 拒绝、超时、407、401、404、405、429、503。测试中修改草稿、取消或关闭，迟到响应不得覆盖新状态。
- 远程翻译窗口预填合成原文和旧译文，检查中文和英文确认、费用提示、目标语言和路由。确认后仅固定样例与必要参数，拒绝空白、截断和异常结构，保留旧结果。OCR 仅样图。MicroBin 中断、登录失败、回执复查不得触发重复上传。
- 默认关闭日志。开启后在控制端的地址、正文、凭据、错误消息和回执中放置不同测试标记。导出中检查零标记、远程阶段和耗时档。停录后条目不增加，清空生效。检查 Windows 11 24H2 及以上窄屏和缩放。记录 PR HEAD、CI、包摘要、设备与人工结论。

## Preview 0.10.0-alpha.4 · 更新网络待验

对照[更新策略 U1–U5](windows-remote-services.md)，记录 Windows 11 版本、包摘要、实际系统代理与绕过规则。仅用受控网络和测试配置。

- 从 alpha.3 升级，保留原三项服务设置。确认更新仍跟随系统。切换更新策略后分别取消、保存、重启，验证只有保存生效。恢复为系统后验证旧版可读。
- 进入「关于」不触发联网。核对策略提示，点击才访问 GitHub。用可计数代理分别测系统绕过、直连、手动继承、407、拒绝和证书错误。强制代理失败不得改走直连。浏览器链接保持独立。
- 有未保存网络更改、配置损坏或恢复标记时不得发出请求。检查时关闭、改网络或出现超时，旧结果不覆盖新状态。核对更新渠道、跨身份安装说明、旧链接清除和读屏提示。
- 回归三项远程服务的发送路径和本机回环直连。记录操作结果和请求次数，不附带服务地址、私有 URL、用户名或密钥。

## Preview 0.10.0-alpha.5 · SOCKS5 待验

对照[无认证 SOCKS5 S1–S4](windows-remote-services.md)，在 Windows 11 使用合成内容、可计数的测试代理和受控 HTTPS 服务。记录版本、包摘要及按用途计数，不记录真实代理或服务地址。

- 从 alpha.4 升级，检查 HTTP 和按用途覆盖保持原义。切换 SOCKS5 时分别取消、保存、重启。回退前选回安全可用的旧策略并保存。
- 确认前零请求。用只在测试代理可解析的域名核对 SOCKS5 的目标与端口，区分代理主机与目标域名的解析。核对识别、翻译、分享、HEAD 和继承的更新，以及本机翻译和显式覆盖零误入代理。
- 分别拒绝连接、要求认证、延迟握手、取消、返回不可信或域名不匹配的证书，确认没有额外直连、重试、敏感日志或绕过证书检查。HTTP 与 SOCKS5 同地址切换后应重新确认。

## Windows 0.9.0-rc.2 安装位置隔离

[PR #247 的 RC1 复现](https://github.com/KnowSky404/Pinora/actions/runs/52530635544) 使用 f7729f7 和模拟 Preview 登记。Windows runner 上，原自包含安装器将子目录安装请求视为成功，返回 0，预期为 7。仅用于开发复现。

- 按[安装矩阵 I1–I3](windows-branches.md)对两种包检查同目录、父子目录、路径别名、链接、损坏登记和名称前缀相同的兄弟目录。拒绝时无新增安装和快捷方式，成功重装和卸载不改动模拟的预览版文件。
- 在 Windows 11 24H2+ 使用准确的 main 推送产物，复查默认位置、两种安装顺序、旧 RC 覆盖升级、两版启动、各自卸载、旧嵌套安装的备份恢复。另核对快捷键、设置、历史和凭据。该真机验收待测。
- Preview 反向复测同一组路径与登记。备份隔离设备，确认另一版登记为子目录时，Preview 卸载应停止并保留程序、开始菜单项与登记。还原独立目录后可正常卸载，保留另一版和无关文件。

## Preview 0.10.0-alpha.6 · HTTPS 代理与凭据待验

按[代理认证 A1–A4](windows-remote-services.md)，在隔离 Windows 11 设备和受控代理上仅用合成账户。记录版本与包摘要、连接和请求次数、结果类别，不保留头部、地址、账户或密码。

- 从 alpha.5 升级，检查旧策略未变。选择 HTTPS 代理后分别测试匿名、保存、替换、删除、取消、重启和 Windows 凭据不可读。核对凭据立即生效、普通草稿可取消、旧账户可找回并单独删除。更换端点和账户后禁止串用，另一安装身份无变化。
- 分别验证登录成功、错误密码、非 Basic 质询、两层证书不可信或错名、超时及取消。首个 CONNECT 不带凭据。只有指定代理的 Basic 质询才触发代理认证，业务凭据不出隧道，不自动改直连。手动更新和 HEAD 不发服务凭据，代理密码使用范围在操作前可见。
- 核对实际服务、按用途覆盖、本机翻译和分享复查。日志、错误提示及关于页无代理账户和密码。回退前切回合适的旧协议并保存，再验证 alpha.5 可读。依赖 HTTPS 代理时不要在旧版本联网。

## Preview 0.10.0-alpha.7 · 命名配置待验

按[命名配置 P1–P4](windows-remote-services.md)在隔离 Windows 11 设备和合成服务中验收。记录包摘要、槽位、请求数与结果类别。记录中不放配置名、端点、原文、图片或密钥。

- 从 alpha.6 带默认配置升级。OCR 和翻译各保存两个命名配置，覆盖同一地址不同模型、不同地址同一模型和不同目标语言。重启、降级修改默认项、重新升级，核对所有条目和另一安装身份未被覆盖。
- 中英文窄屏与键盘下新增、切换、改名、冲突、取消、删除和重新保存。只有选中的草稿用于手动连接测试。确认期间修改配置或取消时，新请求为零，过期响应不再显示。
- 按[地址与模型复用 F1–F4](windows-remote-services.md)从草稿新建同用途配置及跨用途配置，只补空白字段。检查完整地址匹配、路径大小写、端口与错误输入。保留手工输入和目标语言。取消不写入，修改来源后副本不变。菜单不展示地址或密钥。
- 工作窗口选择配置时检查无密钥读取、无网络请求。载入成功后应清除密钥输入、已保存勾选及旧结果，保留原图或输入文字。重选密钥后再确认发送。验证同用途同地址更改密钥的影响，以及不同用途的隔离。
- 模拟条目损坏、读取权限不足、选项消失、保存中断和并发更新。不得自动改用默认项。仅经确认清理损坏项，保留健康配置和密钥。恢复后须核对设置并保存才可解除发送暂停。

## Preview 0.10.0-alpha.8 · 导出提示待验

按[导出 E1–E3](../specs/features/windows-export-summary.md)在 Windows 11 上使用合成白板与测试图，不保留桌面或私人图像。

- 中英文、明暗主题、窄屏、混合 DPI 下用键盘打开导出面板。64 × 48 透明白板加 2 像素边框、3 像素阴影，改变圆角、缩放或颜色，核对预告保持 74 × 58。取消后原图尺寸与透明度不变。
- 对照快存与另存的 PNG、JPEG、WebP，在独立查看器核对解码尺寸。留空背景检查 JPEG 白底及其余两种格式保留透明度。换成指定颜色检查整张图不透明。
- 检查非法颜色、超面积和 WebP 单边超限，确认旧尺寸消失或出现对应建议。单边超限时仍可复制及另存为 PNG。检查 OCR 和扫码跳过装饰，贴图原位编辑不可展开导出样式。

## Preview 0.10.0-alpha.8 · GIF 帧操作待验

按[GIF 静态副本 G1–G4](../specs/features/windows-gif-frame-copy.md)在 Windows 11 上用帧号、颜色各异的合成 GIF 验证。记录帧号与结果，不保留用户剪贴板、路径或图像。

- 选择有限与无限循环、快慢帧。在播放、暂停或结束状态打开右键菜单并等待，核对帧号与画面不变。关闭菜单检查原速率与播放状态，覆盖隐藏、最小化、重播、1/2 逐帧及首尾循环。
- 在中英文界面用键盘与鼠标新建静态贴图，独立标注、旋转、关闭和按设置重新打开。原动画仍可播放。检查 Ctrl+C 的静态像素与复制原 GIF 的元数据提醒。
- 展开后取消转换应保留动画。确认转换后不得再调速或播放，原文件不变。检查 12 窗上限、像素上限、仅首帧可用和错误文件的提示，不丢失来源。另用微小贴图检查帧号和容量提示能否完整读出。

## Preview 0.10.0-alpha.8 · 字体范围待验

按[字体记忆 B24](windows-beta.md)验证中英文悬停和读屏说明。文字与编号各选不同字体，切换工具后应分别保留。修改已选标注的字体时，新标注的字体保持不变。开启样式记忆，重新开始编辑，字号按工具恢复，字体从微软雅黑开始。缺少对应字库时核对系统回退。检查样式中没有字体名、输入文字或图片。

## Preview 0.10.0-alpha.8 · 托盘与快捷键待验

- H1 在中英文、普通启动与登录启动下检查图标，悬停时核对当前快捷键、右键区域截图和左键双击设置。交换、禁用或重新录制后检查提示和菜单同步。正常启动无新弹窗。
- H2 在受控环境分别占用截图、贴图或两组键。只提示一次冲突，列出对应操作和实际按键。系统关闭通知时，托盘菜单仍能完成两项操作。未执行贴图指令前不应读取剪贴板。
- H3 依次释放按键，等待自动恢复。检查菜单不再标为不可用，悬停显示已恢复的截图键，重试不重复弹窗。退出后两组键均可被其他程序注册。
- 按[首次使用 B23](windows-beta.md)单独记录五名初次使用者中独立完成首次复制的人数。目标至少四人。此项待真实试用。

## Preview 0.10.0-alpha.9 · 恢复完整贴图待验

按[缩略图恢复 P1–P4](../specs/features/windows-thumbnail-placement.md)在 Windows 11 上使用双色合成图。一侧包含仅用于测试的隐藏区域。

- 单次或连续缩略、移动到不同缩放的左侧或上方屏幕，再恢复。核对当前左上角、缩略前窗口的物理尺寸和倍率。拔下副屏后验证仍可操作，其他窗口的位置和层次不受影响。
- 分别在缩略前、缩略后最大化，再恢复完整贴图。退出最大化后检查普通窗口的物理尺寸。切换到另一应用后恢复，确认焦点未被抢走。分别在缩略前或缩略期间锁定，确认窗口位置和大小保持不变。覆盖贴图分组、隐藏、找回与关闭。
- 缩略时逐项复制、另存、快存、OCR 和扫码，核对只含选中像素。完整另存保留整图。旋转或标注时先恢复完整图，取消标注后仍为原图。

## Preview 0.10.0-alpha.9 · 滚动截图首帧归属待验

[RC3 的 Windows Server 2025 开发对照](https://github.com/KnowSky404/Pinora/actions/runs/52562077639)使用 [c96081d 的测试代码](https://github.com/KnowSky404/Pinora/blob/c96081d68aa6199f2177c60134d7ec1af3bc6fc1/apps/windows/tests/Pinora.Windows.Tests/ScrollWindowProbe.cs) 创建两个同位置的外部合成窗口。实时查找选中第二个窗口，首帧绑定在预览前拒绝替换。第三个分层窗口可用于智能选区，冻结、实时查找、采样与滚轮检查均拒绝滚动。预热 5 次后单次窗口枚举 40 组中位数 0.013 ms、P95 0.019 ms。此结果只覆盖该测试机的窗口数量，测试辅助进程未随应用交付。

按[窗口归属 S1–S4](../specs/features/windows-frozen-scroll-target.md)验证。使用两份合成页面，窗口位置与尺寸相同。只记录结果、版本和时长。

- 普通截图与 WGC 各测一次。冻结后、按 L 前交换窗口，另测同进程新窗口、不同进程、部分遮挡、设置窗口、窗口移动和关闭。必须要求重新截图，不弹首帧预览，不向替代窗口发送滚轮。
- 首次预览后、首段采样中及暂停恢复时替换窗口。检查不接纳新窗口像素，恢复原窗口后可继续。仅改变选区外的窗口不应阻断。取消不显示新预览。
- 分别用另一渠道的透明贴图、鼠标穿透贴图、带孔窗口和排除捕获的窗口覆盖选区。检查拒绝滚动且不透过浮窗选择下层目标。另测常用浏览器、文档、终端和最大化窗口的兼容性。
- 同窗口上、下滚动及固定栏继续可用。F5 按新窗口重新绑定，F7 不允许滚动。窗口智能选区仍可选中设置窗口。对照 alpha.8 记录窗口较多时的遮罩出现时延。

## Preview 0.10.0-alpha.9 · 跨屏裁剪待验

按[跨屏裁剪 D1–D3](../specs/features/windows-display-crop.md)在 Windows 11 x64 上使用合成色格。记录版本、缩放、坐标、时延和资源统计，不记录实际桌面或剪贴板。

- 双 4K 相邻与错位，副屏放于左侧或上方，混用 100%／150%／200% 缩放。选区跨越交界、空洞和单像素边缘。检查直接复制、保存和原位标注的物理坐标与颜色，空洞为黑色。F7 回放应使用当时的帧。
- 在进入原位编辑时取消或拔下屏幕，不应弹出过期编辑器或交付半张图。恢复布局后能再截图。确认超限选区被拒绝，滚动截图仍可拼接。
- 同机对比 alpha.8 与新版本各 30 次。按[性能规范](performance.md)记录托管堆、私有字节、句柄、延迟和回到空闲后的趋势，区分 WPF 原生存储与临时托管像素。

## Preview 0.10.0-alpha.9 · 本地暂存清理待验

在 Windows 11 隔离账户的临时固定盘目录使用合成图片。按[本地加密文件清理 C1–C4](../specs/features/windows-archive-cleanup.md)复核。记录操作、结果和残留文件数量，不记录图片、名称、用户路径或凭据。

- 启用暂存、保存快照与分组。正常迁移、关闭、重复删除时，核对只删除所选文件和对应写入暂存。其他缓存和手动快照独立保留。
- 仅在测试目录中使旧缓存文件被独占或无法访问，再分别迁移和关闭。两者都应明确提示可能残留。重启后验证新位置正常或暂存已关闭。释放占用、恢复访问，再核对旧文件仍在。
- 保留原件，用测试用的目录联接或同名普通文件阻断路径。删除快照、分组应失败且不损坏原件。恢复目录后重试，确认可读并能删除。完成后清除测试目录。
- Windows 托管 CI 另测快照、写入暂存和分组目标被文件符号链接替换。具备文件符号链接创建权限的本地测试进程可设 `PINORA_TEST_FILE_LINKS=1` 启用同样三例，验证链接和原件均保留。日常运行应用无需此权限。
- 两条渠道使用同一自选缓存目录。关闭或迁移 Preview 暂存后，确认 RC 文件与对应的写入暂存保留。独立检查两线各自的快照、分组和重启恢复。

## Preview 0.10.0-alpha.9 · 长图方向与容量待验

用离线合成行号页按[方向与容量 R1–R4](../specs/features/windows-scroll-limits.md)检查，不记录页面或显示器内容。

[托管 Windows 对照](https://github.com/KnowSky404/Pinora/actions/runs/52571459079)在 8061a55 上使用独立的合成渐变窗口。上下各偏移 8 行，两次手动拼接均有效。自动模式选择相反方向时，均在第二帧加入前暂停，窗口收到 0 条滚轮消息。随后正向对照收到 1 条。验证后撤下临时窗口，保留方向、容量、撤销与预览回归。真实浏览器和硬件滚轮仍按下列步骤检查。

- 自动向上与向下各测一次。首段开始前让页面反向移动少量，核对停在原预览、未拼入反向内容、未多发滚轮。手动第一次可任选方向，成功后不能反向。撤销到首帧后允许重新选择。再以固定栏和小幅变化模式复测。
- 窄视口分别接近和达到 16384 行，宽视口接近 1600 万像素。单步超限后缩小幅度可重试。填满容量或到 128 帧后不继续采样，保留检查接缝、裁剪和编辑。初始选区需至少还能放一行。普通截图上限不变。
- 有剩余段数时撤销后可继续。用完 15 段后撤销至少保留两帧并可输出。复查遮挡、移窗、F7、暂停和取消不绕过窗口校验。

## Preview 0.10.0-alpha.9 · 暂停长图的屏幕切换待验

[托管 Windows 对照](https://github.com/KnowSky404/Pinora/actions/runs/52574271029)在 ec82d0a 用独立窗口提供合成渐变。两帧 96×64 拼至 96×72，设置顶裁 3 行、底裁 2 行，再向应用发送显示和工作区变化消息。继续采集被阻止，交给编辑器的 96×67 图像与合成内容逐像素 RGB 一致，窗口收到 0 条滚轮消息。验证后移除临时窗口。设备热插拔仍待验。

使用离线合成内容，按[显示变化 K1–K4](../specs/features/windows-scroll-recovery.md)验证。在 100% 和混合缩放屏、含负坐标的布局及小工作区重复。

- 先在首帧和采集中断开副屏，应取消。另拼接至少三帧，再在暂停预览输入上下裁边后调整工作区、拔屏。窗口留在可操作位置，输入不丢失，继续采集、自动滚动和速度入口不可用。
- 在两次变化之间撤销一帧。不得撤回单帧。核对裁边后编辑图的尺寸与首末行，贴图不沿用失效的选区。再次截图确认 F7 和区域历史没有保留失效内容。
- 预览空闲 50 秒后重复改变工作区，不应重置警告。10 秒后放弃。另测主动继续编辑、托盘取消及退出，不产生自动导出或后台恢复文件。

## Preview 0.10.0-alpha.9 同步 RC5 · 标注焦点与输出待验

[RC4 对照](https://github.com/KnowSky404/Pinora/actions/runs/52573709847)在未改动的应用代码上复现 5 项失败。中英两种界面的线宽和效果滑块共触发 2 次复制、2 次应用贴图回调。独立编辑器中的选中线条提前结束修改。用合成位图和内部回调拦截，未写入系统剪贴板。

按[标注焦点 F1–F3](../specs/features/windows-annotation-focus.md)在 Windows 11 使用无敏感内容的测试图。

- 截图和贴图分别进入原位标注。用 Tab 聚焦线宽、马赛克强度，按方向键调值和 Enter。保留当前滑块焦点，不复制或应用贴图。返回画布后按 Enter，只完成一次。再用鼠标操作确认按钮。
- 修改选中的线段、绘制含两个顶点的折线，在调节滑块后按 Enter 保留草稿。回到画布再按 Enter，提交当前对象。复核文本、中文输入法、颜色弹窗和独立编辑器。

## Preview 0.10.0-alpha.9 · 整图缩略待验

按[整图缩略 T1–T4](../specs/features/windows-whole-thumbnail.md)用合成双色图验证，右侧作为不可分享区域。仅本地处理。

- 对静态图用菜单和 Shift 双击交替缩略与恢复。复查普通双击、Ctrl 点选、按住 Shift 拖动暂停吸附、取色、编辑和处理中的快捷操作。播放或暂停 GIF 不切换，新建的静态贴图可单独切换。
- 复验 32、160、1024 DIP 上限，小窗、锁定大窗滚轮首步、最大化和跨混合缩放屏移动后恢复。锁定时窗口不动，恢复保持缩略前倍率。在 32 DIP 缩略下分别使用 16000×500 与 1×1 像素，检查向外滚不反向、向内滚按实际倍率逐步缩放。
- 先旋转或标注，再整图缩略，确认复制、保存、快速保存、识别和扫码仍使用完整像素。从整图缩略转为仅左半区，再选满当前范围。Shift 双击不展开，五项输出仅含左半区。显式另存完整贴图可取回两侧。

## Preview 0.10.0-alpha.9 · 尺寸面板按键待验

- N1 按 D，保存一个有效选区预设。修改宽度，在名称框输入中文并用 Enter 上屏。再按 Enter，数值草稿和面板都应保留。
- N2 用 Alt+↓ 展开列表，分别用 Enter、Esc 收起列表。核对宽度草稿没有被应用或重置。需要替换数值时可明确点击「载入」。
- N3 在宽度框按 Enter 生效。重新编辑并在列表收起时按 Esc，回到修改前的选区。验证按键长按、读屏及小屏滚动可达性。

## Preview 0.10.0-alpha.9 · 键盘放置文字与编号待验

按[键盘放置 A1–A4](../specs/features/windows-keyboard-labels.md)检查中文和英文、普通与高对比、读屏和中文输入法。使用合成空白画面，剪贴板预放无敏感内容的标记。

- 用键盘在截图浮层、贴图、独立编辑器选中工具。用 E 从按钮回到画布，空格开始输入。核对落点对应当前屏内可见图像的中心，包含跨屏选区、滚动后的长图、负坐标和 100% / 150% / 200% 缩放。
- 输入法组词和空格选词应保留原生行为。首个 Enter 只确认本条，Esc 放弃本条，剪贴板保持原值。编号可以不写说明，取消不占序号。核对撤销、重做和应用到贴图后的像素。
- 在按钮、文本框、下拉列表、滑块上按空格，长按空格或同时拖动鼠标，确认没有新增标注。冲突时记录工具、焦点及输入设备，勿记录输入内容。

## Preview 0.10.0-alpha.9 · 多屏取色待验

[Windows 合成对照](https://github.com/KnowSky404/Pinora/actions/runs/52585840192/job/162714377844)在两张不同颜色的冻结图重叠处按一次 F2，旧分派先后尝试红、蓝两次写入。回调模拟剪贴板忙碌，未写入系统。实际设备可能只报告一个镜像屏幕。

- P1 使用纯色和 RGB 网格，从负坐标移动到屏幕边缘。中心色应与同一位置的 1 × 1 无样式裁剪一致。重叠时按最后覆盖该点的冻结帧取色，一次 F2 只提交一次。
- P2 用方向键跨接缝，按 F3 循环格式。无屏幕的区域隐藏放大镜，不复制旧颜色。再分别检查回放、普通截图、WGC 与贴图的局部取色。
- P3 在隔离测试账户以合成内容模拟剪贴板忙碌。F2 应提示重试，不切换到另一帧。恢复后再按 F2，确认颜色正确，截图会话仍可继续。

## Preview 0.10.0-alpha.9 · 键盘轮选待验

在截图、贴图与独立编辑器用合成文字验证[键盘轮选 V1–V4](../specs/features/windows-keyboard-label-selection.md)。

- 将两个编号放在同一位置。按 V，再按空格，确认从最上方开始循环。方向键与 Shift 加方向键共移动 11 个源像素，撤销并重做。单纯轮选不占撤销记录。
- 轮选时检查滚动、缩放、第二浮层和部分出屏的文字。将纯色遮盖或马赛克覆在文字或编号说明的一角，检查属性框与读屏反馈均不载入被挡内容。
- 编辑颜色为无效值，或调整尚未应用的像素效果，轮选不得丢弃草稿。另验输入法、文本框、按钮、长按空格、鼠标拖动与 Ctrl 组合键。

## Preview 0.10.0-alpha.9 · 跨窗工具栏导航待验

按[工具栏导航 J1–J4](../specs/features/windows-annotation-tab.md)检查贴图、跨屏截图和独立编辑器。分别测试宽窗口、窄窗口与自定义命令顺序。

- 仅键盘操作。贴图画布按 Tab，跳过不可用项，选择文字。在工具按钮按 E 回到原画布，空格输入、Enter 确认。按 V、空格选回文字，按 Tab 进入工具区并编辑属性。检查「更多」菜单 Esc 回到入口，确认前无复制或应用贴图。
- 两块不同缩放的屏幕分别聚焦画布。从没有工具栏的一屏按 Shift+Tab，读屏应报出工具区最后一项。正向进入工具区再按 E，回到原屏。确认选区、缩放、滚动位置和撤销历史不变。
- 同一窗口的 Tab 顺序保持不变。输入法组合、编辑文字、下拉选择、拖动和待确认效果期间，核对焦点与草稿。再测长按、Ctrl+Tab 和切出应用后返回。

## Preview 0.10.0-alpha.9 · 跨屏微调待验

- N1 在水平、上下排列的两屏双向拖选。保持两屏均有选区，分别用方向键平移、Ctrl 加方向键扩边及 Ctrl+Shift 加方向键缩边。操作栏和默认按钮焦点应留在松开鼠标的屏幕。
- N2 用 Shift 加方向键将窄选区移出原屏。仅此时切换到仍有选区的屏幕。移回跨屏区域后继续保持新的操作栏屏幕。
- N3 对照 100%、150%、200% 混合缩放的 RGB 网格，检查 1 和 10 个物理像素的位移、尺寸和输出。复核拖选取消、尺寸面板、选区历史和贴图位置。

## Preview 0.10.0-alpha.9 同步 RC6 · 贴图复制与近期图片待验

维护线在临时 Windows Server 2025 桌面上，设置容量为 1 并开启自动暂存。原有一张 16 × 12 的合成星标图。在 240 × 160 贴图上添加遮盖，复制后关闭编辑器。两轮均实际写入了测试剪贴板，原贴图不变。

| DEV 对照 | 近期版本增量 | 内存及重新打开的暂存 | 加密文件 |
| --- | ---: | --- | --- |
| [RC5 应用 · b0e2a64](https://github.com/KnowSky404/Pinora/actions/runs/52591035691/job/162732310351) | 2 | 240 × 160，无星标 | 已重写 |
| [RC6 应用 · b7154e0](https://github.com/KnowSky404/Pinora/actions/runs/52591447907/job/162733775982) | 0 | 16 × 12，原星标 | 字节不变 |

第二轮同时确认普通截图仍按设置加入列表。实写剪贴板的[临时用例](https://github.com/KnowSky404/Pinora/blob/b7154e03670979fa89ef7e06a0fddf1a75300e34/apps/windows/tests/Pinora.Windows.Tests/PinHistoryProbe.cs)仅用于隔离托管桌面。常规回归用内存回调验证像素、路由、失败与取消。

按[贴图复制 P1–P4](../specs/features/windows-pin-copy-retention.md)在隔离的 Windows 11 账户使用合成图复验。

- 分别用剪贴板和文件新建贴图，按 E 添加编号并遮盖一角。按钮复制及画布 Ctrl+C 后在本地粘贴检查像素，编辑器仍能撤销。放弃未应用的修改后检查原图。
- 近期上限设为 1，先放入一张星标图。分别关闭、开启自动暂存，重复复制和取消，重启后核对预期列表。测试另存、快存、白板和普通截图输出。
- 让其他测试程序短时占用剪贴板，失败后重试。写入期间关闭编辑器，检查取消后没有迟到写入。系统剪贴板历史与应用的近期列表分别核对。
- Preview 单独复验。分别给两条渠道设置容量和星标图。贴图编辑器收起详情，Shift+Tab 再按 E 回画布，Ctrl+C 复制。核对遮盖、窗口与两线的近期列表。

## Preview 0.10.0-alpha.9 · 尺寸错误后继续选区待验

按[确认前的尺寸保护 Z1–Z4](../specs/features/windows-capture-size-recovery.md)使用无敏感内容的测试画面。

- 在 31 行选区按 L 或选菜单中的滚动截图，检查原选区仍在，提示可读，焦点可继续使用。Ctrl+下扩至 32 行后重新尝试。另测不改尺寸直接复制，复核结果精确为 31 行。
- 使用间隔较大的显示布局，选择覆盖空白区且超过 4800 万像素的矩形，分别测试 Enter、贴图、标注和其他输出。留在截图界面且不调用输出。缩小矩形后可正常重试。检查 Backspace、Esc、F5 和读屏。
- 回放画面的滚动限制优先。有效尺寸遇到窗口被替换或遮挡仍应拒绝滚动。真实 HDR、WGC 和多屏组合分别记录。
- 超限后单击原框另一屏的内部，不拖动。再尝试输出，只在新操作栏所在屏显示警告。用 Ctrl+Shift+方向键逐步缩小，在中间尺寸仍超限时不得扩张或输出。

## Windows 0.9.0-rc.7 · MicroBin 附件起点待验

按 [M1–M4](../specs/features/windows-microbin-prefix.md) 验证。[RC6 应用加回归用例](https://github.com/KnowSky404/Pinora/actions/runs/52596039804/job/162749505939) 的 355 项原 Windows 用例通过，8 组错误或缺失范围均误报成功。对照使用内存响应和固定合成标识。未向真实服务发图。

- Windows 11 隔离账户使用受控 HTTPS 服务及合成 PNG，先拒绝确认，检查零请求。然后确认，分别测试普通 200 和范围为 `bytes 0-7/总长` 的 206，PNG 文件头正确时才显示链接。默认不自动复制。
- 请求前 8 字节。将含合法 PNG 标识的片段标为从第 8 字节起，或在 206 响应中省略、重复、损坏范围。不得提示成功、显示或自动复制链接。故障期间保留回执，修复后重新确认只复查附件。整个过程只允许一次图片 POST，管理员复查可能重新登录。
- 分别测试取消、关闭、超时、短响应和损坏 PNG 标识。已验证窗口关闭后检查链接为空、不可撤销恢复、两种复制均停用。不得清除系统剪贴板。只记录状态类别、次数与脱敏证据，不记录私人链接、图片、Cookie 或凭据。
- Preview 在专用账户分别通过 SOCKS5 与 HTTPS 代理，依次模拟 503、错位 206 和正确的 206。确认三次登录、一次图片提交和三次附件检查。不得改用未确认的网络路径。

## Preview 0.10.0-alpha.10 · 远程设置加载待验

按[服务页加载 L1–L4](windows-remote-services.md)验证。使用专用测试账户与合成配置，记录状态和次数，不保留密钥、原始地址、路径或截图。

- 只打开常规设置，确认无服务草稿读取。首次进入「远程服务」时用中英双语、读屏与键盘检查加载提示。加载中往返切换其他页并修改延时，原有输入和未保存提示不丢失。
- 从「关于」进入网络与代理，核对选中项与焦点。立即切走应保留当前焦点。模拟慢读取，在完成前保存或取消其他设置并关闭，再打开窗口，核对旧异步结果未写回。
- 分别模拟凭据管理器权限不足、代理记录损坏、命名配置损坏、未完成事务及另一窗口更新。核对阻断、重试、冲突与原有恢复流程。服务页未主动测试连接时不应产生网络请求。

## Windows 0.9.0-rc.8 · 导出样式与折线草稿待验

按[导出字段焦点 D1–D3](../specs/features/windows-export-field-focus.md)使用合成画面和隔离剪贴板。分别在独立编辑器和截图原位标注中画三点折线，保持草稿。

- 打开输出样式，逐项修改圆角、边框、阴影和强度。按退格应只修改字段，回车后折线仍保留全部顶点。检查边框色、阴影色和背景色的回车，以及调色弹窗和输入法优先级。
- 返回画布后退格只删最后一个点，回车完成两点折线。原位截图再按回车才复制一次。核对撤销、重做、Esc 取消与文字标注仍按原规则处理。
- 分别检查中文、英文、读屏、跨屏和不同缩放，贴图原位标注仍不提供导出样式。清空测试剪贴板。
- 在 Preview 0.10.0-alpha.10 另测跨屏选区。在副屏开始折线，按 Tab 到另一屏的操作栏，在边框输入框按退格，再将焦点移到工具按钮，按 E 返回画布。核对起点不变，焦点返回副屏。

## Windows 0.9.0-rc.9 · 另存和日志导出待验

按 [S1–S3](../specs/features/windows-save-target.md) 只在独立的临时目录与专用账户验证，使用合成图及测试文字。

- 另存 PNG、JPEG、WebP 和导出诊断日志。已有文件应只询问一次，能看清完整目标，默认否。拒绝后重选、取消、更名和确认覆盖。分别核对中文、英文、读屏、键盘焦点及扩展名。
- 新文件在编码期间被另一进程创建、只读目录、断网共享目录或无权限时，核对对方文件、原图及诊断记录仍在。检查提示、恢复编辑器、重试、临时文件、历史和退出。恢复时改选新位置，只记录成功输出一次。
- 关闭设置后不再弹出询问。核对拒绝和取消时选中文件不因原生对话框进入系统最近文档。快存重名自动编号。旧版本、两线安装和升级按常规预检与 Windows 11 设备流程重新验收。
- 在 Preview 0.10.0-alpha.10 另测编辑期间修改默认格式、JPEG 质量和快存目录。另存仍使用预览时的格式及质量，快存读取新目录。核对诊断导出仍使用 Preview 身份。

## Preview 0.10.0-alpha.10 · 设置保存与样式记忆待验

使用隔离账户和合成内容。禁止对真实凭据制造故障。

- K1 启用样式记忆，打开设置后截图并编辑。样式写入期间保存不可用，结束后原草稿仍能正常保存。
- K2 在测试环境模拟仅最后清除恢复标记失败。确认提示后分别让样式写入成功或失败，保存按钮始终禁用，不应重复提交。普通设置和服务保留已保存状态。
- K3 关闭重开，未核对前不能发送。核对并确认后保存，仅成功清除标记后可继续操作。

## Windows 0.9.0-rc.10 · 最大化贴图与截图恢复待验

按 [M1–M3](../specs/features/windows-maximized-pins.md)，以合成图建立两张置顶贴图。分别用 Win+↑ 和系统最大化命令验证。

- 依次截图并另存、复制、贴图、取消选区、结束滚动截图。每次隐藏后核对交付结果、最大化状态、顺序及还原后的位置。不要再现交付前的恢复异常。核对先前隐藏或中途关闭的窗口不被重开。
- 测试托盘隐藏、显示全部、单独找回与分组切换。主动开始标注可聚焦工具栏。切回其他应用输入文字，恢复贴图或显示全部时，贴图及工具栏均不得抢走输入焦点。按编号找回仍能主动选中目标。
- 双屏不同缩放、最大化屏幕断开、锁定位置、点击穿透、GIF 和标注期间重复验证，检查普通与最小化窗口状态。
- 在 Preview 0.10.0-alpha.10 另测最大化贴图正在标注时，经截图或托盘恢复不会抢焦点。主动切回工具栏可再次聚焦复制按钮，仍可用 E 回到画布。

## Preview 0.10.0-alpha.10 · 分享配置待验

用隔离账户和合成数据验证[分享配置 U1–U4](../specs/features/windows-sharing-profile.md)。只记录脱敏状态，不记录地址、图片、账号、密码或回执。

- 载入分享设置前检查无预读密码。载入同一地址和另一地址时都应清空输入密码与已保存密码勾选，不登录、不上传。无配置、损坏和拒绝读取时保留原输入。
- 在隔离测试中，分享窗口确认保存或删除期间，使用测试夹具更新原记录。继续操作不得覆盖较新的记录。另测直接取消，以及先打开设置、在分享窗口改动后再提交设置旧草稿。
- 遇到中断标记时停止载入，进入设置复核。确认后仍可单独修复或移除可读取的损坏记录，标记应保留。检查本机翻译正常，不产生代理、密码或其他服务配置变化。

## Preview 0.10.0-alpha.10 · 远程结果复制待验

按[结果复制 R1–R4](../specs/features/windows-remote-result-copy.md)检查经授权的隔离测试环境。用合成文字和图片，不用私人截图或生产密钥。

- 中英文界面分别核对远程识别和翻译结果。用键盘选取一行、连续空格、跨行文字和表情。切到复制按钮，仍能看到选段，读屏应报出当前范围。粘贴到本地空白文档逐字符比较。
- 单击结果框清除选段后检查“复制全部结果”。远程原文框内的选择不改变复制范围。更换模型或目标后确认旧结果和选段消失，按钮禁用。剪贴板被占用时不重试全文。
- 只有明确确认才可发送。核对整图与原文输入的发送范围。关闭测试窗口后清除测试剪贴板内容。

## Preview 0.10.0-alpha.10 · 取消上传与复查前的复制选择待验

按 [Q1–Q4](../specs/features/windows-receipt-controls.md) 在隔离账户使用合成图像和受控服务。用系统历史和同步均关闭的测试剪贴板，核对写入次数。不得记录原图、真实 URL、凭据或 Cookie。

- 准备网络设置期间按 Esc，保持窗口并允许重试。确认框点否，再确认后改变网络策略，分别核对没有请求。提交后丢失响应时不得再次上传。持续按住 Esc 直到请求退出，不应误关上传窗口。
- 取得回执后模拟附件请求失败或按 Esc 取消，地址和配置仍锁定。取消勾选自动复制后重新确认，只复查附件，核对本轮总计一次图片 POST。检查手动链接和 Markdown 两种复制。另测保留勾选时确认后仅自动写入一次。
- 主动关闭正在复查的窗口，随后释放测试服务的有效响应，不出现迟到的链接或剪贴板写入。退出并重新打开后不恢复先前回执。测试中英双语、小窗、读屏和键盘焦点。

## Windows 0.9.0-rc.11 · 截图交付窗口待验

按[窗口可达性 D1–D3](../specs/features/windows-visible-capture-dialogs.md)检查。仅用隔离账户、临时路径和合成图案。

- 同时打开普通、置顶和隐藏贴图。将一张置顶贴图切到黑色背景并最大化。长图拼接后编辑，直接另存后取消，再模拟目录拒绝访问。确认编辑器可以操作，普通贴图仍显示，置顶贴图不盖住按钮。嵌套窗口关闭后继续编辑。再按 Ctrl+T 贴出新图，确认它在旧最大化贴图前，原输入框保留焦点。
- 另存时检查原生文件选择和同名替换询问。在已有文件上选否并重新选择，核对原文件内容。关闭后检查窗口层级、原始最大化状态、焦点和原来隐藏的贴图。另测退出、窗口中途关闭、跨屏 DPI 及标注工具栏。
- 检查近期图片、白板、识别和翻译工作窗。在断网环境下打开后取消，确认没有新增自动写入、上传或剪贴板变化。
- 在 Preview 0.10.0-alpha.10 重复上述验证。另测正在标注的最大化窗口、整图缩略、逐帧 GIF 和多个已隐藏分组，确认原有交互和恢复顺序不变。

## Preview 0.10.0-alpha.10 · 贴图失败后保留原图待验

按 [F1–F4](../specs/features/windows-pin-output-recovery.md) 验证。仅使用合成图案。

- 打开 12 张贴图，隐藏其中一张，另一张置顶并最大化。截图按 P，确认提示和新截图仍在，置顶贴图暂时隐藏且普通贴图可见，退出恢复窗口后可见性、窗口状态和原有顺序不变。另存 PNG 后核对尺寸、像素与近期记录。再测直接关闭、复制及结束本次编辑后关闭一张旧贴图，再次正常贴图。使用托盘隐藏并显示全部贴图，核对最大化状态、位置及其他窗口的输入焦点。分别验证英文和中文。
- 测试总像素超限、启动后取消、退出、屏幕布局更改及回放入口。已打开编辑器中再次失败仍保留原窗口。取消不自动复制、写文件或更新历史。
- 另存失败和取消后更改样式，按记忆开关验证下一次独立编辑。模拟样式写入失败，检查没有第二次输出或多开的恢复窗口。

## Preview 0.10.0-alpha.10 · 贴图分块变换待验

按[贴图变换 T1–T3](../specs/features/windows-pin-transform-tiles.md)在 Windows 11 用合成图验证。

- 用 239、240、241、481 像素宽的非方形透明图、长窄图和 4K 画面。四边设置不同颜色和透明度。依次镜像、旋转、灰度、反色。对照复制原图、复制当前画面和保存像素，核对透明边缘、尺寸与末块。
- 多窗口同时变换时关闭其中一张，确认无残留的未完成画面。另测整图缩略、跨屏 DPI、锁定、顺序和编辑后撤销。
- 按[性能记录](performance.md)分别测冷、热两轮。记录输入响应、显示延迟、进程峰值和关闭后回落情况，区分托管临时缓冲与 WPF 原生内存。

## Preview 0.10.0-alpha.10 · WebP 分段导出待验

按 [W1–W3](../specs/features/windows-webp-strips.md) 在 Windows 11 x64 设备上使用合成图片。保留版本、构建与去标识的统计值。

- 用 4K 截图、带透明背景的白板、半透明边缘、单色和跨分段的细线导出无损 WebP。用独立解码器对照同版整图转换的四通道结果。检查最后一行及宽度 16384、16385 两侧。
- 预热后交替导出，分别记录当前线程托管分配、进程峰值、保存耗时与取消响应。注明是否包含源图生成、格式转换、样式和落盘。
- 保存前和写入中取消，测试目标目录拒绝写入和已有同名文件。核对原文件内容与临时文件清理，另测 PNG 和 JPEG 正常。

## Windows 0.9.0-rc.12 · 贴图取色待验

按[取色 C1–C3](../specs/features/windows-current-pin-color.md)在 Windows 11 x64 用合成图验证。

- 暂停双色 GIF，鼠标停在图像中间，依次按 M、F2、2、F2、F3、F2、1、F2。逐次核对当前帧颜色与格式，确保按 Esc 退出后不写入。
- 反色后对照原图和局部缩略图。检查高 DPI 跨屏、放大后滚动、黑边、滚动条和指针已移出图面时的剪贴板。
- 连续播放时用 F2，复核暂停位置和播放速度未被操作改变。另测系统剪贴板被占用时的提示。
- 在 Preview 0.10.0-alpha.10 另测整图缩略、暂停并逐帧切换后新建静态贴图、滚动条、隐藏和最小化。截图放大镜跨屏时仍只复制一次。

## Windows 0.9.0-rc.13 · 测试远程 OCR 模型待验

按[结果保护 S1–S3](../specs/features/windows-retain-ocr-result.md)在隔离的 Windows 11 x64 上用合成文字和图片验证。仅在已授权的测试服务和测试凭据下进行网络操作。不要保存请求、地址、图片、响应或密钥。

- 用合成图片得到一段文字并选中一行。先拒绝一次样图测试，确认请求数不增加。重新同意测试，核对仅发送生成的样图、识别指令和必要参数。
- 分别验证模型匹配、不匹配、离线和主动取消。测试结束后检查原图、原说明、选择范围、结果文字与复制状态。不要重复提交原图。
- 更换模型、地址或凭据，检查旧结果失效。执行正常识别与关闭时取消，验证迟到回复不会恢复旧结果。
- 在 Preview 0.10.0-alpha.10 另测选段复制、代理设置改变、关闭中断和翻译样例。关闭后不得回填原文。使用真实凭据时只走常规确认，不接入测试传输。

## Preview 0.10.0-alpha.10 · 重试本机识别与扫码待验

按[识别重试 O1–O4](../specs/features/windows-ocr-retry.md)使用合成文字、空图和测试条码。只记录操作与状态。

- OCR 选取词框、分栏和文字。重新识别期间检查无法复制、翻译、修改文字选择或更换布局。按住 Esc 取消，保留窗口、原词框、排版和选段。再单独按 Esc 恢复全文。
- 检查未安装语言、超时和取消后的原结果说明及语言提示，恢复原选段的复制和翻译。仅选择空白时禁用操作。实际空结果应清除旧选择，并停止复制和翻译。
- 对离线扫码执行相同的文字重试。关闭后等待迟到响应，确保没有唤回窗口、覆盖新结果或产生网络请求。检查中英文界面与读屏反馈。

## Preview 0.10.0-alpha.10 · 处理中的贴图复制待验

在 Windows 11 用大图进行旋转或反色，处理期间点复制原图或按 Ctrl+C。应提示稍后重试，处理结束后不自动复制。再次主动复制应得到所选版本的完整图像。另测局部缩略、另存和退出，确保没有迟到的写入。

挂起一次图像复制，分别检查 GIF 原件、源文字和 F2 都不会写入。按住 F2 至处理结束，旧请求不应补发。松开后重新按下，只复制一次当前颜色。

## Windows 0.9.0 · 主线正式版

主线 [0.9.0 正式版](https://github.com/KnowSky404/Pinora/releases/tag/windows-v0.9.0)的[构建身份、验收范围和 SHA-256](https://github.com/KnowSky404/Pinora/wiki/Windows-090)单独记录。Preview 的构建和验收保持独立。

## Windows 0.9.0-rc.14 · 近期图片的日历兼容专项（未单独报告）

项目负责人在 Windows 11 26H2 真机测试主线 [RC.14](https://github.com/KnowSky404/Pinora/releases/tag/windows-v0.9.0-rc.14) 后反馈未发现问题。[验收记录](https://github.com/KnowSky404/Pinora/blob/6afff4dfa4d2738789ef0c141aa17de4d1db7b2b/docs/wiki/Windows-RC14.md)未单独列出包型、内部版本号、专项和升级回退结果。Preview 需独立验收。

按[日历兼容 D1–D3](../specs/features/windows-recent-calendar.md)在隔离的 Windows 11 测试账户中使用合成 PNG 和旧版索引。避免调整设备时钟。

- 使用 2100 年的合法索引时间，选用乌姆古拉历和泰国佛历分别导入。按本地公历日期及秒搜索并关闭重开，核对同一图像、条目总数、名称与星标。检查清除筛选、无匹配及列表排序。
- 另存手动快照，切换日历后恢复，核对本地日期、源文件及快照未变。核对正常日期与已开启的自动暂存，保留设备的原有隐私设置。

## Preview 0.10.0-alpha.10 · 近期图片替换待验

按 [H1–H4](../specs/features/windows-recent-replacement.md) 使用隔离账户和合成记录。

- 相同时间戳和回拨时钟使用模拟数据。核对最新、最早、仅星标与按像素排序，降低上限后核对实际保留项。手动快照和自动暂存重开后名称、星标及顺序不变。
- 筛选隐藏部分记录或全部无匹配，试清空、停止本次记录、恢复快照和导入旧版索引。核对提示中的总数、星标、隐藏、限额与暂存影响。默认否，不展示内容或私有路径。取消后原记录、搜索、选择保持不变。
- 使用损坏文件、慢读取时关窗、成功替换与过低上限。核对仅成功时重置筛选，自动暂存按开关同步。手动快照与旧版源文件保留，索引不因对话框加入系统最近文档。

## Preview 0.10.0-alpha.10 · 旧服务配置与歧义字段待验

使用 Windows 11 独立测试账户和合成数据。不要在真实配置或密钥上构造损坏记录。

- J1 以包含重复地址、重复自动复制开关和缺少用途标识的测试记录尝试载入。当前编辑框与复选框应不变，拒绝时不写设置、不发送。
- J2 再载入同用途完好的命名配置和旧版仅含必需项的默认配置。核对地址、模型与默认值，不自动修复其他槽位。
- J3 覆盖或删除损坏项前选择取消，重启后仍保留原状态。用测试记录依次恢复各版代理，核对更新、OCR、翻译和分享的独立策略。
