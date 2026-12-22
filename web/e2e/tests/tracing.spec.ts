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
  const sent = page.waitForRequest("**/api/v1/welcome")
  await page.goto("/")
  const { traceparent } = await (await sent).allHeaders()
  const traceId = traceparent!.split("-")[1]!

  await expect
    .poll(() => storedSpans(request, traceId), { timeout: 30_000 })
    .toEqual(
      expect.arrayContaining([
        expect.objectContaining({ service: "payzo-app", name: "GET" }),
        expect.objectContaining({
          service: "payzo-server",
          name: "GET /api/v1/welcome",
        }),
        expect.objectContaining({
          service: "payzo-server",
          attributes: expect.stringContaining("postgresql"),
        }),
      ]),
    )
})
