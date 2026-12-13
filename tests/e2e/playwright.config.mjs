import { defineConfig } from "@playwright/test";

const webUrl = process.env.APPLYMATE_WEB_URL;
if (!webUrl) {
  throw new Error("APPLYMATE_WEB_URL must point to the disposable E2E web instance.");
}
const webEndpoint = new URL(webUrl);
if (!["localhost", "127.0.0.1"].includes(webEndpoint.hostname) || !webEndpoint.port || webEndpoint.port === "3000") {
  throw new Error("Destructive E2E tests only accept a local disposable web instance on an explicit non-default port (for example 3001).");
}

export default defineConfig({
  testDir: ".",
  testMatch: "*.e2e.spec.mjs",
  timeout: 90_000,
  expect: {
    timeout: 15_000
  },
  fullyParallel: false,
  workers: 1,
  reporter: [
    ["list"],
    ["html", { outputFolder: "playwright-report", open: "never" }]
  ],
  use: {
    baseURL: webUrl,
    trace: "retain-on-failure",
    screenshot: "only-on-failure"
  }
});
