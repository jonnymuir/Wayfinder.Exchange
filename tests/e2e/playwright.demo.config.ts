import { defineConfig } from '@playwright/test';

// Not a test config: a recording tool, run by hand with `npm run demo:record`. No CI job uses it, and
// its specs live in ./demo, outside playwright.config.ts's ./tests, so CI can never pick them up.
export default defineConfig({
  testDir: './demo',
  testMatch: /.*-demo\.spec\.ts/,
  fullyParallel: false,
  workers: 1,
  timeout: 10 * 60_000,
  expect: { timeout: 30_000 },
  // Headless, as Wayfinder's own demos are: the take has no long unattended wait. Each take is checked
  // afterwards for frozen frames by extracting frames at several timestamps.
  use: { headless: true, trace: 'off' },
});
