import type { ReactNode } from "react";
import type {
  Annotation,
  AnnotationPreferences,
  AnnotationShape,
} from "./annotation";
import { AnnotationStyleControls } from "./AnnotationStyleControls";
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
type Styles = Pick<
  Annotation,
  | "color"
  | "lineWidth"
  | "lineStyle"
  | "fontFamily"
  | "fontSize"
  | "fontStyle"
  | "stepStyle"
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
  shape: AnnotationShape;
  disabled: boolean;
  onPick: (menu: Category) => void;
}) {
  return annotationMenuOrder.map((menu) => (
    <IconButton
      key={menu}
      label={captureActions[menu].label}
      path={
        menu === "shape"
          ? (shapeOptions.find(([value]) => value === shape)?.[2] ??
            captureActions.shape.path)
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
  onPick,
  onStyleChange,
  extraSettings,
  error,
}: {
  menu: Menu;
  preferences: AnnotationPreferences;
  shape?: AnnotationShape;
  effect?: "mosaic" | "blur";
  style?: Styles;
  disabled: boolean;
  nativeColorPicker?: boolean;
  onPick: (option: CaptureAnnotationOption) => void;
  onStyleChange?: Parameters<typeof AnnotationStyleControls>[0]["onChange"];
  extraSettings?: ReactNode;
  error?: string;
}) {
  if (menu === "none" && !error) return null;
  const step = menu === "step";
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
      {menu !== "none" && (menu !== "redact" || extraSettings) && (
        <AnnotationStyleControls
          menu={menu}
          nativeColorPicker={nativeColorPicker}
          color={
            style?.color ??
            (step
              ? preferences.stepColor
              : menu === "text"
                ? preferences.textColor
                : preferences.shapeColor)
          }
          lineWidth={style?.lineWidth ?? preferences.lineWidth}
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
          disabled={disabled || !onStyleChange}
          onChange={(update, preference) => onStyleChange?.(update, preference)}
        >
          {extraSettings}
        </AnnotationStyleControls>
      )}
      {error && (
        <p className="annotation-error" role="alert">
          {error}
        </p>
      )}
    </div>
  );
}
