import { invoke } from "@tauri-apps/api/core";
import { useCallback, useRef } from "react";
import type { AnnotationPreferencePatch } from "./annotation";

export function useAnnotationPreferenceSaves(
  report: (message: string) => void,
  sessionId?: number,
  onSaved?: (patch: AnnotationPreferencePatch) => void,
) {
  const active = useRef<Promise<string | null> | null>(null);
  const pending = useRef<AnnotationPreferencePatch | null>(null);
  const save = useCallback(
    (patch: AnnotationPreferencePatch) => {
      pending.current = { ...pending.current, ...patch };
      active.current ??= Promise.resolve().then(async () => {
        let failure = null;
        let saved: AnnotationPreferencePatch = {};
        while (pending.current) {
          const batch = pending.current;
          pending.current = null;
          try {
            const warning = await invoke<string | null>(
              "save_annotation_preferences",
              {
                updates: Object.entries(batch).map(([field, value]) => ({
                  [field]: value,
                })),
                ...(sessionId === undefined ? {} : { sessionId }),
              },
            );
            saved = { ...saved, ...batch };
            if (warning) report(`标注偏好已保存：${warning}`);
          } catch (cause) {
            failure = `无法保存标注偏好：${String(cause)}`;
            report(failure);
          }
        }
        onSaved?.(saved);
        active.current = null;
        return failure;
      });
    },
    [onSaved, report, sessionId],
  );
  return { save, active };
}
