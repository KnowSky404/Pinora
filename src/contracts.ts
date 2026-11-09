// Keep IPC fields aligned with pinora-core's serde camelCase types.
export interface Display {
  id: number;
  name: string;
  x: number;
  y: number;
  width: number;
  height: number;
  scaleFactor: number;
  rotation: number;
  primary: boolean;
  coordinateSpace: "physicalPixels" | "logicalPoints";
}

export interface Capture {
  displayId: number | null;
  width: number;
  height: number;
  pngBase64: string;
}

export function preferredDisplay(displays: Display[]): number | undefined {
  return (displays.find((display) => display.primary) ?? displays[0])?.id;
}
