import { type APIRequestContext, expect } from "@playwright/test"
import { test } from "../customer.ts"

type Span = {
  service: string
  name: string
  attributes: string
}

/** The spans of one trace, as the local trace viewer stored them. */
async function storedSpans(
  request: APIRequestContext,
  traceId: string,
): Promise<Span[]> {
  const response = await request.get(
    `${process.env.PAYZO_TRACES_URL}/api/datasources/proxy/uid/tempo/api/traces/${traceId}`,
    { headers: { accept: "application/json" } },
  )
  if (!response.ok()) return []
  const trace = (await response.json()) as {
    batches: {
      resource: {
        attributes: { key: string; value: { stringValue: string } }[]
      }
      scopeSpans: {
        spans: { name: string; attributes?: unknown }[]
      }[]
    }[]
  }
  return trace.batches.flatMap(({ resource, scopeSpans }) => {
    const service = resource.attributes.find((a) => a.key === "service.name")!
    return scopeSpans.flatMap(({ spans }) =>
      spans.map((span) => ({
        service: service.value.stringValue,
        name: span.name,
        attributes: JSON.stringify(span.attributes ?? []),
      })),
    )
  })
}

test("one trace shows a request from the app through the server to the database", async ({
  page,
  request,
}) => {
  test.slow() // the app sends its traces every five seconds, and the trace viewer needs a while too
  // Telemetry comes after the first screen. What a person does from then on is in one trace.
  const started = page.waitForRequest("**/telemetry/v1/traces")
  await page.goto("/")
  await started
  const sent = page.waitForRequest("**/api/v1/me")
  await page.getByRole("link", { name: "ملفي" }).tap()
  const { traceparent } = await (await sent).allHeaders()
  const traceId = traceparent!.split("-")[1]!

  await expect
    .poll(() => storedSpans(request, traceId), { timeout: 30_000 })
    .toEqual(
      expect.arrayContaining([
        expect.objectContaining({ service: "payzo-app", name: "GET" }),
        expect.objectContaining({
          service: "payzo-server",
          name: "GET /api/v1/me",
        }),
        expect.objectContaining({
          service: "payzo-server",
          attributes: expect.stringContaining("postgresql"),
        }),
      ]),
    )
})

test("the first requests, which come before telemetry, still have the server's own trace", async ({
  page,
  request,
}) => {
  const first = page.waitForRequest("**/api/v1/session")
  await page.goto("/")
  expect(await (await first).allHeaders()).not.toHaveProperty("traceparent")

  // The answer to such a request names its trace when it is a refusal, as for somebody not signed in.
  const answer = await request.get("/api/v1/me")
  expect(answer.status()).toBe(401)
  const { traceId } = (await answer.json()) as { traceId: string }

  await expect
    .poll(() => storedSpans(request, traceId.split("-")[1]!), {
      timeout: 30_000,
    })
    .toContainEqual(
      expect.objectContaining({
        service: "payzo-server",
        name: "GET /api/v1/me",
      }),
    )
})
