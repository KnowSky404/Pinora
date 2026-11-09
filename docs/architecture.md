# 架构与技术选型

## 边界

```text
React UI → Tauri IPC → desktop commands → CaptureEngine / PreviewWindow
                           ↓                        ↓
                    pinora-core contracts      platform adapters
                    geometry / Settings       WGC / CoreGraphics / Tauri

AnnotationEngine / PinWindowManager / OcrEngine：仅接口，尚无实现
```

- **UI Layer**：`src/App.tsx` 处理显示器选择、忙碌/错误状态、内存图片预览。`contracts.ts` 定义 serde camelCase 的 IPC 对应类型。没有浏览器截图回退。
- **Core Layer**：`crates/pinora-core` 不依赖 Tauri 或 OS；提供数据模型、坐标校验、OCR 设置安全默认值。Settings 尚未持久化；不能把默认配置当作已完成的设置功能。
- **Capture Engine**：`CaptureEngine` 返回显示器元数据和 PNG 字节，桌面层负责 IPC base64 编码。原生截图在阻塞工作线程执行，Mutex 防止并发截图同时占用大量内存。仅允许本地主窗口调用。
- **Annotation Engine**：定义渲染及 undo/redo 边界，无工具或编辑算法实现。
- **Window**：`PreviewWindow` 已接 Tauri `set_always_on_top`；`PinWindowManager` 只定义独立贴图生命周期，尚未创建贴图窗口。
- **OCR**：可选 Native / Local / Remote，结果包含全文、片段、图片局部像素边框、可选置信度及语言。暂无引擎实现。Remote 默认为关闭；未来调用必须校验 Settings、逐次上传同意及凭据来源，不能仅凭引擎选择上传。密钥应使用系统安全存储，绝不能写入源文件、前端环境变量或仓库。
- **Platform Adapters**：Windows/macOS 条件编译；Linux 返回明确不支持，不提供空图片。新增系统 API 不影响公共测试。

## 依赖评估

| 选择                           | 理由与已知边界                                                                                                              | 上游依据                                                                                                                                                             |
| ------------------------------ | --------------------------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Tauri 2 + Rust                 | 使用系统 WebView，普通应用窗口及置顶先用 Tauri；不强制截图覆盖层、非激活贴图都用 WebView                                    | [Tauri](https://v2.tauri.app/start/)、[WebviewWindow](https://docs.rs/tauri/latest/tauri/webview/struct.WebviewWindow.html)                                          |
| React + TypeScript + Vite      | 小型单窗口 UI，不引入路由、状态库或组件框架；pnpm 固定依赖                                                                  | [Vite](https://vite.dev/guide/)                                                                                                                                      |
| xcap 0.9.8                     | 跨平台静态截图能力成熟，Apache-2.0；仅在 Windows/macOS 依赖，避免 Linux GUI 依赖污染公共逻辑                                | [固定版本源码](https://docs.rs/crate/xcap/0.9.8/source/)                                                                                                             |
| Windows.Graphics.Capture       | 通过 xcap `wgc` feature 调用；使用 WinRT/Direct3D 截图，需 Win10 1903+ 支持及实际图形会话                                   | [xcap WGC](https://docs.rs/crate/xcap/0.9.8/source/src/windows/wgc.rs)、[Microsoft](https://learn.microsoft.com/en-us/windows/uwp/audio-video-camera/screen-capture) |
| macOS CoreGraphics（首轮）     | xcap 当前静态截图使用 CGWindowListCreateImage，先验证权限/像素/打包链；不是 ScreenCaptureKit 实现                           | [xcap capture](https://docs.rs/crate/xcap/0.9.8/source/src/macos/capture.rs)                                                                                         |
| ScreenCaptureKit（下一步评估） | 现代 API、过滤自身窗口、低延迟及系统隐私行为更合适；需 Rust objc2 或 Swift 桥接并在 macOS 验证，再替换 CaptureEngine 的实现 | [Apple](https://developer.apple.com/documentation/screencapturekit)                                                                                                  |
| image / base64 / serde         | PNG 编码和数据传输，不引入 OpenCV 或 OCR 模型；base64 有额外内存开销，当前最多 3200 万像素                                  | [image](https://docs.rs/image/)、[serde](https://serde.rs/)                                                                                                          |

Tauri 通常窗口已足以做首轮预览与置顶。真正的区域选择覆盖层、跨桌面/全屏空间、点击穿透、焦点不抢占、窗口吸附和贴图透明度仍需验证。必要时分别使用 Win32 和 AppKit 原生窗口适配，而不是继续向 WebView 加临时补丁。

## 坐标约定

全局显示器原点是有符号坐标，允许左侧/上方显示器负坐标。Windows xcap 元数据是物理像素；macOS 是 CoreGraphics 逻辑点，不能混成一张统一物理桌面。`coordinateSpace` 明确标识，`scaleFactor` 仅作元数据。

`CapturedImage.width/height` 永远取实际返回的图片像素。图片框选、标注与 OCR 使用 **图片局部物理像素**，禁止直接使用 CSS 像素或全局坐标。`selection_to_pixels` 按实际栅格/显示大小换算，边缘向外取整并拒绝越界、NaN、空区域和整数溢出。它不负责跨屏拼接或 AppKit 原点转换；这些尚未实现。

## 安全与许可

应用 CSP 禁用外部资源与普通网络连接；截图命令仅授予 main 本地窗口，不开放远程域名。没有 HTTP、shell 或文件系统插件。截图留在内存，用户可清除，关闭窗口后不保存；这不承诺 OS swap 安全擦除。截图不会写入日志。

仓库为私有专有源码，不添加开源许可证。Tauri、React、Vite、serde、image、xcap 等主要依赖具有 MIT/Apache/BSD 等清晰许可；实际分发仍需按锁文件审计全部传递依赖与保留通知。此处不是已完成的全量法律审查。Actions 仅 `contents: read`，使用提交 SHA 固定第三方 action，不创建 Release 或接入外部服务。
