import { randomBytes, randomInt } from "node:crypto"
import { type APIRequestContext, expect, test } from "@playwright/test"
import { codeFor, PIN, signUpOnScreen } from "../customer.ts"
import { compose } from "../stack.ts"

// Everything the collector receives here must reach the store without the personal data in it.
// tests/Payzo.Server.Tests/PersonalDataTests.cs has every way to write a phone number.

const PERSONAL = /944.{0,3}123|94 412|٩٤٤|سارة|48151623|73917391|203\.0\.113/

const text = (stringValue: string) => ({ stringValue })
const attributes = [
  { key: "note", value: text("called +963 94 412 3456 today") },
  { key: "url.full", value: text("/people?phone=%2B963%20944%20123%20456") },
  { key: "arabic", value: text("رقم ٠٩٤٤١٢٣٤٥٦") },
  { key: "number", value: { intValue: "944123456" } },
  {
    key: "list",
    value: {
      arrayValue: { values: [text("944123456"), text("kept in list")] },
    },
  },
  { key: "customer.name", value: text("سارة") },
  { key: "bank_account", value: text("48151623") },
  { key: "SmsCode", value: { intValue: "48151623" } },
  { key: "pin", value: { intValue: "73917391" } },
  { key: "access_token", value: text("48151623") },
  { key: "phone", value: text("unknown 73917391") },
  { key: "client.address", value: text("203.0.113.7") },
  { key: "http.response.status_code", value: { intValue: "418" } },
]
const KEPT = ["called", "/people?phone", "رقم", "kept in list", "418"]

/** An id like the server's, only with digits alone, so that parts of it look like a phone number. */
function idLikeANumber() {
  const digits = (count: number) =>
    Array.from({ length: count }, () => randomInt(10)).join("")
  return `01${digits(6)}-9${digits(3)}-7${digits(3)}-9${digits(3)}-${digits(12)}`
}

const now = () => `${Date.now()}000000`
const resource = (name: string) => ({
  attributes: [{ key: "service.name", value: text(name) }],
})

/** Sends to the collector the way the server does: from inside the stack. */
function send(kind: "traces" | "logs" | "metrics", data: unknown) {
  const address = `http://collector:4318/v1/${kind}`
  const json = ["--header", "Content-Type: application/json"]
  const body = ["--post-data", JSON.stringify(data)]
  compose("exec", "-T", "web", "wget", "-qO-", ...json, ...body, address)
}

/** What a store of the local trace viewer returns, once it has something. */
async function stored(
  request: APIRequestContext,
  store: string,
  ...parts: string[]
) {
  let found = ""
  await expect(async () => {
    const address = `${process.env.PAYZO_TRACES_URL}/api/datasources/proxy/uid/${store}`
    const response = await request.get(address, {
      headers: { accept: "application/json" },
    })
    found = await response.text()
    for (const part of parts) expect(found).toContain(part)
  }).toPass({ timeout: 30_000 })
  return found
}

function expectOnlyPersonalDataGone(found: string) {
  for (const kept of KEPT) expect(found).toContain(kept)
  expect(found).not.toMatch(PERSONAL)
}

test("a trace is stored without personal data", async ({ request }) => {
  const traceId = randomBytes(16).toString("hex")
  const ids = {
    name: "01a2b3c4-9876-7654-9876-543210987651",
    message: "01a2b3c4-9876-7654-9876-543210987652",
    span: "01a2b3c4-9876-7654-9876-543210987653",
    event: "01a2b3c4-9876-7654-9876-543210987654",
  }
  const span = {
    traceId,
    spanId: randomBytes(8).toString("hex"),
    name: `GET /people/0944123456/payments/${ids.name}`,
    status: { code: 2, message: `no customer 963944123456 (${ids.message})` },
    kind: 1,
    startTimeUnixNano: now(),
    endTimeUnixNano: now(),
    attributes: [...attributes, { key: "customer.id", value: text(ids.span) }],
    events: [
      {
        name: "exception",
        timeUnixNano: now(),
        attributes: [
          ...attributes,
          { key: "customer.id", value: text(ids.event) },
        ],
      },
    ],
  }
  const spanId = randomBytes(8).toString("hex")
  const withoutEvents = { ...span, spanId, events: [] }
  send("traces", {
    resourceSpans: [
      {
        resource: resource("test"),
        scopeSpans: [{ spans: [span, withoutEvents] }],
      },
    ],
  })

  const found = await stored(request, `tempo/api/traces/${traceId}`, "GET /peo")
  expectOnlyPersonalDataGone(found)
  expect(found).toContain("GET /people/****/payments")
  expect(found).toContain("no customer ****")
  for (const id of Object.values(ids)) expect(found).toContain(id)
})

