// On GitHub, the tests run with the browsers of Playwright's own image. Playwright finds only the browsers of its own
// version, and Dependabot raises the two in separate pull requests (.github/dependabot.yml says what to do then).
import assert from "node:assert/strict"
import { readFileSync } from "node:fs"
import { test } from "node:test"

const versionIn = (file, version) =>
  readFileSync(new URL(`../${file}`, import.meta.url), "utf8").match(
    version,
  )?.[1]

test("the browsers on GitHub have the version of Playwright that the tests use", () => {
  const tests = versionIn(
    "web/pnpm-lock.yaml",
    /^ {2}'@playwright\/test@([\d.]+)':$/m,
  )
  const browsers = versionIn(
    ".github/browsers/compose.yaml",
    /^ {4}image: mcr\.microsoft\.com\/playwright:v([\d.]+)-resolute@sha256:[\da-f]{64}$/m,
  )
  assert.ok(tests)
  assert.equal(
    browsers,
    tests,
    `The image has ${browsers} and the tests have ${tests}. Raise both together, as .github/dependabot.yml says.`,
  )
})
