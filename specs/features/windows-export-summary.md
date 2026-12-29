# Windows Preview · 导出尺寸与格式提示 v1

来自[体验候选 B26](../../docs/windows-beta.md)。基线 develop 9043d4e，复杂度 C2，风险 R2。现有导出面板允许修改圆角、边框、阴影和背景，最终尺寸、通道和另存行为要到输出后才能核对。复用已有渲染规则，在导出面板显示实时结果。只做一次常量时间的尺寸计算，预告不渲染、不扫描像素、不访问路径。没有新增用户反馈数据。

| 验收项 | 尺寸计算 | 编辑器提示 | 编码器验证 |
|---|---|---|---|
| E1 边框和阴影计入最终像素 | X | X | X |
| E2 格式与透明度说明准确 | 0 | X | X |
| E3 超限提示不影响原图 | X | X | 0 |

- E1 预告和实际合成共享 OutputStyle.Measure(width, height)。每边扩展边框加阴影，圆角、颜色、缩放、DPI 不改变像素数。旧的全局导出样式仍忽略。图片、截图标注、白板共用编辑器，贴图原位标注保持原尺寸限制。
- E2 列明快存格式及 JPEG 质量，另存按扩展名选择格式。背景留空时 PNG 和无损 WebP 保留透明度，JPEG 的透明区域使用白底。显式背景色使合成图不透明。文字提示实际处理规则，不猜测源图是否含透明像素。保留中英文、小窗口与键盘操作。
- E3 字段无效或扩展后超过 4800 万像素时撤销旧预告，显示修正建议。WebP 单边上限 16384，独立提示，不影响 PNG、JPEG 或复制。OCR 与扫码继续跳过装饰。不增加持久化、联网或输出目标。对透明白板加边框与阴影，核对预告尺寸、保存结果、背景、原始像素和取消。

Emperor 在 pinora-develop 的 feature/export-dimensions 负责本方案、验收、版本、说明、集成和独立解码抽查。Magician 在 pinora-transport 的 task/output-measure 独占 Pinora.Core 的 OutputStyle、WebpLossless、CaptureAppearance 及对应 Core 测试，和 Workflows/CaptureOutput 的 WebP 上限引用。Chariot 在 pinora-settings 的 task/export-summary 独占 Presentation/EditorWindow.xaml、EditorWindow.xaml.cs、新增 EditorWindow.Export.cs 和编辑器界面测试。两者按下列接口并行，本地提交交接。Justice 只读核对本地和 GitHub 变更。

- OutputStyle.Measure(int width, int height) 返回 (int Width, int Height)。默认值支持无装饰。输入或输出面积越界沿用 ArgumentOutOfRangeException，样式无效沿用 InvalidDataException。WebpLossless.MaxDimension 为共享常量。ExportPreset.Valid 供编辑器判定，ToStyle() 返回可空装饰。
- 界面提供 ExportSummary 文本控件，编辑时预告和输出前验证复用同一组输入校验。Emperor 另写独立编码回归。按已有开发版本规则将本组日常体验调整列为 0.10.0-alpha.8。正式 Windows 11 设备验收另行记录。
