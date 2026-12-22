import { randomBytes } from "node:crypto"
import { type APIRequestContext, expect, test } from "@playwright/test"

type Span = {
  service: string
  name: string
  attributes: string
  status: string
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
        spans: {
          name: string
          attributes?: unknown
          status?: { message?: string }
        }[]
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
        status: span.status?.message ?? "",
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

test("phone numbers are masked before a trace is stored", async ({
  request,
}) => {
  const traceId = randomBytes(16).toString("hex")
  const now = `${Date.now()}000000`
  const sent = await request.post("/telemetry/v1/traces", {
    data: {
      resourceSpans: [
        {
          resource: {
            attributes: [
              { key: "service.name", value: { stringValue: "payzo-app" } },
            ],
          },
          scopeSpans: [
            {
              spans: [
                {
                  traceId,
                  spanId: randomBytes(8).toString("hex"),
                  name: "GET /people/0944123456",
                  status: { code: 2, message: "no customer 963944123456" },
                  kind: 1,
                  startTimeUnixNano: now,
                  endTimeUnixNano: now,
                  attributes: [
                    {
                      key: "note",
                      value: { stringValue: "called +963 944 123 456 today" },
                    },
                    {
                      key: "url.full",
                      value: { stringValue: "/people?phone=0944123456" },
                    },
                  ],
                },
              ],
            },
          ],
        },
      ],
    },
  })
  expect(sent.ok()).toBe(true)

  await expect
    .poll(() => storedSpans(request, traceId), { timeout: 30_000 })
    .toHaveLength(1)
  const stored = JSON.stringify(await storedSpans(request, traceId))
  for (const kept of ["GET /people/", "no customer", "called", "?phone="]) {
    expect(stored).toContain(kept)
  }
  expect(stored).not.toMatch(/944.?123.?456/)
})