/** Sends one line of a log, and returns it as it was stored, once its beginning is there. */
async function storedLog(
  request: APIRequestContext,
  beginning: string,
  rest: string,
  attributes: { key: string; value: unknown }[],
) {
  const service = `test-${randomBytes(8).toString("hex")}`
  const logRecord = {
    timeUnixNano: now(),
    severityNumber: 9,
    body: text(beginning + rest),
    attributes,
  }
  send("logs", {
    resourceLogs: [
      {
        resource: resource(service),
        scopeLogs: [{ logRecords: [logRecord] }],
      },
    ],
  })

  const query = encodeURIComponent(`{service_name="${service}"}`)
  const address = `loki/loki/api/v1/query_range?query=${query}`
  return stored(request, address, beginning)
}

test("a log is stored without personal data", async ({ request }) => {
  expectOnlyPersonalDataGone(
    await storedLog(request, "Sent a code to", " 0944123456", attributes),
  )
})

test("a log keeps thousands of ids whole, each with a phone number beside it", async ({
  request,
}) => {
  const ids = Array.from({ length: 2000 }, idLikeANumber)
  const customer = idLikeANumber()
  const found = await storedLog(
    request,
    "Seen: ",
    ids.map((id) => `${id} 0944123456;`).join(""),
    [{ key: "customer.id", value: text(customer) }],
  )

  // The collector also masks the space in front of a number.
  expect(ids.filter((id) => !found.includes(`${id}****;`))).toEqual([])
  expect(found).toContain(customer)
})

test("a metric is stored without personal data", async ({ request }) => {
  const name = `test_${randomBytes(8).toString("hex")}`
  const dataPoints = [{ timeUnixNano: now(), asInt: "1", attributes }]
  send("metrics", {
    resourceMetrics: [
      {
        resource: resource("test"),
        scopeMetrics: [{ metrics: [{ name, gauge: { dataPoints } }] }],
      },
    ],
  })

  const found = await stored(
    request,
    `prometheus/api/v1/query?query=${name}`,
    "http_response_status_code",
  )
  expectOnlyPersonalDataGone(found)
})

test("signing up leaves no personal data in the browser's console, an address, a log or a trace", async ({
  page,
  request,
}) => {
  const started = Date.now()
  const seen: string[] = []
  const traces = new Map<string, string>()
  const secrets: string[] = []
  page.on("console", (message) => seen.push(message.text()))
  page.on("request", (request) => {
    seen.push(request.url())
    if (request.url().endsWith("/telemetry/v1/traces"))
      seen.push(request.postData()!)
    const { traceparent } = request.headers()
    const { pathname } = new URL(request.url())
    if (traceparent)
      traces.set(traceparent.split("-")[1]!, `${request.method()} ${pathname}`)
  })
  page.on("response", async (response) => {
    if (!response.url().includes("/api/v1/sign-")) return
    // What somebody new can turn Face ID on with.
    if (response.url().endsWith("/sign-up"))
      secrets.push(((await response.json()) as { approval: string }).approval)
    for (const cookie of await response.headerValues("set-cookie")) {
      const [, value] = /^[^=]+=([^;]+)/.exec(cookie) ?? []
      if (value) secrets.push(value)
    }
  })

  const number = await signUpOnScreen(page)
  await page.reload()
  await page.getByRole("link", { name: "ملفي" }).tap()
  await expect(page.getByRole("img", { name: "رقم ينتهي" })).toBeVisible()
  const code = await codeFor(request, number)
  // The phone's own, twice, and those of the sign-in, of the session and of the approval.
  expect(secrets).toHaveLength(5)

  // All of it did leave something there, only without the personal data.
  const since = new Date(started).toISOString()
  seen.push(compose("logs", "--no-color", "--since", since))
  expect(seen.at(-1)).toContain("INSERT INTO accounts.customers")
  expect([...traces.values()]).toContain("POST /api/v1/sign-up")
  for (const [trace, name] of traces)
    seen.push(await stored(request, `tempo/api/traces/${trace}`, name))
  const logs = encodeURIComponent('{service_name=~".+"}')
  const loki = `loki/loki/api/v1/query_range?start=${started}000000&limit=5000&query=${logs}`
  const lastTrace = [...traces.keys()].at(-1)!
  const signUp = "INSERT INTO accounts.customers"
  seen.push(await stored(request, loki, lastTrace, signUp))

  const everything = seen.join("\n")
  for (const secret of secrets) expect(everything).not.toContain(secret)
  const spaced = number.split("").join("[\\s\\p{P}]*")
  expect(everything).not.toMatch(new RegExp(spaced, "u"))
  // Six digits also turn up by accident, inside a longer number or an id.
  for (const digits of [code, PIN])
    expect(everything).not.toMatch(new RegExp(`(?<!\\w)${digits}(?!\\w)`))
})
