import { useCallback, useEffect, useRef, useState } from "react";
import { invoke } from "@tauri-apps/api/core";
import "./scroll-capture.css";

type CaptureState =
  | "starting"
  | "capturing"
  | "waitingForScroll"
  | "unmatched"
  | "limit"
  | "stopped";
type CaptureStatus = {
  state: CaptureState;
  width: number;
  height: number;
  frameCount: number;
  message?: string | null;
  paused?: boolean;
  shortcuts?: [string, string] | null;
};
type CaptureAction = "finish" | "cancel" | "resume" | "firstFrame";

const statusText: Record<CaptureState, string> = {
  starting: "正在准备采集…",
  capturing: "在选区内向下滚动，等帧数增加后继续。",
  waitingForScroll: "未检测到滚动。点击目标窗口，小幅滚动后稍停。",
  unmatched: "拼接未对齐。滚回上次拼接处，再小幅滚动。",
  limit: "已达采集上限，请检查结果。",
  stopped: "已停止采集。",
};

const actionText: Record<CaptureAction, string> = {
  finish: "正在生成长图…",
  cancel: "正在取消…",
  resume: "正在切换到采集…",
  firstFrame: "正在生成截图…",
};

export function ScrollCaptureWindow() {
  const [status, setStatus] = useState<CaptureStatus>();
  const [statusError, setStatusError] = useState("");
  const [action, setAction] = useState<CaptureAction>();
  const [actionError, setActionError] = useState("");
  const working = useRef(false);
  const statusRequest = useRef<Promise<CaptureStatus> | undefined>(undefined);
  const mounted = useRef(false);
  const frameCount = status?.frameCount ?? 0;
  const canFinish = frameCount >= 2;
  const canUseFirst = frameCount === 1;
  const shortcuts = status?.shortcuts;
  const canResume =
    !!status?.paused &&
    !!shortcuts &&
    status.state !== "limit" &&
    status.state !== "stopped";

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

  const perform = useCallback(
    async (next: CaptureAction) => {
      if (
        working.current ||
        (next === "finish" && !canFinish) ||
        (next === "firstFrame" && !canUseFirst) ||
        (next === "resume" && !canResume)
      )
        return;
      working.current = true;
      setAction(next);
      setActionError("");
      try {
        if (next === "resume") {
          await invoke("scroll_capture_resume");
          working.current = false;
          if (mounted.current) {
            setStatus((previous) => previous && { ...previous, paused: false });
            setAction(undefined);
          }
        } else {
          await invoke("scroll_capture_finish", {
            cancel: next === "cancel",
            ...(next === "firstFrame" && { useFirstFrame: true }),
          });
        }
      } catch (cause) {
        working.current = false;
        if (mounted.current) {
          setActionError(String(cause));
          setAction(undefined);
        }
      }
    },
    [canFinish, canUseFirst, canResume],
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
      void perform("cancel");
    }
    window.addEventListener("keydown", escape);
    return () => window.removeEventListener("keydown", escape);
  }, [perform]);

  const feedback = !action && (actionError || statusError);
  const currentMessage =
    status?.message ||
    (canResume && status?.state !== "unmatched"
      ? frameCount > 0
        ? "采集已暂停。"
        : "开始后在目标窗口向下滚动。"
      : statusText[status?.state ?? "starting"]);
  return (
    <main
      className="scroll-capture-window"
      aria-labelledby="scroll-capture-title"
    >
      <header>
        <h1 id="scroll-capture-title">滚动截图</h1>
        {status && frameCount > 0 && (
          <p className="scroll-capture-size">
            {status.width} × {status.height} · {status.frameCount} 帧
          </p>
        )}
      </header>
      <div className="scroll-capture-feedback">
        <p role="status">{action ? actionText[action] : currentMessage}</p>
        {canResume && shortcuts && !action && (
          <p className="scroll-capture-shortcuts">
            <span>
              <kbd>{shortcuts[0]}</kbd> 查看进度
            </span>
            <span>
              <kbd>{shortcuts[1]}</kbd> 取消
            </span>
          </p>
        )}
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
          onClick={() => void perform("cancel")}
        >
          取消
        </button>
        {canUseFirst && (
          <button
            type="button"
            disabled={!!action}
            onClick={() => void perform("firstFrame")}
          >
            使用首帧
          </button>
        )}
        <button
          type="button"
          className={canResume ? undefined : "primary"}
          disabled={!!action || !canFinish}
          onClick={() => void perform("finish")}
        >
          完成
        </button>
        {canResume && (
          <button
            type="button"
            className="primary"
            disabled={!!action}
            onClick={() => void perform("resume")}
          >
            {frameCount > 0 ? "继续采集" : "开始采集"}
          </button>
        )}
      </div>
    </main>
  );
}
