import {
  useCallback,
  useEffect,
  useEffectEvent,
  useRef,
  useState,
} from "react";
import { invoke } from "@tauri-apps/api/core";
import { listen } from "@tauri-apps/api/event";

export interface RecentEntry {
  id: string;
  capturedAtMs: number;
  width: number;
  height: number;
}

interface RecentStatus {
  defaultLimit: number;
  entries: RecentEntry[];
  limit: number;
  directory: string;
  pending: boolean;
  retryable: boolean;
  warning: string | null;
}

const maxThumbnails = 8;
let activeThumbnailRequests = 0;
const thumbnailQueue: (() => void)[] = [];

function queueThumbnail(task: () => Promise<void>) {
  let cancelled = false;
  let started = false;
  function start() {
    if (cancelled) return;
    started = true;
    activeThumbnailRequests++;
    void task().finally(() => {
      activeThumbnailRequests--;
      thumbnailQueue.shift()?.();
    });
  }
  if (activeThumbnailRequests < maxThumbnails) start();
  else thumbnailQueue.push(start);
  return () => {
    cancelled = true;
    if (!started) {
      const position = thumbnailQueue.indexOf(start);
      if (position >= 0) thumbnailQueue.splice(position, 1);
    }
  };
}

function Thumbnail({ id }: { id: string }) {
  const [thumbnail, setThumbnail] = useState("");
  const [error, setError] = useState("");

  useEffect(() => {
    let active = true;
    const cancel = queueThumbnail(() =>
      invoke<string>("recent_thumbnail", { id })
        .then((result) => {
          if (active) setThumbnail(result);
        })
        .catch((cause: unknown) => {
          if (active) setError(String(cause));
        }),
    );
    return () => {
      active = false;
      cancel();
    };
  }, [id]);

  return thumbnail ? (
    <img src={`data:image/png;base64,${thumbnail}`} alt="截图缩略图" />
  ) : (
    <span>{error ? `缩略图不可用：${error}` : "正在读取…"}</span>
  );
}

function RecentItem({
  entry,
  onOpen,
  onVisibility,
  onRemove,
  busy,
  active,
}: {
  entry: RecentEntry;
  onOpen: (id: string) => void;
  onVisibility: (id: string, visible: boolean) => void;
  active: boolean;
  busy: boolean;
  onRemove: (id: string) => void;
}) {
  const element = useRef<HTMLLIElement>(null);

  useEffect(() => {
    const observer =
      typeof IntersectionObserver === "undefined"
        ? undefined
        : new IntersectionObserver((items) => {
            onVisibility(
              entry.id,
              items.some((item) => item.isIntersecting),
            );
          });
    if (observer && element.current) observer.observe(element.current);
    else onVisibility(entry.id, true);
    return () => {
      observer?.disconnect();
      onVisibility(entry.id, false);
    };
  }, [entry.id, onVisibility]);

  return (
    <li ref={element} className="recent-item">
      <div className="recent-thumbnail">
        {active && <Thumbnail id={entry.id} />}
      </div>
      <div>
        <strong>{new Date(entry.capturedAtMs).toLocaleString()}</strong>
        <p className="hint">
          {entry.width} × {entry.height} 像素
        </p>
        <div className="toolbar">
          <button disabled={busy} onClick={() => onOpen(entry.id)}>
            打开截图
          </button>
          <button
            disabled={busy}
            onClick={() => onRemove(entry.id)}
            aria-label={`清理图片 ${new Date(entry.capturedAtMs).toLocaleString()}`}
          >
            清理图片
          </button>
        </div>
      </div>
    </li>
  );
}

