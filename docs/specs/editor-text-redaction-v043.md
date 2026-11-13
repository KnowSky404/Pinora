# v0.4.3 文字、打码与 OCR 操作体验

## 范围与现状

本次基于 v0.4.2，保留原生 WebView 比例校验。一级“马赛克”更名“打码”，二级保留像素马赛克与模糊。文字 Enter 原先提交编辑；A→B 连续输入复用 textarea，使 autoFocus 未再次执行；初始宽度为十个字号。打码仅支持矩形，拖动时缺少明确范围。OCR 结果与操作分占两行。

## 目标行为

- 文字 Enter / Shift+Enter 换行，Ctrl+Enter 或 Cmd+Enter 完成，失焦完成，Escape 取消；IME 确认候选不提交。每次创建或重新编辑文字立即聚焦。空框约两个全角字符宽，按实际文字测量扩宽，显式换行扩高；均受图片剩余空间限制，超出可滚动编辑，不隐式换行。导出仍按原图像素逐行绘制。
- 打码支持矩形与椭圆，二级图标提供 hover/无障碍标签。缺省形状为矩形，旧文档缺少形状字段仍为矩形。像素处理仅发生在选区内。反向拖动、移动、撤销/重做、保存后重开均保留形状。临时轮廓颜色、宽度只用于拖动时的 SVG 提示层，不进入复制/保存像素。
- 边缘吸附 hover 解释：拖动贴图接近当前屏幕工作区或其他贴图边缘时自动对齐；距离较远不会吸附，不改变原图尺寸和保存内容。
- OCR 结果显式左对齐、常规字距、紧凑行距，保留识别到的空格与换行。重新识别、复制文字、收起同处标题操作行；长错误仍不挤掉恢复按钮，结果区域可滚动。
- 本次及后续版本默认交付 Windows x64 NSIS、macOS Apple Silicon / Intel DMG。Linux 本地交叉构建 Windows；macOS 需要 macOS/Xcode。仅按明确授权使用手动 Actions，保持 workflow_dispatch 单一入口。签名/公证与真机验收单独记录。

## 实施与验证

1. 修改 AnnotationEditor、Canvas 渲染和 Rust 文档信任边界；覆盖焦点、快捷键、多行测量、椭圆遮罩和旧文档兼容。
2. 调整 ImageWindow OCR 标题行与样式、贴图吸附说明；浏览器检查紧凑布局和长错误。
3. 同步版本及开发交付约定，执行受影响 Vitest、类型/格式/lint、Rust core 与 Windows target 检查。
4. 完成当前 HEAD 本地 Codex review、PR 自动审查门禁和 rebase 合并，再从合并内容构建并验证发布资产。Mac 环境/授权未就绪不宣称已有 DMG；记录真实边界。

## 验收边界

浏览器模拟 IPC 验证 UI、真实 Canvas 像素，不能代替 WebView2/WKWebView、系统 OCR/剪贴板、DPI 与安装升级的真机验收。Windows 交叉编译不等于 Windows 运行；macOS runner 构建不等于用户设备验收或 Intel 硬件运行。保留构建日志、源码身份与下载后 SHA-256。

本次用户已选择先交付 Windows，macOS 包待环境就绪再补；本次不运行 Actions。
