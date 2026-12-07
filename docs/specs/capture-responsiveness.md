# 截图识别性能与自动保存降级

## 问题与范围

基线 v0.5.0 / `ed33f58`。Windows 用户反馈截图模式内自动框选与十字光标均卡顿，整机正常，按住 Alt 跳过识别后明显顺畅。这是自动识别路径的定位线索；没有用户日志或 Windows 真机耗时，不能据此宣称唯一根因或修复后的帧率。

影响面：Windows 元素 worker、selection_elements IPC、SelectionOverlay 调度及测试；自动暂存失败通知、替换预检、标注提交、编辑器完成、退出及说明文案。保留现有 session、目标窗口、坐标、图片代际、PNG、内存预算与 revision 校验。

## 识别方案

- 去掉每次悬停的 Raw View 子树/兄弟枚举。对后端冻结且核验过的 HWND 客户区调用 MSAA `accHitTest`，最多下探 8 次，再读取最多 24 级 `accParent`/`accLocation`。只有父链回到该 HWND 的根才接受结果；候选必须包含查询点，裁剪到祖先与窗口并去重。供应方不支持或返回异常时退回窗口，不恢复昂贵的全树搜索。
- 只读命中和几何，不读名称/文本/值，不执行动作。同一逻辑对象可能有不同 COM 包装，以 IUnknown 及可用时的 IAccIdentity 不透明字节串比较身份（最多 4096 字节、立即释放、不记日志）。接口与 VARIANT 所有权留在单独 COM MTA worker，及时释放；查询前后继续核验 PID、可见性与冻结物理边界。前端不能传 HWND/PID。
- 保留单 worker、长度 1 队列、180 ms 整轮预算、200 ms 回复等待上限。外部供应方调用可能超出预算，不能强杀 COM 调用或不断创建线程；后续查询降级，截图与取消不等待供应方。
- Windows 的补充路径在 MSAA 未命中，或最小候选面积达到窗口四分之一，或任一边长达到窗口对应边长一半时启动。从同一冻结 HWND 的 UI Automation 控件视图按层缓存直接子项，每层只取包含指针的最小矩形，裁剪到父级。单次补查预算 85 ms，至多 16 层，处理至多 256 个缓存子项。只有更小的非窗口候选会替代已有结果。批量缓存方式参考 [Microsoft UI Automation 缓存说明](https://learn.microsoft.com/en-us/windows/win32/winauto/uiauto-cachingforclients)。[pywinauto 的坐标命中](https://github.com/pywinauto/pywinauto/blob/46b1b0ae8b6cc1a5cb066ada7f88e44677231a47/pywinauto/windows/uia_element_info.py#L637-L640) 直接从屏幕坐标查找。Pinora 的遮罩覆盖桌面，因此从原窗口句柄开始。[ShareX 的窗口检测](https://github.com/ShareX/ShareX/blob/v17.1.0/ShareX.ScreenCaptureLib/Forms/RegionCaptureForm.cs#L314-L332) 可枚举子窗口，适合有独立窗口句柄的控件。
- 前端识别与 rAF 光标更新独立；最多一个请求在途，以限频方式处理最新位置。同一已识别内层矩形内移动短时复用候选；160 ms 后仍对最新位置重查，避免从面板空白移到子控件时漏选。内层几何相同则保留所选父级，变化时回到内层；跨最前方快照窗口必须重新查询。不把整窗口或失败结果当作永久缓存。Alt、拖选、提交、取消、锁定、卸载、换 session 继续隔离迟到结果；单击仍固定按下时的候选。
- 日志增加查询序号、session、排队及 root/hit/parents 阶段、总耗时、结果数量、HRESULT/降级类别。不记录 HWND/PID、光标坐标、控件内容、图片或路径；沿用现有日志轮转。

## 自动保存与退出

- 继续使用默认开启的“完成后复制”，尊重用户关闭该设置；完成前已复制 OCR 文本仍保持文字。自动复制失败仅记日志，允许完成；显式复制/保存仍向用户返回错误。
- 截图及提交标注继续尝试写入近期图片。自动暂存失败保留近期页面失败状态和重试入口、记录诊断，不弹对话框、不抢焦点，也不阻止提交标注或下一张截图。
- 退出不再检查截图是否另存或可从近期恢复，不再确认。仍先取消选区、串行结束正在进行的输出/存储事务和保存设置。
- 仅替换仍在编辑的标注草稿保留确认，revision 校验防止旧确认覆盖新图。删除近期文件与覆盖显式另存文件的确认保留。

此处覆盖旧 [近期图片 SPEC](capture-workflow-recent-images.md) 中依赖暂存可恢复性的退出/替换/标注门禁，以及旧 [元素识别 SPEC](ui-element-selection.md) 的全树遍历和逐像素候选失效策略。不新增设置、运行时依赖、图像识别或浏览器扩展，不改版本、不运行 Actions。

## 验收与证据边界

前端定点验证单请求、限频、同控件复用、跨窗口/移出重查、迟到隔离、Alt、按下固定和自由拖动；保留真实浏览器模拟截图和控制台检查。原生定点检查 VARIANT 分类、错误传播、几何裁剪及 best effort 门禁/revision，Windows x64 all-targets 严格 Clippy；测试代码只编译，不能写成 Windows 执行通过。实际编辑器默认复制、磁盘失败、MSAA 覆盖率、多屏混合 DPI 与连续鼠标流畅度需要 Windows 复测。

日志入口：关于 → 打开日志目录；Windows `%LOCALAPPDATA%\com.knowsky404.pinora\logs` 的 `startup.log`、`startup.previous.log`。复现同一画面普通移动与 Alt 移动，各约 5 秒，记录时间、目标软件、DPI；日志不得包含截图内容。源码验证记录写入 `docs/verification.md`。
