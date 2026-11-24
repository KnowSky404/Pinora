import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";

export default defineConfig({
  plugins: [react()],
  clearScreen: false,
  envPrefix: ["VITE_"],
  server: {
    host: "::",
    port: 1420,
    strictPort: true,
    allowedHosts: process.env.PINORA_DEV_HOST
      ? [process.env.PINORA_DEV_HOST]
      : [],
  },
  build: { target: ["es2022", "safari15"] },
});
