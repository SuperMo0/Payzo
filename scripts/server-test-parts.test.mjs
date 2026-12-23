// On GitHub, several computers share the server's tests. One takes all that the others don't, so what it leaves aside has to run
// in exactly one of them. What none of them runs would never turn red, and nobody would see it.
import assert from "node:assert/strict"
import { readFileSync } from "node:fs"
import { test } from "node:test"

const parts = [
  ...readFileSync(
    new URL("../.github/workflows/ci.yml", import.meta.url),
    "utf8",
  ).matchAll(/^ +tests: (--filter-[^#\n]+)/gm),
].map(([, found]) => found.trim())

const namesAfter = (option, part) =>
  [...part.matchAll(new RegExp(`${option} (\\S+)`, "g"))].map(
    ([, name]) => name,
  )

test("each part only chooses by namespace, and names one after each option", () => {
  assert.ok(parts.length > 0)
  for (const part of parts)
    assert.match(part, /^(--filter-(not-)?namespace [\w.]+( |$))+$/)
})

test("what the last part leaves aside runs in exactly one of the others", () => {
  const rest = parts.filter((part) => part.includes("--filter-not-namespace "))
  assert.equal(rest.length, 1, "Exactly one part has to take all the rest.")
  assert.deepEqual(namesAfter("--filter-namespace", rest[0]), [])

  const others = parts.filter((part) => part !== rest[0])
  assert.deepEqual(
    others.flatMap((part) => namesAfter("--filter-namespace", part)).toSorted(),
    namesAfter("--filter-not-namespace", rest[0]).toSorted(),
  )
})
