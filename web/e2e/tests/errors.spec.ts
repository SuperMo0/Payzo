import { createServer } from "node:http"
import type { AddressInfo } from "node:net"
import { expect, type Page, test } from "@playwright/test"

// One test here replaces a file of the app. Playwright can't do that to a file which the service worker
// has already kept.
test.use({ serviceWorkers: "block" })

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
    page.getByRole("heading", { name: "تعذّر الاتصال ببايزو الآن" }),
  ).toBeVisible({ timeout: 15_000 })
  stalling.closeAllConnections()
  stalling.close()
})

/** What the app sends to telemetry about an error. */
async function recordedError(page: Page) {
  let recorded = ""
  await page.waitForRequest((request) => {
    if (!request.url().endsWith("/telemetry/v1/traces")) return false
    const { resourceSpans } = request.postDataJSON() as {
      resourceSpans: { scopeSpans: { spans: { name: string }[] }[] }[]
    }
    const error = resourceSpans
      .flatMap(({ scopeSpans }) => scopeSpans.flatMap(({ spans }) => spans))
      .find(({ name }) => name === "error")
    recorded = JSON.stringify(error ?? "")
    return !!error
  })
  return recorded
}

const ofType = (name: string) =>
  `{"key":"error.type","value":{"stringValue":"${name}"}}`

test("an answer the app can't read is recorded, without what was in it", async ({
  page,
}) => {
  await page.route("**/api/v1/welcome", (route) =>
    route.fulfill({ json: { message: 944123456, name: "سارة" } }),
  )
  const recorded = recordedError(page)

  await page.goto("/")

  await expect(
    page.getByRole("heading", { name: "حدث خطأ من جهتنا" }),
  ).toBeVisible()
  expect(await recorded).toContain(ofType("ZodError"))
  expect(await recorded).toContain("message: invalid_type")
  expect(await recorded).toContain("/api/v1/welcome")
  expect(await recorded).not.toMatch(/944123456|سارة/)
})

test("when a screen breaks, the error is recorded and the person can try again", async ({
  page,
}) => {
  // The welcome screen's own file, replaced with a screen that fails while it is being drawn.
  const screen = "**/assets/routes-*.js"
  await page.route(screen, (route) =>
    route.fulfill({
      contentType: "text/javascript",
      body: 'export const component = () => { throw new TypeError("no bank for 0944123456") }',
    }),
  )
  const recorded = recordedError(page)

  await page.goto("/")

  await expect(
    page.getByRole("heading", { name: "حدث خطأ من جهتنا" }),
  ).toBeVisible()
  expect(await recorded).toContain(ofType("TypeError"))
  expect(await recorded).toMatch(/assets\/routes-[^ ]+js:1:\d+/)
  expect(await recorded).not.toContain("944123456")

  await page.unroute(screen)
  await page.getByRole("button", { name: "حاول مرة أخرى" }).click()
  await expect(
    page.getByRole("heading", { name: "أهلاً بك في بايزو" }),
  ).toBeVisible()
})
