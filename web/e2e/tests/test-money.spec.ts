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
    // The first screen says it in its own words.
    const onFirst = page.getByText("نسخة تجريبية بأموال تجريبية")
    await expect(path === "/welcome" ? onFirst : says, path).toBeInViewport()
  })
})

test("so do the screens for when something goes wrong", async ({ page }) => {
  const says = page.getByText("أموال تجريبية، وليست حقيقية")
  await page.goto("/")
  await page.evaluate(() => {
    localStorage.clear() // so the app has to ask who is signed in
  })
  let answer = () => {}
  const asked = new Promise<void>((resolve) => (answer = resolve))
  await page.route("**/api/v1/session", async (route) => {
    await asked
    await route.abort()
  })
  await page.goto("/")
  await expect(says, "while the app finds out who it is").toBeInViewport()

  answer()
  await page.getByRole("alert").waitFor()
  await expect(says, "without an answer").toBeInViewport()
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
