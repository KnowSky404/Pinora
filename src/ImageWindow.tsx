import { useEffect, useRef, useState } from "react";
import { invoke } from "@tauri-apps/api/core";
import { listen } from "@tauri-apps/api/event";
import type { Capture } from "./contracts";
import "./image-window.css";

export function ImageWindow({ pinned }: { pinned: boolean }) {
  const [image, setImage] = useState<Capture>();
  const [error, setError] = useState("");
  const [message, setMessage] = useState("");
  const [busy, setBusy] = useState(false);
  const working = useRef(false);
  const surface = useRef<HTMLDivElement>(null);
  const picture = useRef<HTMLImageElement>(null);

  useEffect(() => {
    if (
      image &&
      picture.current?.complete &&
      picture.current.naturalWidth > 0
    ) {
      void invoke("image_ready").catch((cause: unknown) =>
        setError(String(cause)),
      );
    }
  }, [image]);

  useEffect(() => {
    let active = true;
    let sequence = 0;
    async function load() {
      const current = ++sequence;
      try {
        const result = await invoke<Capture>("image_init");
        if (active && current === sequence) {
          setImage(result);
          setError("");
          setMessage("");
        }
      } catch (cause) {
        if (active && current === sequence) {
          setError(String(cause));
          // Show initialization errors so a hidden window cannot trap its image.
          void invoke("image_ready").catch(() => {});
        }
      }
    }
    const unlisten = listen("pinora://preview-changed", () => void load());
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
    };
  }, []);

  async function run(action: () => Promise<void>) {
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
  }
  const close = () =>
    void run(async () => {
      await invoke("close_image");
    });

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
            onLoad={() =>
              void invoke("image_ready").catch((cause: unknown) =>
                setError(String(cause)),
              )
            }
            onError={() => {
              setError("图片无法显示，请关闭后重试。");
              void invoke("image_ready").catch(() => {});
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
            <button disabled={busy} onClick={close}>
              关闭
            </button>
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
                    ? `${image.width} × ${image.height} · 拖动图片移动窗口，Esc 关闭`
                    : "正在读取截图…")}
              </span>
            )}
          </div>
        </div>
      )}
      {pinned && error && (
        <div className="pin-error" role="alert">
          {error}
          <button onClick={close}>关闭</button>
        </div>
      )}
    </div>
  );
}
