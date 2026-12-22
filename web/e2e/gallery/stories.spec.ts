import { readFileSync } from "node:fs"
import { resolve } from "node:path"
import { test } from "@playwright/test"
import { expectAccessible, expectFits, LOOKS } from "../accessibility.ts"
import { openStory } from "./story.ts"

const index = resolve(import.meta.dirname, "../../gallery/dist/index.json")
const { entries } = JSON.parse(readFileSync(index, "utf8")) as {
  entries: Record<string, { title: string; name: string }>
}

for (const [id, { title, name }] of Object.entries(entries)) {
  test(`${title}, ${name}: accessible in every look`, async ({ page }) => {
    for (const look of LOOKS) {
      await test.step(`${look.language}, ${look.theme}`, async () => {
        await openStory(page, id, look)
        await expectAccessible(page)
        await expectFits(page)
      })
    }
  })
}
