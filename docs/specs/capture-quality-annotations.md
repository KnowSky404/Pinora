# 截图画质、平滑交接、升级与标注工具 SPEC（v0.3.0）

## 目标与证据

用户优先级：原始画质和无感、稳定的交互优先；截图延迟只在本轮做最后一次有证据的调整，后续暂不继续性能迭代。本轮交付 PR→rebase 合并 main→Windows x64 NSIS→MicroBin 下载校验，不运行 CI。

当前基线 origin/main=98812536b5cdd1c3bd8dba9dbcf364f7f989916a，主检出干净，未发现开放 PR；保留历史本地分支。最新 Windows 日志 https://example.invalid/raw/aKqRGd 为 v0.2.3、PID18064，共14轮。排除首次后 external 6轮 request→shown 均值299.333ms，button 7轮345.429ms、preflight8.429ms。snapshot198.167/224.286ms、item准备117.667/134ms、overlay81.333/101ms。逐API数据确认双屏 CreateForMonitor 累计约116.5/133.4ms；monitor/factory调用合计各不足0.1ms。bounds两轮累计主线程排队约36.4/39.1ms，原生查询不足0.1ms，无重试sleep。不能承诺截图启动无等待，也不为减少数字移除检查。

确定的问题：App主界面及关于硬编码0.2.2，与包0.2.3不符；selection SVG在提交后移除选区镂空，导致此前原亮度选区骤变为整屏40%黑；选区背景一直保留到输出，结果阶段仍覆盖整个桌面。用户补充：覆盖安装后开始菜单可能仍启动旧内容，且可同时打开两个版本；需检查多安装路径/旧快捷方式/旧进程与重复启动。画质变差主要在框选后的截图/操作栏窗口，不预先认定保存PNG也失真。

待证实：结果窗自动适配/混合DPI/百分比尺寸导致缩放与位置变化；隐藏窗口WebView的DPR更新晚于native布局；安装升级具体路径。画质和闪屏问题以代码根因、浏览器像素对照及Windows验收分别记录。

## 范围、排除与并行文件边界

1. 截图质量 agent：独占 src-tauri/src/image_window.rs、selection.rs、platform/windows_capture.rs、必要的平台几何helper，crates/pinora-core/src/window.rs及相关几何测试，src/SelectionWindow.tsx、SelectionOverlay.tsx、selection.css及对应测试。调查并修复结果窗缩放/位置和冻结背景交接；清除提交后全屏变暗、结果出现后释放全屏背景。只做证据支持的最后一轮延迟调整，不新增常驻录屏/多屏并发/unsafe线程绕过。不要修改ImageWindow.tsx、image-window.css（归标注agent），通过主agent协调布局合同。
2. 标注前端 agent：独占 src/ImageWindow.tsx、ImageWindow.test.ts、image-window.css，新增 AnnotationEditor/annotation绘制与history模块及定点测试。文字、箭头、矩形、椭圆、马赛克；可自定义颜色、线宽、字体/字号、马赛克块大小，候选面板中收纳，提供撤销/重做。保持源分辨率画布和PNG无损，未标注区域不反复缩放；拖动/关闭/Esc/复制/保存/贴图保持可用。须协调toolbar布局需求，避免改原生布局文件。
3. 安装与支持 agent：独占 App.tsx、App.test.ts、vite.config.ts、必要版本类型声明、新日志打开helper/测试、NSIS hooks和安装配置（tauri.conf.json除version由主agent最终统一），单实例helper。核实NSIS升级目录/旧进程/快捷方式，复用已安装依赖或系统API，不新增无关库；单实例重复启动聚焦现有主界面。关于新增打开日志目录，只允许本应用固定日志目录，不接收任意路径。lib.rs、build.rs、capabilities由主agent按清单集成。
4. 主 agent：维护SPEC、文档、版本0.3.0、src-tauri/src/annotations.rs及无GUI验证helper、lib.rs/build.rs/capabilities/contracts和标注提交集成、共享IPC/快捷键协调、检查与浏览器QA、审查和完整交付。子任务不自行commit/push；跨文件修改先协调，不覆盖他人修改。

