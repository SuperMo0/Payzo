import { createServer } from "node:http"
import type { AddressInfo } from "node:net"
import { expect, type Page } from "@playwright/test"
import { test } from "../customer.ts"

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

test("a huge request is refused before it reaches a server, in the format of every error", async ({
  page,
}) => {
  const answer = await page.request.post("/api/v1/sign-in/code", {
    data: { phone: "0".repeat(1_000_000) },
  })

  expect(answer.status()).toBe(413)
  expect(answer.headers()["content-type"]).toBe("application/problem+json")
  expect(await answer.json()).toMatchObject({ status: 413 })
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

/** What the app sends to telemetry about the next error, or about the next one with `about` in it. */
async function recordedError(page: Page, about = "") {
  let recorded = ""
  await page.waitForRequest((request) => {
    if (!request.url().endsWith("/telemetry/v1/traces")) return false
    const { resourceSpans } = request.postDataJSON() as {
      resourceSpans: { scopeSpans: { spans: { name: string }[] }[] }[]
    }
    const error = resourceSpans
      .flatMap(({ scopeSpans }) => scopeSpans.flatMap(({ spans }) => spans))
      .find(
        (span) => span.name === "error" && JSON.stringify(span).includes(about),
      )
    recorded = JSON.stringify(error ?? "")
    return !!error
  })
  return recorded
}

/** When it happened, in milliseconds. */
const timeOf = (recorded: string) =>
  Number(/"startTimeUnixNano":"(\d+)"/.exec(recorded)![1]) / 1_000_000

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

test("an error before telemetry is there brings it at once, and is recorded with the time at which it happened", async ({
  page,
}) => {
  // The first screen is never done without its fonts, and telemetry would wait for that.
  const never = new Promise<void>(() => undefined)
  await page.route("**/*.woff2", () => never)
  let answer = () => {}
  const answered = new Promise<void>((resolve) => (answer = resolve))
  await page.route("**/api/v1/welcome", async (route) => {
    await answered
    await route.fulfill({ json: { message: 944123456 } })
  })
  let asked = false
  let arrive = () => {}
  const arrived = new Promise<void>((resolve) => (arrive = resolve))
  await page.route("**/assets/telemetry-*.js", async (route) => {
    asked = true
    await arrived
    await route.continue()
  })
  const recorded = recordedError(page)

  const question = page.waitForRequest("**/api/v1/welcome")
  await page.goto("/", { waitUntil: "commit" })
  await question
  await page.waitForTimeout(1_000)
  expect(asked).toBe(false)

  const before = Date.now()
  answer()
  await expect(
    page.getByRole("heading", { name: "حدث خطأ من جهتنا" }),
  ).toBeVisible()
  await expect.poll(() => asked).toBe(true)
  const after = Date.now()
  await page.waitForTimeout(1_000)
  arrive()

  expect(await recorded).toContain(ofType("ZodError"))
  expect(timeOf(await recorded)).toBeGreaterThanOrEqual(before)
  expect(timeOf(await recorded)).toBeLessThanOrEqual(after)
})

test("nobody notices when telemetry doesn't arrive, and the next error brings it", async ({
  page,
}) => {
  const telemetry = "**/assets/telemetry-*.js"
  const problems: string[] = []
  page.on("pageerror", ({ message }) => problems.push(message))
  const missed = page.waitForEvent("requestfailed", (request) =>
    request.url().includes("/assets/telemetry-"),
  )
  await page.route(telemetry, (route) => route.abort())
  await page.goto("/")
  await missed
  await expect(
    page.getByRole("heading", { name: "أهلاً بك في بايزو" }),
  ).toBeVisible()
  await expect(page.getByRole("alert")).toBeHidden()
  expect(problems).toEqual([])

  await page.unroute(telemetry)
  await page.route("**/api/v1/me", (route) =>
    route.fulfill({ json: { phone: 944123456 } }),
  )
  // Another error can come first, and only here. To block the service worker, Playwright replaces the
  // browser's `register` with one that answers nothing, and workbox-window then reads `waiting` of
  // that nothing. A real browser gives a registration or an error.
  const recorded = recordedError(page, "/api/v1/me")
  await page.getByRole("link", { name: "ملفي" }).tap()
  expect(await recorded).toContain(ofType("ZodError"))
})

test("when a screen breaks, the error is recorded and the person can try again", async ({
  page,
}) => {
  // The welcome screen's own file, replaced with a screen that fails while it is being drawn.
  const screen = "**/assets/_signed-in-*.js"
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
  expect(await recorded).toMatch(/assets\/_signed-in-[^ ]+js:1:\d+/)
  expect(await recorded).not.toContain("944123456")

  await page.unroute(screen)
  await page.getByRole("button", { name: "حاول مرة أخرى" }).click()
  await expect(
    page.getByRole("heading", { name: "أهلاً بك في بايزو" }),
  ).toBeVisible()
})
