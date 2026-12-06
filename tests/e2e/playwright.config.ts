import { defineConfig, devices } from '@playwright/test';

// Starts the reference app (in memory, so every run starts empty) and drives it in Chromium.
export default defineConfig({
  testDir: './tests',
  fullyParallel: false,
  workers: 1,
  forbidOnly: !!process.env.CI,
  retries: 0,
  reporter: process.env.CI ? [['line'], ['html', { open: 'never' }]] : 'line',
  use: {
    baseURL: 'http://127.0.0.1:5180',
    trace: 'retain-on-failure',
  },
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'] } }],
  webServer: {
    command: 'dotnet run --project ../../samples/Wayfinder.Exchange.ReferenceApp -c Release --urls http://127.0.0.1:5180',
    url: 'http://127.0.0.1:5180/',
    env: { ASPNETCORE_ENVIRONMENT: 'Development' },
    // Always a fresh app: it keeps everything in memory, and the start link resumes any unfinished request.
    reuseExistingServer: !!process.env.REUSE_SERVER,
    timeout: 180_000,
  },
});
