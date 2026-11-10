export function preventZoom() {
  window.addEventListener("gesturestart", (event) => event.preventDefault(), {
    passive: false,
  });
  window.addEventListener("keydown", (event) => {
    if (
      (event.ctrlKey || event.metaKey) &&
      ["+", "=", "-", "0"].includes(event.key)
    )
      event.preventDefault();
  });
  window.addEventListener(
    "wheel",
    (event) => {
      if (event.ctrlKey || event.metaKey) event.preventDefault();
    },
    { passive: false },
  );
}
