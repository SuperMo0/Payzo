// On GitHub, several computers share the browser tests. What none of them runs would never turn red, and nobody would see it.
import assert from "node:assert/strict"
import { readFileSync } from "node:fs"
import { test } from "node:test"

const allIn = (file, wanted) =>
  [
    ...readFileSync(new URL(`../${file}`, import.meta.url), "utf8").matchAll(
      wanted,
    ),
  ].map(([, found]) => found)

const parts = allIn(".github/workflows/ci.yml", /^ +tests: (--project .+)$/gm)

test("every project of the browser tests runs on GitHub", () => {
  const projects = allIn("web/e2e/playwright.config.ts", /\bname: "([^"]+)"/g)
  assert.ok(projects.length > 0)
  for (const project of projects)
    assert.ok(
      parts.some((part) => `${part} `.includes(`--project ${project} `)),
      `No part in ci.yml has "--project ${project}".`,
    )
})

test("where projects are divided, no piece is missing", () => {
  const pieces = Map.groupBy(
    parts.filter((part) => part.includes("--shard ")),
    (part) => part.replace(/--shard \d+/, "--shard _"),
  )
  assert.ok(pieces.size > 0)
  for (const [divided, found] of pieces) {
    const count = Number(/--shard _\/(\d+)/.exec(divided)[1])
    assert.deepEqual(
      found.map((part) => Number(/--shard (\d+)/.exec(part)[1])).toSorted(),
      Array.from({ length: count }, (_, i) => i + 1),
      `Not all ${count} pieces are in ci.yml: ${found.join(", ")}`,
    )
  }
})
