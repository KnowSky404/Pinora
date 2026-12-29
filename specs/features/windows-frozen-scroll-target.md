# Windows · 滚动截图首帧归属 v2

基线 40ad0e1，C2 / R3。冻结 A 后，若 B 替换同一位置，旧逻辑会把 A 的图当作首帧，再把 B 当作采样和滚轮目标。窗口边界相同，甚至画面相似，也不能代表用户选择了 B。属于两条线共有的隐私阻断项。

| 验收项 | 冻结前后窗口记录 | 首帧绑定 | 实时复核 |
| --- | --- | --- | --- |
| S1 同一外部窗口正常滚动 | X | X | X |
| S2 替换或遮挡时拒绝 | X | X | X |
| S3 拒绝后零采样、零滚轮 | 0 | X | X |
| S4 普通截图和设置窗口选取不受影响 | X | 0 | 0 |

- S1 在 GDI 或 WGC 冻结前后按 Z 序记录可见窗口的句柄、进程号和边界。首次相交窗口完全包含选区且前后一致，才允许作为首帧归属。选区外的窗口变化不影响判断。
- S2 冻结前后或遮罩消失后，任一时点窗口缺失、移动、替换、存在局部遮挡、进程未知或属于 Pinora，均拒绝开始。对可识别的分层、穿透、无重定向位图、非整窗区域和排除捕获的窗口，按遮挡处理，不跳过它们寻找下层窗口。窗口检查无法覆盖同窗标签页切换、短暂变化或所有自定义透明效果。
- S3 首次预览前复核当前窗口。沿用每次采样前后和发滚轮前的实时验证，不接受其他替代目标。失败时提示重新截图。不得向被拒绝目标采样或发送滚轮。取消不打开新对话框。
- S4 普通截图不依赖枚举成功。智能窗口选择仍过滤当前进程，只保留可见设置窗口。F5 更新两次快照，F7 回放不能滚动。不得记录或持久化窗口和像素。

## 分工

Magician 在 pinora-transport 的 task/frozen-scroll-target 负责 ScrollTarget.cs，包括冻结前后判断 FromFreeze(PixelRect area, ScrollTarget[] before, ScrollTarget[] after)，返回可空 ScrollTarget。Chariot 在 pinora-scroll-tests 的 task/scroll-target-guards 编写 FrozenScrollTargetTests.cs。Emperor 在 pinora-scroll-owner 的 fix/frozen-scroll-target 负责 CaptureController、ScrollCapture、首次复核回归、提示、版本和集成。按本地提交交接，受阻时由 Emperor 依次接续。Justice 独立审查本地及 GitHub 实际提交。main 修复后按来源提交单独同步 develop，保留各线版本与身份。

## Preview 同步

来源 [#261](https://github.com/KnowSky404/Pinora/pull/261) 的 main 提交 `8aac36adbabca8f97d9bb85cc78ac51c404fdace`，集成基线 `32f1535597219a1e0b405a1eb2e89311c0132fcd`。Emperor 在 pinora-preview-scroll 的 fix/preview-scroll-target 单独移植应用和回归测试，保留 Preview 版本与安装身份。Justice 在 Preview 对 S1–S4 另行复核。
