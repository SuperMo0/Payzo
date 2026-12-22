import { createServer } from "node:http"
import type { AddressInfo } from "node:net"
import { expect, test } from "@playwright/test"

test("when the server fails, the app doesn't blame the person's internet", async ({
  page,
}) => {
  // The same answer the server tests check for a failure inside the server.
  await page.route("**/api/v1/welcome", (route) =>
    route.fulfill({
      status: 500,
      contentType: "application/problem+json",
      json: {
        type: "https://tools.ietf.org/html/rfc9110#section-15.6.1",
        title: "An error occurred while processing your request.",
        status: 500,
      },
    }),
  )

  await page.goto("/")

  await expect(
    page.getByRole("heading", { name: "حدث خطأ من جهتنا" }),
  ).toBeVisible()
  await expect(page.getByText("الإنترنت")).toBeHidden()
  await expect(
    page.getByRole("button", { name: "حاول مرة أخرى" }),
  ).toBeVisible()
})

test("when the connection stalls halfway through an answer, the app says it can't reach Payzo", async ({
  page,
}) => {
  const stalling = createServer((_, response) => {
    response.writeHead(200, { "content-type": "application/json" })
    response.write('{"message":')
  })
  await new Promise<void>((ready) => stalling.listen(0, "127.0.0.1", ready))
  const { port } = stalling.address() as AddressInfo
  await page.route("**/api/v1/welcome", (route) =>
    route.continue({ url: `http://127.0.0.1:${port}/` }),
  )

  await page.goto("/")

  await expect(
    page.getByRole("heading", { name: "لا يمكننا الوصول إلى بايزو الآن" }),
  ).toBeVisible({ timeout: 15_000 })
  stalling.closeAllConnections()
  stalling.close()
})
