import {
  acceptsLineStyle,
  DEFAULT_MAGNIFICATION,
  MAX_STEP_NUMBER,
  shapeColorForTool,
  supportsShapeColor,
  type Annotation,
  type AnnotationPreferences,
  type ShapeTool,
} from "./annotation";
import type { ColorPickerBounds } from "./AnnotationColorPicker";
import {
  AnnotationNumberInput,
  AnnotationStyleControls,
} from "./AnnotationStyleControls";
import {
  annotationMenuOrder,
  captureActions,
  captureAnnotationMenus,
  shapeOptions,
  type CaptureAnnotationOption,
} from "./captureActions";
import { IconButton } from "./IconButton";

type Menu = AnnotationPreferences["defaultMenu"];
type Category = (typeof annotationMenuOrder)[number];
export type BrushShape = "freehand" | NonNullable<Annotation["maskShape"]>;
type RedactionStyle = {
  maskShape: NonNullable<Annotation["maskShape"]>;
  blockSize: number;
};
type StepNumberControl = { value: number; onChange: (value: number) => void };
export const DEFAULT_REDACTION_STYLE = {
  maskShape: "rectangle",
  blockSize: 12,
  color: "#ed3434",
  lineWidth: 3,
} as const;

type Styles = Pick<
  Annotation,
  | "color"
  | "lineWidth"
  | "lineStyle"
  | "fontFamily"
  | "fontSize"
  | "fontStyle"
  | "stepStyle"
  | "textAppearance"
  | "magnification"
  | "rotation"
>;

export function AnnotationMenuButtons({
  expanded,
  pressed,
  shape,
  disabled,
  onPick,
}: {
  expanded: Menu;
  pressed?: Menu;
  shape: ShapeTool;
  disabled: boolean;
  onPick: (menu: Category) => void;
}) {
  return annotationMenuOrder.map((menu) => (
    <IconButton
      key={menu}
      label={captureActions[menu].label}
      path={
        menu === "shape"
          ? (captureAnnotationMenus.shape.find(({ tool }) => tool === shape)
              ?.path ?? captureActions.shape.path)
          : captureActions[menu].path
      }
      disabled={disabled}
      aria-expanded={expanded === menu}
      aria-pressed={pressed === menu}
      onClick={() => onPick(menu)}
    />
  ));
}

