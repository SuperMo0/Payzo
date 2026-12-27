import { randomUUID } from "node:crypto"
import { rmSync } from "node:fs"
import { tmpdir } from "node:os"
import { join } from "node:path"
import { expect } from "@playwright/test"
import { writeFilm } from "../codes.ts"
import { somebodyElse, test, withBank } from "../paying.ts"

// Chromium's own camera, permission and film, with nothing of the test's in between. In front of the camera it plays a file.

const FILM = join(tmpdir(), `payzo-film-${randomUUID()}.y4m`)

test.use({
  channel: "chromium", // the small one of the other tests has no camera at all
  launchOptions: {
    executablePath: process.env.PLAYWRIGHT_CHROMIUM_PATH,
    args: [
      "--use-fake-device-for-media-stream",
      `--use-file-for-fake-video-capture=${FILM}`,
    ],
  },
})
test.afterAll(() => {
  rmSync(FILM, { force: true })
})

test("a camera that films the code on somebody's screen finds the person", async ({
  page,
  browser,
}) => {
  test.slow() // two people, and a bank for each
  const other = await somebodyElse(browser)
  await other.page.getByRole("link", { name: "استلام" }).tap()
  const code = other.page.locator("[data-part=code]")
  await expect(code.getByRole("img")).toBeVisible()
  writeFilm(FILM, await code.screenshot({ animations: "disabled" }))
  await withBank(page)
  await page.context().grantPermissions(["camera"])

  await page.getByRole("link", { name: "مسح" }).tap()

  await expect(page.getByRole("status").getByText(other.name)).toBeVisible({
    timeout: 20_000,
  })
  await expect(page.locator("video")).toHaveCount(0)
})

test("somebody who says no to the camera has other ways", async ({ page }) => {
  await withBank(page)
  // Nobody has allowed it, and without a person to ask, Chromium takes that for a no.
  await page.getByRole("link", { name: "مسح" }).tap()

  await expect(
    page.getByRole("heading", { name: "لا يستطيع بايزو استخدام الكاميرا" }),
  ).toBeVisible()
  await expect(page.getByLabel("من صورة")).toBeAttached()
  await expect(page.getByRole("link", { name: "برقم الهاتف" })).toBeVisible()
})
