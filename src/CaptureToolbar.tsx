import type { CSSProperties, ReactNode } from "react";
import { AnnotationMenuButtons } from "./AnnotationMenu";
import {
  captureActions,
  captureOutputActionOrder,
  type CaptureOutputAction,
  type CaptureTextAction,
} from "./captureActions";
import { IconButton } from "./IconButton";
import type { ImageLayout } from "./contracts";
import { revealToolbarControl, scrollToolbarStrip } from "./scrollToolbarStrip";

const textToolsId = "capture-text-tools";

export function projectToolbarRect(
  layout: ImageLayout,
  rect: number[] | undefined,
  origin: readonly [number, number],
  scale: number,
): CSSProperties | undefined {
  if (!rect) return;
  const units = layout.unitsPerPoint ?? scale;
  return {
    position: "absolute",
    left: (layout.window[0] + rect[0] - origin[0]) / scale,
    top: (layout.window[1] + rect[1] - origin[1]) / scale,
    width: rect[2] / units,
    height: rect[3] / units,
    ...(units !== scale && {
      transform: `scale(${units / scale})`,
      transformOrigin: "top left",
    }),
  };
}

export function toolbarPanelRect(layout: ImageLayout | null | undefined) {
  const panel = layout?.panel;
  if (!layout?.vertical || !panel) return panel;
  // The panel's x range and the toolbar's y range already fit the work area.
  const top = Math.min(panel[1], layout.toolbar[1]);
  const bottom = Math.max(
    panel[1] + panel[3],
    layout.toolbar[1] + layout.toolbar[3],
  );
  return [panel[0], top, panel[2], bottom - top];
}

export function nativeToolbarLength(layout: ImageLayout | null | undefined) {
  if (layout?.unitsPerPoint)
    return layout.toolbar[layout.vertical ? 3 : 2] / layout.unitsPerPoint;
}

export function AnnotationToolbarButtons({
  onMove,
  onUndo,
  onRedo,
  ...menu
}: Parameters<typeof AnnotationMenuButtons>[0] & {
  onMove?: () => void;
  onUndo?: () => void;
  onRedo?: () => void;
}) {
  return (
    <>
      <IconButton
        label="移动与选择"
        path="m12 2 3 3h-2v6h6V9l3 3-3 3v-2h-6v6h2l-3 3-3-3h2v-6H5v2l-3-3 3-3v2h6V5H9z"
        disabled={menu.disabled || !onMove}
        aria-pressed={!menu.pressed || menu.pressed === "none"}
        onClick={onMove}
      />
      <AnnotationMenuButtons {...menu} />
      <IconButton
        label="撤销标注"
        path="M8 4 3 9l5 5 M3 9h10a7 7 0 0 1 0 14"
        disabled={menu.disabled || !onUndo}
        onClick={onUndo}
      />
      <IconButton
        label="重做标注"
        path="m16 4 5 5-5 5 M21 9H11a7 7 0 0 0 0 14"
        disabled={menu.disabled || !onRedo}
        onClick={onRedo}
      />
    </>
  );
}

export function TextToolsPanel({
  onPick,
  onScanCodes,
  disabled = false,
}: {
  onPick: (action: CaptureTextAction) => void;
  onScanCodes?: () => void;
  disabled?: boolean;
}) {
  return (
    <div className="annotation-settings-host text-tools-panel" id={textToolsId}>
      <div
        className="annotation-controls"
        role="group"
        aria-label="识别文字选项"
      >
        <div
          className="annotation-strip text-tools-strip"
          onWheel={scrollToolbarStrip}
          onFocus={revealToolbarControl}
          onKeyDown={(event) => {
            if (event.key.startsWith("Arrow")) event.stopPropagation();
          }}
        >
          <button
            type="button"
            autoFocus
            disabled={disabled}
            onClick={() => onPick("recognize")}
          >
            OCR
          </button>
          <button
            type="button"
            disabled={disabled}
            onClick={() => onPick("translate")}
          >
            翻译
          </button>
          {onScanCodes && (
            <button type="button" disabled={disabled} onClick={onScanCodes}>
              扫描二维码或条码
            </button>
          )}
        </div>
      </div>
    </div>
  );
}

export function CaptureToolbar({
  annotationControls,
  extraControls,
  extraOutputControls,
  onOutput,
  onQuickSave,
  onComplete,
  onToggleTextTools,
  textToolsOpen,
  textToolsPending = false,
  disabled,
  outputDisabled = false,
  fullImageOutput = false,
  availableLength,
  vertical = false,
  className,
}: {
  annotationControls: ReactNode;
  extraControls?: ReactNode;
  extraOutputControls?: ReactNode;
  onOutput: (action: CaptureOutputAction) => void;
  onQuickSave?: () => void;
  onComplete: () => void;
  onToggleTextTools: () => void;
  textToolsOpen: boolean;
  textToolsPending?: boolean;
  disabled: boolean;
  outputDisabled?: boolean;
  fullImageOutput?: boolean;
  availableLength?: number;
  vertical?: boolean;
  className?: string;
}) {
  return (
    <div
      className={className ? `image-toolbar ${className}` : "image-toolbar"}
      role="toolbar"
      aria-label="截图操作栏"
      aria-orientation={vertical ? "vertical" : "horizontal"}
      aria-busy={disabled}
      data-density={
        availableLength === undefined
          ? undefined
          : availableLength <= 333
            ? "scroll"
            : availableLength <= 371
              ? "compact"
              : "regular"
      }
    >
      {annotationControls}
      {extraControls}
      <IconButton
        {...captureActions.recognize}
        {...(fullImageOutput && {
          label: "识别完整贴图",
          title: "识别完整贴图的文字",
        })}
        className="text-tools-trigger"
        aria-expanded={textToolsOpen}
        aria-controls={textToolsOpen ? textToolsId : undefined}
        aria-busy={textToolsPending || undefined}
        disabled={disabled || outputDisabled || textToolsPending}
        onClick={onToggleTextTools}
      />
      {captureOutputActionOrder
        .filter((action) => !fullImageOutput || action !== "upload")
        .map((action) => (
          <IconButton
            key={action}
            {...captureActions[action]}
            {...(action === "save" &&
              fullImageOutput && {
                label: "保存完整贴图",
                title: "保存完整贴图",
              })}
            {...(action === "save" &&
              onQuickSave && {
                title: fullImageOutput
                  ? "保存完整贴图（Shift+点击快速保存，Ctrl/⌘+Shift+S）"
                  : "保存（Shift+点击快速保存，Ctrl/⌘+Shift+S）",
                "aria-keyshortcuts": "Control+Shift+S Meta+Shift+S",
              })}
            disabled={disabled || outputDisabled}
            onClick={(event) => {
              if (action === "save" && event.shiftKey && onQuickSave)
                onQuickSave();
              else onOutput(action);
            }}
          />
        ))}
      {extraOutputControls}
      <IconButton
        label="完成"
        className="primary"
        path="m5 12 4 4L19 6"
        disabled={disabled}
        onClick={onComplete}
      />
    </div>
  );
}
