import assert from "node:assert/strict"
import { test } from "node:test"
import { packagesIn, refusedLicences } from "./server-licences.mjs"

const rules = `
allow-licenses:
  - Apache-2.0
  - MIT
allow-dependencies-licenses:
  - pkg:npm/other # not a server package
  - pkg:nuget/Special.Thing # we asked its author
`

test("finds the packages we chose and the ones they bring along, but not our own projects", () => {
  const lock = {
    dependencies: {
      "net11.0": {
        Chosen: { type: "Direct", resolved: "1.0.0" },
        Brought: { type: "Transitive", resolved: "2.0.0" },
        "payzo.server": { type: "Project" },
      },
    },
  }

  assert.deepEqual(packagesIn(JSON.stringify(lock)), [
    "chosen/1.0.0",
    "brought/2.0.0",
  ])
})

test("refuses a licence that isn't on the list", () => {
  const licences = {
    "good/1.0.0": "MIT",
    "copyleft/1.0.0": "GPL-3.0-only",
    "either/1.0.0": "MIT OR GPL-3.0-only",
  }

  assert.deepEqual(refusedLicences(licences, rules), [
    "copyleft/1.0.0: GPL-3.0-only",
    "either/1.0.0: MIT OR GPL-3.0-only",
  ])
})

test("refuses a package that doesn't name a standard licence", () => {
  assert.deepEqual(refusedLicences({ "unknown/1.0.0": undefined }, rules), [
    "unknown/1.0.0: names no standard licence",
  ])
})

test("accepts a package that has an exception", () => {
  assert.deepEqual(
    refusedLicences({ "special.thing/3.1.0": undefined }, rules),
    [],
  )
  assert.equal(refusedLicences({ "other/1.0.0": undefined }, rules).length, 1)
})
