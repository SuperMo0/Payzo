import { expect, test } from "@playwright/test"

// The rules the app gives the browser, so that a mistake in our code does as little harm as possible.

test("a script that somebody slips into the page doesn't run", async ({
  page,
}) => {
  await page.goto("/")

  await expect(
    page.addScriptTag({ content: "document.title = 'taken over'" }),
  ).rejects.toThrow("Content Security Policy")
  await expect(page).toHaveTitle("بايزو")
})

test("another site can't show the app inside its own page", async ({
  page,
  baseURL,
}) => {
  await page.setContent(`<iframe src="${baseURL}"></iframe>`)

  await expect
    .poll(() => page.frames()[1]?.url())
    .toBe("chrome-error://chromewebdata/")
})

test("the app may use the camera and passkeys, and nothing else on the phone", async ({
  page,
}) => {
  await page.goto("/")

  const allowed = await page.evaluate(
    `[
      "camera",
      "publickey-credentials-create",
      "publickey-credentials-get",
      "geolocation",
      "microphone",
      "payment",
      "usb",
    ].filter((feature) => document.featurePolicy.allowsFeature(feature))`,
  )

  expect(allowed).toEqual([
    "camera",
    "publickey-credentials-create",
    "publickey-credentials-get",
  ])
})

for (const [answer, path] of [
  ["the page", "/"],
  ["an answer of the API", "/api/v1/welcome"],
  ["a missing file", "/assets/missing.js"],
] as const) {
  test(`other sites can't load ${answer}, misread it or learn its address`, async ({
    request,
  }) => {
    const headers = (await request.get(path)).headers()

    expect(headers["cross-origin-resource-policy"]).toBe("same-origin")
    expect(headers["x-content-type-options"]).toBe("nosniff")
    expect(headers["referrer-policy"]).toBe("same-origin")
  })
}

test("once the app has its real address, the browser refuses to open it without HTTPS", async ({
  request,
}) => {
  const local = await request.get("/")
  expect(local.headers()["strict-transport-security"]).toBeUndefined()

  // In the cloud, the load balancer in front of the app handles HTTPS and says so with this header.
  const deployed = await request.get("/", {
    headers: { "x-forwarded-proto": "https" },
  })
  expect(deployed.headers()["strict-transport-security"]).toBe(
    "max-age=31536000; includeSubDomains",
  )
})

test("the app itself keeps to these rules", async ({ page }) => {
  await page.addInitScript({
    content: `
      globalThis.refused = []
      document.addEventListener("securitypolicyviolation", (event) =>
        refused.push(event.effectiveDirective + " " + event.blockedURI),
      )`,
  })

  await page.goto("/")

  await expect(page.getByRole("main")).toBeVisible()
  const refused = await page.evaluate<string[]>("refused")
  // Zod asks once whether it may turn text into code. The answer is no, and it works without.
  expect(refused.filter((rule) => rule !== "script-src eval")).toEqual([])
})

test("the browser keeps the app's memory apart from other sites", async ({
  page,
}) => {
  await page.goto("/")

  expect(await page.evaluate("crossOriginIsolated")).toBe(true)
})
