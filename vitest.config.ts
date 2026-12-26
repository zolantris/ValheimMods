import { defineConfig } from "vitest/config";

export default defineConfig({
  test: {
    coverage: {
      exclude: ["scripts/tests/**"],
      include: [
        "scripts/*.{ts,mjs}",
        "scripts/launcher/*.{ts,mjs}",
        "scripts/translations/*.{ts,mjs}",
      ],
      provider: "v8",
      reporter: ["text", "html", "lcov", "json-summary"],
      thresholds: {
        branches: 90,
        functions: 90,
        lines: 90,
        statements: 90,
      },
    },
    environment: "node",
    include: ["scripts/tests/**/*.{test,spec}.{ts,mjs,js}"],
  },
});
