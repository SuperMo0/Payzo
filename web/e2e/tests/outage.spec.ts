import { expect } from "@playwright/test"
import { test } from "../customer.ts"
import { compose } from "../stack.ts"

test.afterEach(() => {
  compose("start", "server-1", "server-2")
})

test("when the server can't be reached, the app says so and can try again", async ({
  page,
  request,
}) => {
  test.slow() // stopping and starting the servers takes most of it
  compose("kill", "server-1", "server-2")

  // The gateway answers in the server's place, in the same format.
  const answer = await request.get("/api/v1/welcome")
  expect(answer.status()).toBe(503)
  expect(answer.headers()["content-type"]).toBe("application/problem+json")
  expect(await answer.json()).toEqual({
    type: "https://tools.ietf.org/html/rfc9110#section-15.6.4",
    title: "Service Unavailable",
    status: 503,
  })

  await page.goto("/")
  await expect(
    page.getByRole("heading", { name: "تعذّر الاتصال ببايزو الآن" }),
  ).toBeVisible()

  compose("start", "server-1", "server-2")
  await expect(async () => {
    expect((await request.get("/api/v1/welcome")).ok()).toBe(true)
  }).toPass({ timeout: 30_000 })
  await page.getByRole("button", { name: "حاول مرة أخرى" }).click()
  // A server that has just started is slow to look up its first customer. The app waits for 10 seconds.
  await expect(
    page.getByRole("heading", { name: "أهلاً بك في بايزو" }),
  ).toBeVisible({ timeout: 10_000 })
  // The button is gone, so a keyboard or screen reader carries on from the new content.
  await expect(page.getByRole("main")).toBeFocused()
})
