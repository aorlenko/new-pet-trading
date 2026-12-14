import react from "@vitejs/plugin-react";
import { defineConfig } from "vite";

// Compose supplies this server-side URL. Browser API and EventSource URLs stay relative.
const backendTarget = process.env.BACKEND_PROXY_TARGET;

export default defineConfig({
  plugins: [react()],
  server: {
    proxy: backendTarget
      ? {
          "^/(api|health)(/|[?]|$)": { target: backendTarget, changeOrigin: true },
        }
      : undefined,
  },
});