export function AnnotationMenu({
  menu,
  preferences,
  shape = preferences.shape,
  effect = "mosaic",
  style,
  disabled,
  nativeColorPicker,
  colorPickerBounds,
  onPick,
  onStyleChange,
  onPaletteOrderChange,
  onPenWidthsChange,
  stepSeries,
  stepNumbers,
  brush,
  redaction,
  error,
}: {
  menu: Menu;
  preferences: AnnotationPreferences;
  shape?: ShapeTool;
  effect?: "mosaic" | "blur";
  style?: Styles;
  disabled: boolean;
  nativeColorPicker?: boolean;
  colorPickerBounds?: ColorPickerBounds;
  onPick: (option: CaptureAnnotationOption) => void;
  onStyleChange?: Parameters<typeof AnnotationStyleControls>[0]["onChange"];
  onPaletteOrderChange?: (order: number[]) => void;
  onPenWidthsChange?: (widths: number[]) => void;
  stepSeries?: {
    active: number;
    options: number[];
    onChange: (id: number) => void;
    onCreate: () => void;
    canCreate: boolean;
  };
  stepNumbers?: { start?: StepNumberControl; selected?: StepNumberControl };
  brush?: { shape: BrushShape; onChange: (shape: BrushShape) => void };
  redaction?: RedactionStyle & {
    onChange: (patch: Partial<RedactionStyle>) => void;
  };
  error?: string;
}) {
  const step = menu === "step";
  const startNumber = step ? stepNumbers?.start : undefined;
  const selectedNumber = stepNumbers?.selected;
  if (menu === "none" && !selectedNumber && !error) return null;
  const redact = menu === "redact";
  const magnify = menu === "shape" && shape === "magnify";
  const widthPreference = shape !== "eraser" && shape !== "highlighter";
  const redactionDisabled = disabled || !redaction;
  const { maskShape, blockSize } = redaction ?? DEFAULT_REDACTION_STYLE;
  const usageTip =
    menu === "shape" && shape === "polyline"
      ? "点击添加折点，按 Enter 或右键完成"
      : brush
        ? "矩形和椭圆笔刷可按住 Shift 拖出正方形或圆形"
        : undefined;
  const fontStyle =
    style?.fontStyle ??
    (step ? (preferences.stepFontStyle ?? "normal") : preferences.fontStyle);
  const stepStyle = style?.stepStyle ?? preferences.stepStyle;
  const selected = {
    shape,
    text: `text-${fontStyle}`,
    step: `step-${stepStyle}`,
    redact: effect,
    none: undefined,
  }[menu];
  return (
    <div
      className="annotation-controls"
      role="group"
      aria-label="标注参数"
      onPointerDown={(event) => event.stopPropagation()}
      onWheel={(event) => event.stopPropagation()}
    >
      {(menu !== "none" || selectedNumber) && (
        <div className="annotation-strip annotation-menu-strip">
          {menu !== "none" && (
            <div
              className="annotation-tools"
              role="group"
              aria-label={captureActions[menu].label + "选项"}
            >
              {captureAnnotationMenus[menu].map((option) => (
                <IconButton
                  key={option.action}
                  label={option.label}
                  {...("path" in option
                    ? { path: option.path }
                    : { glyph: option.glyph })}
                  disabled={disabled}
                  aria-pressed={selected === option.action}
                  onClick={() => onPick(option)}
                />
              ))}
            </div>
          )}
          {((step && stepSeries) || startNumber || selectedNumber) && (
            <div
              className="annotation-settings annotation-step-series"
              data-annotation-step-series
            >
              {step && stepSeries && (
                <>
                  <label title="下一枚步骤标记使用的编号序列">
                    <select
                      aria-label="步骤编号序列"
                      value={stepSeries.active}
                      disabled={disabled}
                      onPointerDown={(event) => {
                        if (event.button === 0)
                          event.currentTarget.focus({ preventScroll: true });
                      }}
                      onChange={(event) => {
                        const id = Number(event.currentTarget.value);
                        if (stepSeries.options.includes(id))
                          stepSeries.onChange(id);
                      }}
                    >
                      {stepSeries.options.map((id) => (
                        <option key={id} value={id}>
                          序列 {id}
                        </option>
                      ))}
                    </select>
                  </label>
                  <button
                    type="button"
                    disabled={disabled || !stepSeries.canCreate}
                    onMouseDown={(event) => {
                      // WebKit clicks can blur a textarea without focusing the button.
                      if (
                        event.button === 0 &&
                        event.currentTarget.ownerDocument.activeElement?.matches(
                          "textarea.annotation-inline-text",
                        )
                      )
                        event.preventDefault();
                    }}
                    onClick={stepSeries.onCreate}
                  >
                    新编号序列
                  </button>
                </>
              )}
              {(
                [
                  [
                    `start-${stepSeries?.active}`,
                    "起始",
                    "起始编号",
                    startNumber,
                  ],
                  ["selected", "当前", "当前步骤编号", selectedNumber],
                ] as const
              ).map(
                ([key, caption, label, control]) =>
                  control && (
                    <label
                      key={key}
                      className="annotation-step-number"
                      title={label}
                    >
                      <span aria-hidden="true">{caption}</span>
                      <AnnotationNumberInput
                        label={label}
                        value={control.value}
                        min={1}
                        max={MAX_STEP_NUMBER}
                        disabled={disabled}
                        commitOnChange={false}
                        onChange={control.onChange}
                      />
                    </label>
                  ),
              )}
            </div>
          )}
          {magnify && style && onStyleChange && (
            <div className="annotation-settings">
              <label title="放大倍数">
                <select
                  aria-label="放大倍数"
                  disabled={disabled}
                  value={style.magnification ?? DEFAULT_MAGNIFICATION}
                  onChange={(event) => {
                    const magnification = Number(event.currentTarget.value);
                    if (
                      magnification === 2 ||
                      magnification === 3 ||
                      magnification === 4
                    )
                      onStyleChange({ magnification });
                  }}
                >
                  <option value={2}>2×</option>
                  <option value={3}>3×</option>
                  <option value={4}>4×</option>
                </select>
              </label>
            </div>
          )}
          {menu !== "none" && !magnify && (
            <AnnotationStyleControls
              key={menu}
              menu={menu}
              nativeColorPicker={nativeColorPicker}
              colorPickerBounds={colorPickerBounds}
              paletteOrder={preferences.paletteOrder}
              onPaletteOrderChange={onPaletteOrderChange}
              penWidths={preferences.penWidths}
              onPenWidthsChange={
                widthPreference || style ? onPenWidthsChange : undefined
              }
              shapeColorTool={
                menu === "shape" && supportsShapeColor(shape)
                  ? shape
                  : undefined
              }
              color={
                style?.color ??
                (step
                  ? preferences.stepColor
                  : menu === "text"
                    ? preferences.textColor
                    : redact
                      ? DEFAULT_REDACTION_STYLE.color
                      : shapeColorForTool(preferences, shape))
              }
              lineWidth={
                style?.lineWidth ??
                (redact
                  ? DEFAULT_REDACTION_STYLE.lineWidth
                  : preferences.lineWidth)
              }
              lineStyle={style?.lineStyle ?? preferences.lineStyle}
              fontFamily={
                style?.fontFamily ??
                (step ? preferences.stepFontFamily : preferences.fontFamily)
              }
              fontSize={
                style?.fontSize ??
                (step ? preferences.stepFontSize : preferences.fontSize)
              }
              fontStyle={fontStyle}
              textAppearance={
                style ? style.textAppearance : preferences.textAppearance
              }
              rotation={style?.rotation}
              disabled={disabled || !onStyleChange || (redact && !redaction)}
              eraser={menu === "shape" && shape === "eraser"}
              showLineStyle={menu === "shape" && acceptsLineStyle(shape)}
              showLineWidth={!brush || brush.shape === "freehand"}
              widthPreference={widthPreference}
              onChange={(update, preference) =>
                onStyleChange?.(update, preference)
              }
            >
              {brush && (
                <label title="笔刷形状">
                  <select
                    aria-label="笔刷形状"
                    disabled={disabled}
                    value={brush.shape}
                    onChange={(event) => {
                      const value = event.currentTarget.value;
                      if (
                        value === "freehand" ||
                        value === "rectangle" ||
                        value === "ellipse"
                      )
                        brush.onChange(value);
                    }}
                  >
                    <option value="freehand">自由笔刷</option>
                    <option value="rectangle">矩形笔刷</option>
                    <option value="ellipse">椭圆笔刷</option>
                  </select>
                </label>
              )}
              {redact && (
                <>
                  <div
                    className="annotation-tools"
                    role="group"
                    aria-label="打码选区形状"
                  >
                    {shapeOptions.map(([value, label, path]) =>
                      value === "rectangle" || value === "ellipse" ? (
                        <IconButton
                          key={value}
                          label={`打码${label}`}
                          path={path}
                          disabled={redactionDisabled}
                          aria-pressed={maskShape === value}
                          onClick={() =>
                            redaction?.onChange({ maskShape: value })
                          }
                        />
                      ) : null,
                    )}
                  </div>
                  <label title="强度">
                    <input
                      type="number"
                      aria-label={
                        effect === "blur" ? "模糊半径" : "马赛克块大小"
                      }
                      min={2}
                      max={128}
                      value={blockSize}
                      disabled={redactionDisabled}
                      onChange={(event) =>
                        redaction?.onChange({
                          blockSize: Math.max(
                            2,
                            Math.min(128, Number(event.target.value) || 2),
                          ),
                        })
                      }
                    />
                  </label>
                </>
              )}
            </AnnotationStyleControls>
          )}
          {usageTip && (
            <div className="annotation-tools annotation-help">
              <IconButton
                label="标注使用提示"
                glyph="ⓘ"
                title={usageTip}
                aria-description={usageTip}
              />
            </div>
          )}
        </div>
      )}
      {error && (
        <p className="annotation-error" role="alert">
          {error}
        </p>
      )}
    </div>
  );
}