## 截图与窗口方案

冻结背景用于保持框选和原始像素一致，不等同必须有暗色蒙布。默认采用不改变桌面亮度的选区边框/辅助信息；提交后隐藏选区装饰，结果图解码、布局、显示和焦点校验完成后释放全屏背景。保留失败回退、取消和DOM清理确认，绝不在新图可用前清空唯一画面而显示白帧。

结果图优先保持选区原位置及物理像素比例，工具栏按可用空间摆放，不因给工具栏留位置缩小截图。不强行把超大跨屏图片塞进单屏；若确需预览适配，必须明确标示比例并保证输出像素不变。混合DPI、负坐标、布局变化、窗口client/outer差异、WebView DPR与原生尺寸一致性继续检查。

WGC只对新日志确证的CreateForMonitor与主线程往返评估小优化。若缓存捕获项，必须有类型原生Send/Sync依据、可验证显示器身份、session/layout/Closed失效、有界条目及失败清除，且每次仍创建新frame pool/session并等新帧；证据或失效策略不足则不实施缓存。设备丢失、锁屏、超时、取消、旧图revision/完整性和内存预算不削弱。

## 标注合同与画质

前端保存原始图和有限操作历史，坐标为原始图片像素。Canvas backing width/height始终等于原图尺寸，CSS显示尺寸不作为导出尺寸；文字使用可选系统字体、可编辑字号/颜色，形状支持颜色/线宽，马赛克按选定原图像素块区域处理。导出PNG，不能经JPG或当前缩放预览回读降低画质。未绘制区域保持原始RGBA（浏览器alpha语义另记录限制，截图源通常opaque）。禁止画布历史堆积多个全分辨率副本。

新增仅editor可调用的 commit_annotations(imageId,pngBase64) -> void：前端渲染原图分辨率PNG，原生在capture gate与recent transition保护下校验窗口身份、当前editor generation、可见性、PNG编码/尺寸、输入长度/解码内存预算；失败保持原预览、revision和历史。成功原子替换当前图、递增preview revision并标记未保存、通过现有recent流程保留标注结果；原截图近期项不原地覆盖，仍遵循用户设置的容量淘汰（limit=1时新标注项会淘汰原近期项），不新增永久备份承诺。editor imageId保持同代用于后续输出，前端原图和history不被服务端回读重置。

打开标注面板之前先通过 begin_annotations(imageId) 激活同代编辑会话并递增revision；会话期间替换/清空/近期打开必须走原有确认，提示可能丢弃未输出标注。为最小可靠保护，即使只是打开面板也可能触发额外确认；copy/save后仍保护（可继续编辑），关闭/贴图或成功替换结束会话。open_preview 对已有可见/编辑窗口只激活，不重置generation/history。复制/PNG/JPG/贴图/关闭默认复制之前先提交最新编辑；失败不继续输出旧图并给出恢复错误。不复制直接关闭保持显式跳过语义。快捷键贴当前截图需经editor事件刷新编辑后再走现有pin_preview；显式“从剪贴板贴图”仍读取剪贴板，禁止混淆。编辑期间不允许拖动意外抢走画笔；清理旧generation的晚事件不能污染新图。

## 安装、版本与日志

前端版本从构建时package.json单一来源注入，关于和徽标复用，版本与Cargo/tauri配置一致。固定同一app identifier和安装模式，升级复用同scope已安装路径、替换同一可执行文件并刷新快捷方式。检查NSIS模板现有进程检测/关闭行为，不在安装器中杀所有同名进程或删除用户配置/近期图；对不同scope旧安装不能静默删除未知路径，应明确处理或保留可操作升级说明。重复启动用本应用稳定身份锁并将主界面激活，保护新旧版本残留共存的失败边界。

