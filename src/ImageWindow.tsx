import { useCallback, useEffect, useRef, useState } from "react";
import { invoke } from "@tauri-apps/api/core";
import { listen } from "@tauri-apps/api/event";
import type { Capture } from "./contracts";
import "./image-window.css";

type ImageCapture = Capture & { imageId: string | null };

export function ImageWindow({ pinned }: { pinned: boolean }) {
  const [image, setImage] = useState<ImageCapture>();
  const [error, setError] = useState("");
  const [message, setMessage] = useState("");
  const [busy, setBusy] = useState(false);
  const [canSkipCopy, setCanSkipCopy] = useState(false);
  const working = useRef(false);
  const currentImage = useRef<ImageCapture | undefined>(undefined);
  const surface = useRef<HTMLDivElement>(null);
  const picture = useRef<HTMLImageElement>(null);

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
        try {
          if (pinned) await invoke("close_image");
          else
            await invoke("close_image", {
              imageId: currentImage.current?.imageId ?? null,
              skipCopy,
            });
        } catch (cause) {
          if (!pinned) setCanSkipCopy(true);
          throw cause;
        }
      }),
    [pinned, run],
  );

  const ready = useCallback((imageId: string | null) => {
    void invoke("image_ready", { imageId }).catch((cause: unknown) => {
      if ((currentImage.current?.imageId ?? null) === imageId) {
        setError(String(cause));
        setCanSkipCopy(true);
      }
    });
  }, []);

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
    async function load() {
      const current = ++sequence;
      try {
        const result = await invoke<ImageCapture>("image_init");
        if (active && current === sequence) {
          currentImage.current = result;
          setImage(result);
          setError("");
          setMessage("");
          setCanSkipCopy(false);
        }
      } catch (cause) {
        if (active && current === sequence) {
          currentImage.current = undefined;
          setImage(undefined);
          setError(String(cause));
          setCanSkipCopy(true);
          // Show initialization errors so a hidden window cannot trap its image.
          ready(null);
        }
      }
    }
    const unlisten = listen("pinora://preview-changed", () => void load());
    const unlistenClose = pinned
      ? undefined
      : listen("pinora://close-requested", () => close());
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
      void unlisten.then((stop) => stop()).catch(() => {});
      void unlistenClose?.then((stop) => stop()).catch(() => {});
    };
  }, [close, pinned, ready]);

  return (
    <div
      ref={surface}
      tabIndex={0}
      className={`image-window ${pinned ? "pinned" : "editor"}`}
      aria-label={pinned ? "贴图，拖动移动，Esc 或右键关闭" : "截图操作"}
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
        if (pinned && !working.current) close();
      }}
    >
      <div
        className="image-surface"
        onPointerDown={(event) => {
          if (event.button === 0 && !working.current)
            void run(async () => {
              await invoke("drag_image");
            });
        }}
      >
        {image && (
          <img
            ref={picture}
            draggable={false}
            src={`data:image/png;base64,${image.pngBase64}`}
            alt={pinned ? "置顶图片" : "截图结果"}
            onLoad={() => ready(image.imageId)}
            onError={() => {
              setError("图片无法显示，请关闭后重试。");
              setCanSkipCopy(true);
              ready(image.imageId);
            }}
          />
        )}
      </div>
      {!pinned && (
        <div className="image-controls">
          <div
            className="image-toolbar"
            role="toolbar"
            aria-label="截图操作栏"
            aria-busy={busy}
          >
            <button
              disabled={!image || busy}
              onClick={() =>
                void run(async () => {
                  await invoke("copy_preview");
                  setMessage("已复制图片。");
                })
              }
            >
              复制
            </button>
            {(["png", "jpeg"] as const).map((format) => (
              <button
                key={format}
                disabled={!image || busy}
                onClick={() =>
                  void run(async () => {
                    if (await invoke<boolean>("save_preview", { format }))
                      setMessage("图片已保存。");
                  })
                }
              >
                {format === "png" ? "保存 PNG" : "保存 JPG"}
              </button>
            ))}
            <button
              disabled={!image || busy}
              onClick={() =>
                void run(async () => {
                  await invoke("pin_preview");
                  setMessage("已贴图，Esc 或右键关闭贴图。");
                })
              }
            >
              贴图
            </button>
            <button disabled={busy} onClick={() => close()}>
              关闭
            </button>
            {canSkipCopy && error && (
              <button disabled={busy} onClick={() => close(true)}>
                不复制直接关闭
              </button>
            )}
          </div>
          <div className="image-feedback" aria-live="polite">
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
              </span>
            )}
          </div>
        </div>
      )}
      {pinned && error && (
        <div className="pin-error" role="alert">
          {error}
          <button onClick={() => close()}>关闭</button>
        </div>
      )}
    </div>
  );
}
