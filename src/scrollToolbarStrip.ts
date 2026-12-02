import type { FocusEvent, WheelEvent } from "react";

export function scrollToolbarStrip(event: WheelEvent<HTMLElement>) {
  event.stopPropagation();
  if (
    event.defaultPrevented ||
    event.deltaX ||
    !event.deltaY ||
    event.shiftKey ||
    event.ctrlKey ||
    event.metaKey ||
    event.altKey ||
    !(event.target instanceof Node) ||
    !event.currentTarget.contains(event.target)
  )
    return;
  const strip = event.currentTarget;
  if (strip.scrollWidth <= strip.clientWidth) return;
  const unit =
    event.deltaMode === 1 ? 16 : event.deltaMode === 2 ? strip.clientWidth : 1;
  strip.scrollLeft += event.deltaY * unit;
}

export function revealToolbarControl(event: FocusEvent<HTMLElement>) {
  const control = event.target;
  if (event.currentTarget.contains(control))
    control.scrollIntoView?.({ block: "nearest", inline: "nearest" });
}
