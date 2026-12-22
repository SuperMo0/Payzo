import { expect, test } from "@playwright/test"
import { compose } from "../stack.ts"

test.afterEach(() => {
  compose("start", "server-1", "server-2")
})

test("when the server can't be reached, the app says so and can try again", async ({
  page,
  request,
}) => {
  compose("kill", "server-1", "server-2")

  await page.goto("/")
  await expect(
    page.getByRole("heading", { name: "لا يمكننا الوصول إلى بايزو الآن" }),
  ).toBeVisible()

  compose("start", "server-1", "server-2")
  await expect(async () => {
    expect((await request.get("/api/v1/welcome")).ok()).toBe(true)
  }).toPass({ timeout: 30_000 })
  await page.getByRole("button", { name: "حاول مرة أخرى" }).click()
  await expect(
    page.getByRole("heading", { name: "أهلاً بك في بايزو" }),
  ).toBeVisible()
})
