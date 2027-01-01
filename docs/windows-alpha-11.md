# Pinora Preview · 0.10.0-alpha.11 开发记录

## 版本边界

本轮从 [Alpha.10](https://github.com/KnowSky404/Pinora/commit/68025421cfbcf78f314db2957526cf46ffa59426) 之后的 30 个 develop PR 汇总而来，含六次独立的维护回移。日常构建沿用 Alpha.10，最后一个功能提交为 [`50df10042c61`](https://github.com/KnowSky404/Pinora/commit/50df10042c6175581ee3b5feeb5fa7f1a1cfa918)。Alpha.11 区分本轮候选和日常测试包，安装身份仍为 Pinora Preview。

主线的 [#348](https://github.com/KnowSky404/Pinora/pull/348) 仅补充 0.9.0 中英文使用提醒，Preview 首页单独说明候选状态、正式版下载入口与并存方式。主线 [0.9.1-rc.6](https://github.com/KnowSky404/Pinora/commit/cc347799370b31b50362b34bc7f3ed7fb4bfe85f) 单独验收。两条线都沿用现有存储和升级路径。当前公开正式版仍为 [0.9.0](https://github.com/KnowSky404/Pinora/releases/tag/windows-v0.9.0)。[本轮变化](windows-changes.md) · [候选规格](../specs/features/windows-alpha-11.md) · [设备验收](verification.md) · [安装和回退](windows-branches.md#版本更新和回退)

## 六项维护回移

| 范围 | main | develop |
| --- | --- | --- |
| 编辑控件焦点与误删遮盖 | [#320](https://github.com/KnowSky404/Pinora/pull/320) | [#322](https://github.com/KnowSky404/Pinora/pull/322) |
| 色卡及恢复方向时保留标注 | [#323](https://github.com/KnowSky404/Pinora/pull/323) | [#325](https://github.com/KnowSky404/Pinora/pull/325) |
| 重做时保留待应用的效果 | [#327](https://github.com/KnowSky404/Pinora/pull/327) | [#329](https://github.com/KnowSky404/Pinora/pull/329) |
| 历史图片的回放按键 | [#338](https://github.com/KnowSky404/Pinora/pull/338) | [#340](https://github.com/KnowSky404/Pinora/pull/340) |
| 跨窗口按键及弹出菜单误输出 | [#341](https://github.com/KnowSky404/Pinora/pull/341) | [#343](https://github.com/KnowSky404/Pinora/pull/343) |
| 输入框返回、Esc 长按与遮盖保护 | [#346](https://github.com/KnowSky404/Pinora/pull/346) | [#349](https://github.com/KnowSky404/Pinora/pull/349) |

每次回移都从已合入 main 的提交单独拣选。保留 Preview 的编辑器、预设输入、安装标识和版本。[#343](https://github.com/KnowSky404/Pinora/pull/343) 额外覆盖可编辑预设名称和空格放置文字。[#349](https://github.com/KnowSky404/Pinora/pull/349) 保留 Preview 已有的绘图和导出字段回归，加入持续按 Esc 和复制遮盖后的像素校验。

## 验证范围

开发 PR 使用固定 SDK 10.0.405 和锁文件，还原、交叉构建和核心测试在 Linux 执行，WPF、两类安装器、便携版和启动检查在 Windows x64 执行。各 PR 的说明记录了对照结果、复核和构建产物的校验清单。最近一批功能合并后，核心 247 项、Windows 1134 项、脚本 32 项通过。

在 [#325](https://github.com/KnowSky404/Pinora/pull/325) 合并后的 [首次执行](https://github.com/KnowSky404/Pinora/actions/runs/52945158816/attempts/1) 中，贴图反色后静止指针取色的现有测试失败，Windows 通过 886 / 887 项。[仅重跑失败作业](https://github.com/KnowSky404/Pinora/actions/runs/52945158816/attempts/2) 后通过。该次波动未单独确定根因。后续的贴图忙状态测试验证了另一条有独立对照的路径。最后的 F2 按住测试单独验证切换修饰键后的写入次数，不能解释那次少写。

中英文首页展示的是 [#345](https://github.com/KnowSky404/Pinora/pull/345) 的 [Windows WPF 测试](https://github.com/KnowSky404/Pinora/actions/runs/52971625321/attempts/1) 输出，采用合成图，来自 toolbar-selection-hint-zh-CN-870-light.png 和 toolbar-selection-hint-en-US-870-light.png。实际 DPI、对比度和读屏体验需在目标设备复核。

## 按 PR 编号追溯

提交链接指向完整 SHA。最后一列为对应提交的合并后 CI 及执行次数。此表只覆盖开发阶段，版本 PR 自身的合并后构建和三包校验在该 PR 记录。发布需要匹配该候选的 Windows 11 实测证据。

| PR | 分支 | 内容 | 合并提交 | 合并后 CI / 次数 |
| --- | --- | --- | --- | --- |
| [#317](https://github.com/KnowSky404/Pinora/pull/317) | develop | 切换最近图片排序时保留选择和预览位置 | [`07bda469e7`](https://github.com/KnowSky404/Pinora/commit/07bda469e7bf37cc7a04dd55bb8a2c0763749de6) | [52935174757 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52935174757/attempts/1) |
| [#318](https://github.com/KnowSky404/Pinora/pull/318) | develop | 本机翻译重试时保留上次译文和选段 | [`19947afa4d`](https://github.com/KnowSky404/Pinora/commit/19947afa4d17fb03dc57b18bbf27022423fcdfb0) | [52936268547 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52936268547/attempts/1) |
| [#319](https://github.com/KnowSky404/Pinora/pull/319) | develop | 在远程翻译确认前检查原文和 UTF-8 字节上限 | [`55714b2394`](https://github.com/KnowSky404/Pinora/commit/55714b2394d50df0819fa5ed383e3e277e60ecfa) | [52937850037 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52937850037/attempts/1) |
| [#320](https://github.com/KnowSky404/Pinora/pull/320) | main | 防止编辑属性时误删遮挡标注并意外复制 | [`5d8523cad4`](https://github.com/KnowSky404/Pinora/commit/5d8523cad493cf66fc5c91f458624ead3b86254b) | [52938727097 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52938727097/attempts/1) |
| [#321](https://github.com/KnowSky404/Pinora/pull/321) | develop | 在设置中加入截图与标注快捷键速查 | [`dfed41b538`](https://github.com/KnowSky404/Pinora/commit/dfed41b538c67ed91af524ad65f3023250677770) | [52940795567 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52940795567/attempts/1) |
| [#322](https://github.com/KnowSky404/Pinora/pull/322) | develop | 同步属性区误删标注和意外复制修复 | [`78b0e8a4ff`](https://github.com/KnowSky404/Pinora/commit/78b0e8a4ff265ad286ceba0e1368dac887ed9409) | [52941687582 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52941687582/attempts/1) |
| [#323](https://github.com/KnowSky404/Pinora/pull/323) | main | 防止重复应用颜色或恢复方向丢失贴图标注 | [`84ed82657b`](https://github.com/KnowSky404/Pinora/commit/84ed82657be39f2511c8f2ed6b24d0701c60d19c) | [52943120648 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52943120648/attempts/1) |
| [#324](https://github.com/KnowSky404/Pinora/pull/324) | develop | 切换工具时保留折线并防止长按重复输出 | [`74618380be`](https://github.com/KnowSky404/Pinora/commit/74618380be34d36c3042f2acc2dd8573d644a381) | [52943905940 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52943905940/attempts/1) |
| [#325](https://github.com/KnowSky404/Pinora/pull/325) | develop | 同步贴图颜色和方向保护并保留 Preview 缩略行为 | [`a8cc15de38`](https://github.com/KnowSky404/Pinora/commit/a8cc15de38b7f16c7fe3ac5ef4cc877804468a08) | [52945158816 / 2](https://github.com/KnowSky404/Pinora/actions/runs/52945158816/attempts/2) |
| [#326](https://github.com/KnowSky404/Pinora/pull/326) | develop | 在分组和紧凑菜单中显示当前阶段的快捷键 | [`e097b5038c`](https://github.com/KnowSky404/Pinora/commit/e097b5038c1706ba20c92de32f945312bfcec9f4) | [52947846567 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52947846567/attempts/1) |
| [#327](https://github.com/KnowSky404/Pinora/pull/327) | main | 防止重做丢弃标注修改并跳过效果确认 | [`bacf23c46f`](https://github.com/KnowSky404/Pinora/commit/bacf23c46fca86e6ddbe1d2a69971d452b22f4e9) | [52948524696 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52948524696/attempts/1) |
| [#328](https://github.com/KnowSky404/Pinora/pull/328) | develop | 贴图处理完成后再恢复窗口名称和取色 | [`ba3dee11ba`](https://github.com/KnowSky404/Pinora/commit/ba3dee11ba8c515abb409af558014517caec0ab7) | [52949142660 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52949142660/attempts/1) |
| [#329](https://github.com/KnowSky404/Pinora/pull/329) | develop | 同步重做保护并保留 Preview 标注操作 | [`e1479741be`](https://github.com/KnowSky404/Pinora/commit/e1479741bea9a4e287176f0dd0892c70d1a74f5c) | [52950077375 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52950077375/attempts/1) |
| [#330](https://github.com/KnowSky404/Pinora/pull/330) | develop | 在选区尺寸旁显示当前可用的操作 | [`00e59cb149`](https://github.com/KnowSky404/Pinora/commit/00e59cb149058f3a93049e68fcafe5aa393b6aa0) | [52951909987 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52951909987/attempts/1) |
| [#331](https://github.com/KnowSky404/Pinora/pull/331) | develop | 在回放选区持续标明画面来源和实时刷新键 | [`0de0703ccd`](https://github.com/KnowSky404/Pinora/commit/0de0703ccd299e0e1ea992cb38207140d482684d) | [52953118773 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52953118773/attempts/1) |
| [#332](https://github.com/KnowSky404/Pinora/pull/332) | develop | 从导出输入框按 Esc 先返回画布并保留标注 | [`2ef7df0b4d`](https://github.com/KnowSky404/Pinora/commit/2ef7df0b4d629b5d9e0255d2383c35352f1bf79a) | [52954402076 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52954402076/attempts/1) |
| [#333](https://github.com/KnowSky404/Pinora/pull/333) | develop | 在托盘说明命令不可用的原因 | [`89e711e658`](https://github.com/KnowSky404/Pinora/commit/89e711e6583ece6991dee5f4ede4e0d61b4dfd1e) | [52956222169 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52956222169/attempts/1) |
| [#334](https://github.com/KnowSky404/Pinora/pull/334) | develop | 保存设置失败时定位不可用的全局快捷键 | [`15c1baca2e`](https://github.com/KnowSky404/Pinora/commit/15c1baca2e0204dbd27c506a32590d827a19be13) | [52957838301 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52957838301/attempts/1) |
| [#335](https://github.com/KnowSky404/Pinora/pull/335) | develop | 从绘图色值框返回画布时保留标注和折线 | [`b785fde9ba`](https://github.com/KnowSky404/Pinora/commit/b785fde9ba1a03116368747d6da1952ae0003b78) | [52959015492 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52959015492/attempts/1) |
| [#336](https://github.com/KnowSky404/Pinora/pull/336) | develop | 取消另存后说明截图去向和可用操作 | [`4c220f461c`](https://github.com/KnowSky404/Pinora/commit/4c220f461c52de8110b3f5bc7fd24a7e06f19627) | [52960510508 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52960510508/attempts/1) |
| [#337](https://github.com/KnowSky404/Pinora/pull/337) | develop | 标注时省略与全局操作冲突的快捷键 | [`70f90b4b64`](https://github.com/KnowSky404/Pinora/commit/70f90b4b64565f5c7a6560b1d0230dc47ea79b7b) | [52961994148 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52961994148/attempts/1) |
| [#338](https://github.com/KnowSky404/Pinora/pull/338) | main | 阻止未约定的组合键输出历史图片 | [`c9c8c33455`](https://github.com/KnowSky404/Pinora/commit/c9c8c33455835de5ae8987ff2210bcf5fce3cc66) | [52962687985 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52962687985/attempts/1) |
| [#339](https://github.com/KnowSky404/Pinora/pull/339) | develop | 加星和改名时保留预览并避免误选相邻图片 | [`07b4c435e1`](https://github.com/KnowSky404/Pinora/commit/07b4c435e1ca323432472ffd4e5ec55f9fd897a3) | [52963519636 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52963519636/attempts/1) |
| [#340](https://github.com/KnowSky404/Pinora/pull/340) | develop | 同步主线回放按键保护并保留预览版截图行为 | [`137841dae5`](https://github.com/KnowSky404/Pinora/commit/137841dae5888de2f07fff9ef7f89ec4f62b4fc0) | [52965180349 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52965180349/attempts/1) |
| [#341](https://github.com/KnowSky404/Pinora/pull/341) | main | 先松修饰键时避免意外输出和删除 | [`863fe60bfb`](https://github.com/KnowSky404/Pinora/commit/863fe60bfb1f2341ecaf164661cc51383115a299) | [52966332391 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52966332391/attempts/1) |
| [#342](https://github.com/KnowSky404/Pinora/pull/342) | develop | 关闭本机识别结果后回到原图库 | [`227d90362a`](https://github.com/KnowSky404/Pinora/commit/227d90362a3c6a5f0b6ad9a0e8fd58fe4fb61974) | [52966649732 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52966649732/attempts/1) |
| [#343](https://github.com/KnowSky404/Pinora/pull/343) | develop | 同步主线松键保护并覆盖预览版尺寸预设 | [`67c382d2e8`](https://github.com/KnowSky404/Pinora/commit/67c382d2e8a3d1a2ac95555be4fc9422f01a3fc8) | [52967793324 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52967793324/attempts/1) |
| [#344](https://github.com/KnowSky404/Pinora/pull/344) | develop | 为最近图片的四种空状态给出下一步操作 | [`c8546ee594`](https://github.com/KnowSky404/Pinora/commit/c8546ee594f5a032c6ce8bff605e5224a73ad89e) | [52970218034 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52970218034/attempts/1) |
| [#345](https://github.com/KnowSky404/Pinora/pull/345) | develop | 在设置中区分预览版身份和更新检查范围 | [`078b65958c`](https://github.com/KnowSky404/Pinora/commit/078b65958cb9cfd3085e2f1ab296b66c01799b16) | [52972812516 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52972812516/attempts/1) |
| [#346](https://github.com/KnowSky404/Pinora/pull/346) | main | 在导出或颜色框按 Esc 后保留遮盖 | [`369e2b22c8`](https://github.com/KnowSky404/Pinora/commit/369e2b22c87d05d1943d7eda855c158e1eb85adf) | [52972781827 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52972781827/attempts/1) |
| [#347](https://github.com/KnowSky404/Pinora/pull/347) | develop | 为历史回放补全中英文键盘与读屏提示 | [`7059ed3cde`](https://github.com/KnowSky404/Pinora/commit/7059ed3cde5080dfa8151d0bd187183c6e53d176) | [52974193905 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52974193905/attempts/1) |
| [#348](https://github.com/KnowSky404/Pinora/pull/348) | main | 在下载前提示 0.9.0 的遮盖、贴图与历史回放风险 | [`cc34779937`](https://github.com/KnowSky404/Pinora/commit/cc347799370b31b50362b34bc7f3ed7fb4bfe85f) | [52974508312 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52974508312/attempts/1) |
| [#349](https://github.com/KnowSky404/Pinora/pull/349) | develop | 同步主线 Esc 跨焦点保护并复核遮盖输出 | [`d4dafbdfef`](https://github.com/KnowSky404/Pinora/commit/d4dafbdfef99988aa7ec54c85e083a3de71b3f2f) | [52975342435 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52975342435/attempts/1) |
| [#350](https://github.com/KnowSky404/Pinora/pull/350) | develop | 按住 F2 期间松开修饰键不再重复复制颜色 | [`fe4eb196ad`](https://github.com/KnowSky404/Pinora/commit/fe4eb196ada9b018ad6f6746932b2c44a92246ee) | [52977433225 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52977433225/attempts/1) |
| [#351](https://github.com/KnowSky404/Pinora/pull/351) | develop | 在快捷键页首屏说明截图范围和隐藏设置的方法 | [`3a87124495`](https://github.com/KnowSky404/Pinora/commit/3a871244952164aff50351790b3606fe8946e58d) | [52979643426 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52979643426/attempts/1) |
| [#352](https://github.com/KnowSky404/Pinora/pull/352) | develop | 选中图片和确认清理时说明自动暂存风险 | [`2958b3b02a`](https://github.com/KnowSky404/Pinora/commit/2958b3b02aa671773da2dbc715f91321c1a3ed79) | [52983069997 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52983069997/attempts/1) |
| [#353](https://github.com/KnowSky404/Pinora/pull/353) | develop | 提高主按钮键盘焦点和按下时的文字对比度 | [`50df10042c`](https://github.com/KnowSky404/Pinora/commit/50df10042c6175581ee3b5feeb5fa7f1a1cfa918) | [52984701257 / 1](https://github.com/KnowSky404/Pinora/actions/runs/52984701257/attempts/1) |
