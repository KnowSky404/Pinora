import { useCallback, useEffect, useRef, useState } from "react";
import { invoke } from "@tauri-apps/api/core";
import "./scroll-capture.css";

type CaptureState =
  "starting" | "capturing" | "unmatched" | "limit" | "stopped";
type CaptureStatus = {
  state: CaptureState;
  width: number;
  height: number;
  frameCount: number;
  message?: string | null;
};
type CaptureAction = "finish" | "cancel";

const statusText: Record<CaptureState, string> = {
  starting: "正在准备采集…",
  capturing: "在选区内向下滚动，等帧数增加后继续。",
  unmatched: "拼接未对齐，请滚回上次拼接处。",
  limit: "已达采集上限，可以完成截图。",
  stopped: "已停止采集。",
};

export function ScrollCaptureWindow() {
  const [status, setStatus] = useState<CaptureStatus>();
  const [statusError, setStatusError] = useState("");
  const [action, setAction] = useState<CaptureAction>();
  const [actionError, setActionError] = useState("");
  const working = useRef(false);
  const statusRequest = useRef<Promise<CaptureStatus> | undefined>(undefined);
  const mounted = useRef(false);
  const canFinish = (status?.frameCount ?? 0) > 0;

  useEffect(() => {
    mounted.current = true;
    return () => {
      mounted.current = false;
    };
  }, []);

  useEffect(() => {
    if (action) return;
    let active = true;
    let timer: number | undefined;
    async function poll() {
      const request = (statusRequest.current ??= invoke<CaptureStatus>(
        "scroll_capture_status",
      ));
      let terminal = false;
      try {
        const next = await request;
        terminal = next.state === "limit" || next.state === "stopped";
        if (active && !working.current) {
          setStatus(next);
          setStatusError("");
        }
      } catch (cause) {
        if (active && !working.current) setStatusError(String(cause));
      } finally {
        if (statusRequest.current === request)
          statusRequest.current = undefined;
        if (active && !terminal && !working.current)
          timer = window.setTimeout(() => void poll(), 350);
      }
    }
    void poll();
    return () => {
      active = false;
      window.clearTimeout(timer);
    };
  }, [action]);

  const finish = useCallback(
    async (cancel: boolean) => {
      if (working.current || (!cancel && !canFinish)) return;
      working.current = true;
      setAction(cancel ? "cancel" : "finish");
      setActionError("");
      try {
        await invoke("scroll_capture_finish", { cancel });
      } catch (cause) {
        working.current = false;
        if (mounted.current) {
          setActionError(String(cause));
          setAction(undefined);
        }
      }
    },
    [canFinish],
  );

  useEffect(() => {
    function escape(event: KeyboardEvent) {
      if (
        event.key !== "Escape" ||
        event.repeat ||
        event.isComposing ||
        event.keyCode === 229
      )
        return;
      event.preventDefault();
      void finish(true);
    }
    window.addEventListener("keydown", escape);
    return () => window.removeEventListener("keydown", escape);
  }, [finish]);

  const feedback = !action && (actionError || statusError);
  return (
    <main
      className="scroll-capture-window"
      aria-labelledby="scroll-capture-title"
    >
      <header>
        <h1 id="scroll-capture-title">滚动截图</h1>
        {status && canFinish && (
          <p className="scroll-capture-size">
            {status.width} × {status.height} · {status.frameCount} 帧
          </p>
        )}
      </header>
      <div className="scroll-capture-feedback">
        <p role="status">
          {action === "finish"
            ? "正在生成长图…"
            : action === "cancel"
              ? "正在取消…"
              : status?.message || statusText[status?.state ?? "starting"]}
        </p>
        {feedback && (
          <p className="error" role="alert">
            {actionError ? "操作失败" : "无法读取采集状态"}：{feedback}
          </p>
        )}
      </div>
      <div className="scroll-capture-actions">
        <button
          type="button"
          disabled={!!action}
          onClick={() => void finish(true)}
        >
          取消
        </button>
        <button
          type="button"
          className="primary"
          disabled={!!action || !canFinish}
          onClick={() => void finish(false)}
        >
          完成
        </button>
      </div>
    </main>
  );
}
