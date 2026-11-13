import type { ButtonHTMLAttributes } from "react";

export function IconButton({
  label,
  path,
  onPointerDown,
  ...props
}: ButtonHTMLAttributes<HTMLButtonElement> & { label: string; path: string }) {
  return (
    <button
      type="button"
      {...props}
      aria-label={label}
      title={label}
      onPointerDown={(event) => {
        event.stopPropagation();
        onPointerDown?.(event);
      }}
    >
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
      <span className="icon-tooltip" aria-hidden="true">
        {label}
      </span>
    </button>
  );
}
