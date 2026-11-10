import {
  useCallback,
  useEffect,
  useLayoutEffect,
  useRef,
  useState,
} from "react";
import { invoke } from "@tauri-apps/api/core";
import { listen } from "@tauri-apps/api/event";
import type { Capture } from "./contracts";
import "./image-window.css";

type ImageCapture = Capture & { imageId: string | null; error?: null };
type ImageInit = ImageCapture | { imageId: string | null; error: string };
type RecentFeedback = {
  pending: boolean;
  retryable: boolean;
  warning: string | null;
};

export function ImageWindow({ pinned }: { pinned: boolean }) {
  const [image, setImage] = useState<ImageCapture>();
  const [error, setError] = useState("");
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

  const ready = useCallback((imageId: string | null) => {
    void invoke("image_ready", { imageId }).catch((cause: unknown) => {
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
    if (failedReady) ready(failedReady.imageId);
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
            {!image && error && (
              <button
                disabled={busy}
                onClick={() => setRetry((value) => value + 1)}
              >
                重新读取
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
      {pinned && error && (
        <div className="pin-error" role="alert">
          {error}
          <button onClick={() => close()}>关闭</button>
        </div>
      )}
    </div>
  );
}
