import { DocumentLoadInstrumentation } from "@opentelemetry/browser-instrumentation/experimental/document-load"
import { FetchInstrumentation } from "@opentelemetry/browser-instrumentation/experimental/fetch"
import { startTracesSdk } from "@opentelemetry/browser-sdk/traces"
import { core } from "zod/mini"

/*
 * Records page loads, API calls and errors. Each call carries its trace id to the server, so one trace
 * shows a tap all the way to the database.
 *
 * Only `startTelemetry` loads this file. The app sends no logs, so the SDK's part for them stays out.
 */

const { tracerProvider, propagator } = startTracesSdk({
  serviceName: "payzo-app",
  logLevel: "WARN",
  exportConfig: {
    url: new URL("/telemetry/v1/traces", window.location.origin).href,
  },
})

/**
 * A page load is recorded with its whole address, also after the app has changed that. What stands behind
 * a question mark there can be a secret, such as the code with which a bank sends somebody back.
 */
const [page] = performance.getEntriesByType("navigation")
const hasPlainAddress = !page?.name.includes("?")

for (const instrumentation of [
  ...(hasPlainAddress ? [new DocumentLoadInstrumentation()] : []),
  new FetchInstrumentation({
    ignoreUrls: [
      new URL("/", window.location.origin).href, // only checks the connection: see shared/connection
      /\/api\/v1\/arrivals/, // every few seconds, and the server counts them
    ],
  }),
])
  instrumentation.enable({ tracerProvider, propagator })

/** The lines of a stack trace that name a place in the code. The others can repeat the message. */
const CODE_POSITION = /^\s*at .+:\d+:\d+\)?$|^[^\s@]*@\S+:\d+:\d+$/

export type RecordedError = {
  error: unknown
  /** In milliseconds. The error can be older than this file. */
  happenedAt: number
  /** The API call that caused it. */
  apiPath?: string
}

/** What kind of error it is, and when and where in the code it happened, but not its message. */
export function sendError({ error, happenedAt, apiPath }: RecordedError) {
  const span = tracerProvider!
    .getTracer("payzo-app")
    .startSpan("error", { startTime: happenedAt })
  const isZodError = error instanceof core.$ZodError
  span.setAttribute(
    "error.type",
    // The small edition calls its error `$ZodError`.
    isZodError
      ? "ZodError"
      : error instanceof Error
        ? error.name
        : typeof error,
  )
  if (error instanceof Error) {
    const positions = error.stack
      ?.split("\n")
      .filter((line) => CODE_POSITION.test(line))
    if (positions?.length)
      span.setAttribute("exception.stacktrace", positions.join("\n"))
  }
  if (isZodError) {
    const problems = error.issues.map(
      ({ path, code }) => `${path.join(".")}: ${code}`,
    )
    span.setAttribute("payzo.invalid_fields", problems)
  }
  if (apiPath) span.setAttribute("url.path", apiPath)
  span.end(happenedAt)
}
