import type { AnnotationPreferences } from "./annotation";
import {
  captureActions,
  captureAnnotationMenus,
  type CaptureAnnotationOption,
} from "./captureActions";
import { IconButton } from "./IconButton";

export function AnnotationMenuOptions({
  menu,
  className,
  disabled,
  selected,
  onPick,
}: {
  menu: AnnotationPreferences["defaultMenu"];
  className: string;
  disabled: boolean;
  selected?: CaptureAnnotationOption["action"];
  onPick: (option: CaptureAnnotationOption) => void;
}) {
  if (menu === "none") return null;
  return (
    <div
      className={className}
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
          aria-pressed={
            selected === undefined ? undefined : selected === option.action
          }
          onClick={() => onPick(option)}
        />
      ))}
    </div>
  );
}
