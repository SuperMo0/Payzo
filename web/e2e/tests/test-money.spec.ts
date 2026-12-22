import { expect } from "@playwright/test"
import { SCREENS } from "../accessibility.ts"
import { test, throughSignIn } from "../customer.ts"

// Nobody may take test money for real money, or show it to somebody as if it were.

test("every screen says that the money is only for trying things out", async ({
  page,
}) => {
  const says = page.getByText("أموال تجريبية، وليست حقيقية")

  for (const path of SCREENS) {
    await page.goto(path)
    await page.getByRole("heading", { level: 1 }).waitFor()
    await expect(says, path).toBeInViewport()
  }
  await page.context().clearCookies()
  await page.evaluate(() => {
    localStorage.clear()
  })
  await throughSignIn(page, async (path) => {
    await expect(says, path).toBeInViewport()
  })
})

test("once the server works with real money, no screen says so any more", async ({
  page,
}) => {
  const answer = page.waitForResponse("**/api/v1/session")
  await page.route("**/api/v1/session", (route) =>
    route.fulfill({
      json: {
        isSignedIn: true,
        isLocked: false,
        hasPasskey: false,
        isTestMoney: false,
      },
    }),
  )
  await page.goto("/")
  await answer

  await expect(page.getByText("أموال تجريبية")).toBeHidden()
  await page.getByRole("link", { name: "ملفي" }).tap()
  await expect(page.getByRole("heading", { level: 1 })).toHaveText("ملفي")
  await expect(page.getByText("أموال تجريبية")).toBeHidden()
})