关于“一键打开日志目录”走固定日志目录native命令及受限capability；使用现有系统打开目录方式，创建目录失败/不支持平台有可读错误，不打印用户凭据。Windows路径与diagnostics实际写入目录一致。不增加自动上传日志。

## 验证、验收与回滚

定点验证：版本来源、日志入口成功失败、安装配置/单实例helper、annotation坐标/边界/撤销重做/马赛克像素、提交身份/尺寸/预算/失败原子性、现有旧图授权/几何/DPI/焦点与清理测试。React变更后做Bun类型/lint/格式/构建；Windows x64 release clippy与交叉build包含新命令和capabilities。Browser plugin not available，使用既有Playwright在880×620/640×480及模拟125%/跨屏布局验证渲染、操作和未标注像素；截图/报告保留到远程证据目录。浏览器模拟IPC不能算Windows原生验收。

Windows真机：卸载/覆盖安装分别检查安装目录、开始菜单/桌面快捷方式目标、文件版本与应用显示版本；运行中再升级、重复启动只出现一个实例；配置与近期图片保留。确认build.version=0.3.0；首轮单独，固定窗口/双屏/DPI，按钮与快捷键交替至少五组。检查框选前后同像素内容/位置无缩放、提交不突然变暗、不再残留全屏蒙布；小字/细线/跨屏PNG与剪贴板保持清晰。五类工具和颜色/字体设置、撤销重做、复制/保存/关闭/贴图/快捷键贴图与旧图确认均验收；另测取消、锁屏和热插拔恢复。不把确认框和用户框选时间计入延迟。

按根AGENTS完成必要验证、原子提交、当前HEAD真实本地codex review、仅等待自动机器人；有效发现修复后重审再推送。绑定HEAD rebase merge，核对树/补丁等价并安全同步main。最终合并源码构建Windows x64 NSIS，校验NSIS/PE、提取exe、安装包上传后管理员与匿名下载SHA256；保留证据，清理本任务分支/worktree。本轮不dispatch CI，不修改规则/机器人，不自动签名或发布服务。回退通过revert PR及旧安装包，保留settings/recent和用户导出文件；实际运行/升级/视觉顺滑仍需真机验收。

## 集成结果

实际实施没有缓存WGC item/factory，也没有改变捕获像素编码。Windows client位置/尺寸在同一主线程回调设置、必要时即时纠正DPI引起的尺寸变化并严格回读；选区显示/焦点/前后bounds批处理保留原有超时和失焦保护。结果以原物理像素/DPR显示，监听后续DPR变化，工具栏保持逻辑尺寸并约束在视口内；显示前后验证通过再释放全屏冻结背景。隐藏WebView的ready不等待可能暂停的rAF。

标注使用原图+有界向量history和单个原尺寸Canvas。输出前完整PNG经原生身份/尺寸/预算验证，旧代输出拒绝；只成功后换图并新增近期项。并行复核发现的F1/重开丢草稿路径已通过begin_annotations编辑会话保护和重开仅聚焦修复，范围内不新增逐笔自动归档或永久原图备份。

前端版本由package.json导入；Windows安装身份、manufacturer和currentUser scope保持原值，修复既有快捷方式，不扫描删除旧路径。单实例通过稳定命名mutex+auto-reset event，第二实例通知已运行主窗；系统OwnedHandle提供线程约束，不新增unsafe Send/Sync。关于日志仅打开固定目录，无自动上传。原有版本另一目录进程不参与新互斥，需要用户显式退出或卸载。

已完成的验证与尚缺的真机边界见[验证记录](../verification.md)。本地review、自动review/未触发、rebase合并、最终源码构建及MicroBin SHA256等交付证据保存到本次任务专属目录；未完成项不得仅依据本节计划宣称通过。

本地审查另发现并修复：跨DPI后工具栏不能随原图一起缩小，否则按钮会被窗口裁切；达到100项后拒绝新形状必须清理草稿指针，避免阻止已有内容输出。针对性组件及浏览器DPR验证分别记录，后续审查重新绑定修复后的完整HEAD。
