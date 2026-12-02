import type { ButtonHTMLAttributes } from "react";

export function IconButton({
  label,
  path,
  glyph,
  title = label,
  onPointerDown,
  ...props
}: ButtonHTMLAttributes<HTMLButtonElement> & { label: string } & (
    { path: string; glyph?: never } | { path?: never; glyph: string }
  )) {
  return (
    <button
      type="button"
      {...props}
      aria-label={label}
      title={title}
      onPointerDown={(event) => {
        event.stopPropagation();
        onPointerDown?.(event);
      }}
    >
      {path ? (
        <svg
          viewBox="0 0 24 24"
          width="16"
          height="16"
          fill="none"
          stroke="currentColor"
          strokeWidth="1.5"
          strokeLinecap="round"
          strokeLinejoin="round"
          aria-hidden="true"
        >
          <path d={path} />
        </svg>
      ) : (
        <span aria-hidden="true">{glyph}</span>
      )}
      <span className="icon-tooltip" aria-hidden="true">
        {title}
      </span>
    </button>
  );
}
