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

const parts = allIn(
  ".github/workflows/ci.yml",
  /^ +tests: (--project [^#\n]+)/gm,
)
/** The pieces of what is divided, by what they are pieces of. */
const divided = Map.groupBy(parts, (part) =>
  part.replace(/--shard \d+/, "--shard _").trim(),
)

test("every project of the browser tests runs on GitHub, and only once", () => {
  const projects = allIn("web/e2e/playwright.config.ts", /\bname: "([^"]+)"/g)
  assert.ok(projects.length > 0)
  for (const project of projects)
    assert.equal(
      [...divided.keys()].filter((part) =>
        `${part} `.includes(`--project ${project} `),
      ).length,
      1,
      `Exactly one part in ci.yml has to have "--project ${project}", or all pieces of one.`,
    )
})

test("where projects are divided, no piece is missing", () => {
  const inPieces = [...divided].filter(([part]) => part.includes("--shard _"))
  assert.ok(inPieces.length > 0)
  for (const [part, pieces] of inPieces) {
    const count = Number(/--shard _\/(\d+)/.exec(part)[1])
    assert.deepEqual(
      pieces
        .map((piece) => Number(/--shard (\d+)/.exec(piece)[1]))
        .toSorted((one, other) => one - other),
      Array.from({ length: count }, (_, i) => i + 1),
      `Not all ${count} pieces are in ci.yml, or one is there twice: ${pieces.join(", ")}`,
    )
  }
})

test("the project that waits for the others doesn't run them once more", () => {
  const waiting = parts.filter((part) => part.includes("--project outage"))
  assert.ok(waiting.length > 0)
  for (const part of waiting) assert.match(part, /--no-deps\b/)
})
