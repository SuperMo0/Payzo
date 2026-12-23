// The browser tests run in Playwright's own image on GitHub, which holds the browsers of one version. Dependabot
// raises the image and the tests in two pull requests, so each of them needs the line of the other.
import assert from "node:assert/strict"
import { readFileSync } from "node:fs"
import { test } from "node:test"

const versionsIn = (file, version) =>
  [
    ...readFileSync(new URL(`../${file}`, import.meta.url), "utf8").matchAll(
      version,
    ),
  ].map(([, found]) => found)

test("the browsers on GitHub have the version of Playwright that the tests use", () => {
  const tests = versionsIn(
    "web/pnpm-lock.yaml",
    /^ {2}'@playwright\/test@([\d.]+)':$/gm,
  )
  const image = versionsIn(
    ".github/browsers/compose.yaml",
    /^ +image: mcr\.microsoft\.com\/playwright:v([\d.]+)-resolute@sha256:[\da-f]{64}$/gm,
  )
  assert.equal(tests.length, 1)
  assert.deepEqual(image, tests)
})
