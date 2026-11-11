import {
  useCallback,
  useEffect,
  useLayoutEffect,
  useRef,
  useState,
  type ButtonHTMLAttributes,
  type CSSProperties,
} from "react";
import { invoke } from "@tauri-apps/api/core";
import { listen } from "@tauri-apps/api/event";
import { getCurrentWindow } from "@tauri-apps/api/window";
import type { Capture, SelectionBorder } from "./contracts";
import "./image-window.css";

type ImageLayout = { window: number[]; image: number[]; toolbar: number[] };
type ImageCapture = Capture & {
  imageId: string | null;
  error?: null;
  layout?: ImageLayout | null;
  border?: SelectionBorder;
};

function IconButton({
  label,
  path,
  ...props
}: ButtonHTMLAttributes<HTMLButtonElement> & { label: string; path: string }) {
  return (
    <button {...props} aria-label={label} title={label}>
      <svg
        viewBox="0 0 24 24"
        width="20"
        height="20"
        fill="none"
        stroke="currentColor"
        strokeWidth="1.7"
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

function layoutStyle(
  layout: ImageLayout | null | undefined,
  rect: number[] | undefined,
): CSSProperties | undefined {
  if (!layout || !rect) return;
  return {
    position: "absolute",
    left: `${(rect[0] / layout.window[2]) * 100}%`,
    top: `${(rect[1] / layout.window[3]) * 100}%`,
    width: `${(rect[2] / layout.window[2]) * 100}%`,
    height: `${(rect[3] / layout.window[3]) * 100}%`,
  };
}
type ImageInit =
  ImageCapture | { imageId: string | null; error: string } | null;
type RecentFeedback = {
  pending: boolean;
  retryable: boolean;
  warning: string | null;
};

export function ImageWindow({ pinned }: { pinned: boolean }) {
  const [image, setImage] = useState<ImageCapture>();
  const [error, setError] = useState("");
  const [zoomError, setZoomError] = useState("");
  const [zoomPercent, setZoomPercent] = useState<number>();
  const [message, setMessage] = useState("");
  const [busy, setBusy] = useState(false);
  const [canSkipCopy, setCanSkipCopy] = useState(false);
  const [retry, setRetry] = useState(0);
  const [imageId, setImageId] = useState<string | null>(null);
  const [failedReady, setFailedReady] = useState<{ imageId: string | null }>();
  const [recent, setRecent] = useState<RecentFeedback>();
  const working = useRef(false);
  const recentSequence = useRef(0);
  const currentId = useRef<string | null>(null);
  const surface = useRef<HTMLDivElement>(null);
  const picture = useRef<HTMLImageElement>(null);
  const dragOrigin = useRef<{ x: number; y: number } | null>(null);

  useLayoutEffect(() => {
    currentId.current = imageId;
  }, [imageId]);

  const run = useCallback(async (action: () => Promise<void>) => {
    if (working.current) return;
    working.current = true;
    setBusy(true);
    setError("");
    setMessage("");
    try {
      await action();
    } catch (cause) {
      setError(String(cause));
    } finally {
      working.current = false;
      setBusy(false);
    }
  }, []);

  const close = useCallback(
    (skipCopy = false) =>
      void run(async () => {
        const requestedId = currentId.current;
        try {
          if (pinned) await invoke("close_image");
          else
            await invoke("close_image", {
              imageId: requestedId,
              skipCopy,
            });
        } catch (cause) {
          if (!pinned && currentId.current !== requestedId) return;
          if (!pinned && requestedId !== null) setCanSkipCopy(true);
          throw cause;
        }
      }),
    [pinned, run],
  );

  useEffect(() => {
    if (!pinned) return;
    const element = surface.current;
    let active = true;
    let delta = 0;
    let zooming = false;
    let frame = 0;
    function schedule() {
      if (active && !zooming && !frame && delta !== 0)
        frame = requestAnimationFrame(() => void zoom());
    }
    async function zoom() {
      frame = 0;
      if (!active || delta === 0) return;
      zooming = true;
      const factor = Math.exp(-delta / 1000);
      delta = 0;
      try {
        const percent = await invoke<number>("image_zoom", { factor });
        if (active) {
          setZoomError("");
          setZoomPercent(percent);
        }
      } catch (cause) {
        delta = 0;
        if (active) setZoomError(String(cause));
      } finally {
        zooming = false;
        schedule();
      }
    }
    function wheel(event: WheelEvent) {
      event.preventDefault();
      if (!Number.isFinite(event.deltaY) || event.deltaY === 0) return;
      const unit =
        event.deltaMode === 1
          ? 16
          : event.deltaMode === 2
            ? element!.clientHeight
            : 1;
      delta = Math.max(
        -10000,
        Math.min(
          10000,
          delta + Math.max(-100, Math.min(100, event.deltaY * unit)),
        ),
      );
      schedule();
    }
    element?.addEventListener("wheel", wheel, { passive: false });
    return () => {
      active = false;
      cancelAnimationFrame(frame);
      element?.removeEventListener("wheel", wheel);
    };
  }, [pinned]);

  useEffect(() => {
    if (!pinned || !image) return;
    const { width, height } = image;
    let active = true;
    function update(size: { width: number; height: number }) {
      if (active)
        setZoomPercent(
          Math.min(size.width / width, size.height / height) * 100,
        );
    }
    const window = getCurrentWindow();
    const listeners = [
      window.onResized(({ payload }) => update(payload)),
      window.onScaleChanged(({ payload }) => update(payload.size)),
    ];
    for (const listener of listeners)
      void listener.catch((cause: unknown) => {
        if (active) setZoomError(String(cause));
      });
    return () => {
      active = false;
      for (const listener of listeners)
        void listener.then((stop) => stop()).catch(() => {});
    };
  }, [pinned, image]);

  const ready = useCallback((imageId: string | null, failed = false) => {
    void invoke("image_ready", {
      imageId,
      ...(failed && { failed: true }),
    }).catch((cause: unknown) => {
      if (currentId.current === imageId) {
        setError(String(cause));
        setCanSkipCopy(imageId !== null);
      }
    });
  }, []);

  const refreshRecent = useCallback(
    (imageId: string | null) => {
      if (pinned || !imageId) return;
      const sequence = ++recentSequence.current;
      void invoke<RecentFeedback>("recent_feedback", { imageId })
        .then((value) => {
          if (
            currentId.current === imageId &&
            recentSequence.current === sequence
          )
            setRecent(value);
        })
        .catch(() => {
          if (
            currentId.current === imageId &&
            recentSequence.current === sequence
          )
            setRecent({
              pending: false,
              retryable: false,
              warning: "无法读取暂存状态，请在近期图片中查看。",
            });
        });
    },
    [pinned],
  );

  useEffect(() => {
    if (failedReady) ready(failedReady.imageId, true);
  }, [failedReady, ready]);

  useEffect(() => {
    if (image) refreshRecent(image.imageId);
  }, [image, refreshRecent]);

  useEffect(() => {
    if (
      image &&
      picture.current?.complete &&
      picture.current.naturalWidth > 0
    ) {
      ready(image.imageId);
    }
  }, [image, ready]);

  useEffect(() => {
    let active = true;
    let sequence = 0;
    const feedbackRequests = recentSequence;
    async function load() {
      const current = ++sequence;
      try {
        const result = await invoke<ImageInit>("image_init");
        if (active && current === sequence) {
          if (result === null) {
            setImageId(null);
            setImage(undefined);
            setRecent(undefined);
            setFailedReady(undefined);
            setError("");
            setMessage("");
            setCanSkipCopy(false);
            return;
          }
          setImageId(result.imageId ?? null);
          if (typeof result.error === "string") {
            setImage(undefined);
            setRecent(undefined);
            setError(result.error);
            setCanSkipCopy(result.imageId !== null);
            setFailedReady({ imageId: result.imageId });
            return;
          }
          setImage(result);
          setFailedReady(undefined);
          setError("");
          setMessage("");
          setCanSkipCopy(false);
          setRecent(undefined);
        }
      } catch (cause) {
        if (active && current === sequence) {
          setImageId(null);
          setImage(undefined);
          setError(String(cause));
          setCanSkipCopy(false);
          setRecent(undefined);
          // Without a verified identity, return to the main window instead.
          setFailedReady({ imageId: null });
        }
      }
    }
    const unlisten = listen("pinora://preview-changed", () => void load());
    const unlistenClose = pinned
      ? undefined
      : listen("pinora://close-requested", () => close());
    const unlistenRecent = pinned
      ? undefined
      : listen("pinora://recent-changed", () =>
          refreshRecent(currentId.current),
        );
    void unlistenClose?.catch((cause: unknown) => {
      if (active) setError(String(cause));
    });
    // Subscribe before loading; a reused result window can receive another image.
    void unlisten
      .then(() => {
        if (active) void load();
      })
      .catch((cause: unknown) => {
        if (active) {
          setError(String(cause));
          void load();
        }
      });
    surface.current?.focus();
    return () => {
      active = false;
      feedbackRequests.current++;
      void unlisten.then((stop) => stop()).catch(() => {});
      void unlistenClose?.then((stop) => stop()).catch(() => {});
      void unlistenRecent?.then((stop) => stop()).catch(() => {});
    };
  }, [close, pinned, ready, refreshRecent, retry]);

  return (
    <div
      ref={surface}
      tabIndex={0}
      className={`image-window ${pinned ? "pinned" : "editor"}`}
      aria-label={
        pinned
          ? "贴图，拖动移动，滚轮缩放，双击或 Esc 关闭，右键打开菜单"
          : "截图操作"
      }
      onKeyDown={(event) => {
        if (event.key === "Escape" && !working.current) {
          event.preventDefault();
          close();
        }
        if (
          !pinned &&
          (event.ctrlKey || event.metaKey) &&
          event.key.toLowerCase() === "c"
        ) {
          event.preventDefault();
          void run(async () => {
            await invoke("copy_preview");
            setMessage("已复制图片。");
          });
        }
      }}
      onContextMenu={(event) => {
        event.preventDefault();
        if (pinned) void run(() => invoke("image_context_menu"));
      }}
      onDoubleClick={() => {
        if (pinned) close();
      }}
    >
      <div
        className="image-surface"
        style={{
          ...layoutStyle(image?.layout, image?.layout?.image),
          ...(!pinned &&
            image?.border && {
              outline: `${image.border.width}px solid ${image.border.color}`,
              outlineOffset: -image.border.width,
            }),
        }}
        onPointerDown={(event) => {
          if (event.button === 0 && !working.current) {
            dragOrigin.current = { x: event.clientX, y: event.clientY };
            event.currentTarget.setPointerCapture?.(event.pointerId);
          }
        }}
        onPointerMove={(event) => {
          const origin = dragOrigin.current;
          if (
            !origin ||
            Math.hypot(event.clientX - origin.x, event.clientY - origin.y) < 3
          )
            return;
          dragOrigin.current = null;
          if (event.currentTarget.hasPointerCapture?.(event.pointerId))
            event.currentTarget.releasePointerCapture(event.pointerId);
          void run(() => invoke("drag_image"));
        }}
        onPointerUp={() => {
          dragOrigin.current = null;
        }}
        onPointerCancel={() => {
          dragOrigin.current = null;
        }}
      >
        {image && (
          <img
            key={image.imageId ?? "pin"}
            ref={picture}
            draggable={false}
            src={`data:image/png;base64,${image.pngBase64}`}
            alt={pinned ? "置顶图片" : "截图结果"}
            onLoad={() => ready(image.imageId)}
            onError={() => {
              if (currentId.current !== image.imageId) return;
              setError("图片无法显示，请关闭后重试。");
              setCanSkipCopy(true);
              ready(image.imageId, true);
            }}
          />
        )}
      </div>
      {!pinned && (
        <div
          className="image-controls"
          style={layoutStyle(image?.layout, image?.layout?.toolbar)}
        >
          <div
            className="image-toolbar"
            role="toolbar"
            aria-label="截图操作栏"
            aria-busy={busy}
          >
            <IconButton
              label="复制"
              path="M9 9h11v11H9z M5 15H3V3h12v2"
              disabled={!image || busy}
              onClick={() =>
                void run(async () => {
                  await invoke("copy_preview");
                  setMessage("已复制图片。");
                })
              }
            />
            {(["png", "jpeg"] as const).map((format) => (
              <IconButton
                key={format}
                label={format === "png" ? "保存 PNG" : "保存 JPG"}
                path={
                  format === "png"
                    ? "M4 3h13l3 3v15H4z M8 3v6h8V3 M8 21v-7h8v7"
                    : "M12 3v12 m-5-5 5 5 5-5 M4 17v4h16v-4"
                }
                disabled={!image || busy}
                onClick={() =>
                  void run(async () => {
                    if (await invoke<boolean>("save_preview", { format }))
                      setMessage("图片已保存。");
                  })
                }
              />
            ))}
            <IconButton
              label="贴图"
              path="m9 3 6 0 -1 6 4 4v2H6v-2l4-4z M12 15v7"
              disabled={!image || busy}
              onClick={() =>
                void run(async () => {
                  await invoke("pin_preview", { imageId: currentId.current });
                  setMessage("已贴图，双击或 Esc 关闭，右键打开菜单。");
                })
              }
            />
            <IconButton
              label="关闭"
              path="m6 6 12 12 M18 6 6 18"
              disabled={busy}
              onClick={() => close()}
            />
            {canSkipCopy && error && (
              <IconButton
                label="不复制直接关闭"
                path="M9 5H4v14h5 M12 8l4 4-4 4 M8 12h13"
                disabled={busy}
                onClick={() => close(true)}
              />
            )}
            {!image && error && (
              <IconButton
                label="重新读取"
                path="M20 7v5h-5 M20 12a8 8 0 1 0-2 6"
                disabled={busy}
                onClick={() => setRetry((value) => value + 1)}
              />
            )}
          </div>
          <div
            className={`image-feedback ${error || message || recent?.pending || recent?.retryable || recent?.warning ? "has-feedback" : ""}`}
            aria-live="polite"
          >
            {error ? (
              <span className="error" role="alert">
                {error}
              </span>
            ) : (
              <span role="status">
                {message ||
                  (image
                    ? `${image.width} × ${image.height} · 拖动图片移动窗口；关闭或 Esc 会复制图片并替换剪贴板`
                    : "正在读取截图…")}
                {recent?.pending
                  ? " · 正在暂存截图…"
                  : recent?.retryable
                    ? " · 暂存失败，请在近期图片中重试。"
                    : recent?.warning
                      ? ` · ${recent.warning}`
                      : ""}
              </span>
            )}
          </div>
        </div>
      )}
      {pinned && zoomPercent !== undefined && (
        <output className="pin-zoom" aria-label="贴图缩放比例">
          {Math.round(zoomPercent)}%
        </output>
      )}
      {pinned && (error || zoomError) && (
        <div className="pin-error" role="alert">
          {error || zoomError}
          <button onClick={() => close()}>关闭</button>
        </div>
      )}
    </div>
  );
}
