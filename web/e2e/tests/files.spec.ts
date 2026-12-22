import { expect, test } from "@playwright/test"

test("the app's files are kept for good, and its page is always asked for again", async ({
  request,
}) => {
  const page = await request.get("/")
  expect(page.headers()["cache-control"]).toBe("no-cache")

  const script = /\/assets\/[^"]+\.js/.exec(await page.text())![0]
  const file = await request.get(script)
  expect(file.status()).toBe(200)
  expect(file.headers()["content-type"]).toContain("text/javascript")
  expect(file.headers()["cache-control"]).toContain("immutable")
})

test("a file from an older version is missing, and nobody remembers that", async ({
  request,
}) => {
  const answer = await request.get("/assets/index-from-last-week.js")

  expect(answer.status()).toBe(404)
  expect(answer.headers()["cache-control"]).toBe("no-store")
})

test("the API's answers are never kept, because they can hold personal data", async ({
  request,
}) => {
  const answer = await request.get("/api/v1/welcome")

  expect(answer.status()).toBe(200)
  expect(answer.headers()["cache-control"]).toBe("no-store")
})