export function RecentImages({
  desktop,
  onOpen,
  configError,
  canReloadConfig,
  onReloadSettings,
}: {
  desktop: boolean;
  onOpen: (id: string) => void;
  configError?: string | null;
  canReloadConfig?: boolean;
  onReloadSettings?: () => Promise<void>;
}) {
  const [status, setStatus] = useState<RecentStatus>();
  const [limit, setLimit] = useState("10");
  const [error, setError] = useState("");
  const [message, setMessage] = useState("");
  const [busy, setBusy] = useState(false);
  const sequence = useRef(0);
  const working = useRef(false);
  const [visible, setVisible] = useState<string[]>([]);
  const onVisibility = useCallback((id: string, inView: boolean) => {
    setVisible((current) => {
      if (inView) return current.includes(id) ? current : [...current, id];
      return current.includes(id)
        ? current.filter((value) => value !== id)
        : current;
    });
  }, []);

  async function refresh(resetLimit = false) {
    const current = ++sequence.current;
    try {
      const result = await invoke<RecentStatus>("recent_status");
      if (current !== sequence.current) return;
      setStatus(result);
      if (resetLimit) setLimit(String(result.limit));
      setError("");
    } catch (cause) {
      if (current === sequence.current) setError(String(cause));
    }
  }

  const onChanged = useEffectEvent(() => void refresh());
  const onInitial = useEffectEvent(() => void refresh(true));
  useEffect(() => {
    if (!desktop) return;
    let active = true;
    const requests = sequence;
    const pending = listen("pinora://recent-changed", () => onChanged());
    void pending.catch((cause: unknown) => {
      if (active) setError(String(cause));
    });
    void Promise.resolve().then(() => {
      if (active) onInitial();
    });
    return () => {
      active = false;
      requests.current++;
      void pending.then((unlisten) => unlisten()).catch(() => {});
    };
  }, [desktop]);

  async function run(
    action: () => Promise<RecentStatus | null>,
    successMessage = "近期图片设置已更新。",
  ) {
    if (working.current) return;
    working.current = true;
    setBusy(true);
    setError("");
    setMessage("");
    try {
      const result = await action();
      if (result) {
        sequence.current++;
        setStatus(result);
        setLimit(String(result.limit));
        setMessage(successMessage);
      }
    } catch (cause) {
      setError(String(cause));
    } finally {
      working.current = false;
      setBusy(false);
    }
  }

  function saveLimit() {
    const value = Number(limit);
    if (!Number.isInteger(value) || value < 1 || value > 100) {
      setError("请输入 1 到 100 之间的整数。");
      return;
    }
    void run(() =>
      invoke<RecentStatus | null>("recent_set_limit", { limit: value }),
    );
  }

  return (
    <section aria-labelledby="recent-heading">
      <h2 id="recent-heading">近期图片</h2>
      <p>
        截图会自动暂存在本机，达到数量上限后替换最旧的图片。暂存不是正式保存；选择云同步目录时，文件可能由同步服务上传。
      </p>
      {!desktop && <p className="notice">请在桌面应用中查看近期图片。</p>}
      {configError && (
        <p className="error" role="alert">
          {configError}{" "}
          {canReloadConfig
            ? "请修复原设置文件后重新读取。"
            : "请检查原设置文件后重启应用。"}{" "}
          当前截图仍可复制或另存。
        </p>
      )}
      {configError && canReloadConfig && onReloadSettings && (
        <button
          disabled={busy}
          onClick={() =>
            void run(async () => {
              await onReloadSettings();
              return invoke<RecentStatus>("recent_status");
            }, "设置已重新读取；如有未暂存的截图，请重试暂存。")
          }
        >
          修复文件后重新读取设置
        </button>
      )}
      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}
      {message && <p role="status">{message}</p>}
      {status?.warning && (
        <p className="notice" role="status">
          {status.warning}
        </p>
      )}
      {status && (
        <>
          <div className="settings-fields recent-settings">
            <div className="setting-row">
              <label>
                最多暂存
                <input
                  type="number"
                  min="1"
                  max="100"
                  step="1"
                  value={limit}
                  onChange={(event) => setLimit(event.target.value)}
                />
                张
              </label>
              <div className="toolbar">
                <button disabled={busy} onClick={saveLimit}>
                  保存数量
                </button>
                <button
                  disabled={busy}
                  onClick={() =>
                    void run(() =>
                      invoke<RecentStatus | null>("recent_set_limit", {
                        limit: status.defaultLimit,
                      }),
                    )
                  }
                >
                  恢复默认数量
                </button>
                <button
                  disabled={busy}
                  onClick={() =>
                    void run(() =>
                      invoke<RecentStatus | null>("recent_choose_directory"),
                    )
                  }
                >
                  选择目录
                </button>
                <button
                  disabled={busy}
                  onClick={() =>
                    void run(() =>
                      invoke<RecentStatus | null>("recent_choose_directory", {
                        reset: true,
                      }),
                    )
                  }
                >
                  恢复默认目录
                </button>
              </div>
            </div>
            <p className="hint recent-directory">
              暂存目录：{status.directory}
              。恢复默认目录会迁移暂存图片，保留当前数量设置。
            </p>
          </div>
          <div className="toolbar recent-actions">
            <button
              disabled={busy}
              onClick={() =>
                void run(async () => {
                  await invoke("open_recent_directory");
                  return null;
                })
              }
            >
              打开所在目录
            </button>
            <button
              disabled={busy || status.pending || !status.entries.length}
              onClick={() =>
                void run(
                  () => invoke<RecentStatus | null>("recent_remove"),
                  "已清空近期图片。",
                )
              }
            >
              一键清空
            </button>
          </div>
          {status.pending && <p role="status">正在暂存截图…</p>}
          {status.retryable && (
            <button
              disabled={busy}
              onClick={() =>
                void run(
                  () => invoke<RecentStatus>("recent_retry"),
                  "正在重试暂存当前截图。",
                )
              }
            >
              重试暂存当前截图
            </button>
          )}
          {status.entries.length ? (
            <ul className="recent-list">
              {status.entries.map((entry) => (
                <RecentItem
                  key={entry.id}
                  entry={entry}
                  onOpen={onOpen}
                  onVisibility={onVisibility}
                  busy={busy || status.pending}
                  onRemove={(id) =>
                    void run(
                      () =>
                        invoke<RecentStatus | null>("recent_remove", { id }),
                      "已清理暂存图片。",
                    )
                  }
                  active={visible.slice(0, maxThumbnails).includes(entry.id)}
                />
              ))}
            </ul>
          ) : (
            <div className="empty">暂无近期图片。</div>
          )}
        </>
      )}
    </section>
  );
}
