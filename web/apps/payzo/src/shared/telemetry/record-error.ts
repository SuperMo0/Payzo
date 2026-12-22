import { trace } from "@opentelemetry/api"
import { core } from "zod/mini"

/** The lines of a stack trace that name a place in the code. The others can repeat the message. */
const CODE_POSITION = /^\s*at .+:\d+:\d+\)?$|^[^\s@]*@\S+:\d+:\d+$/

/**
 * Sends an error to telemetry: what kind it is and where in the code it happened. Its message stays
 * on the phone, because it can hold personal data. `apiPath` is the API call that caused it.
 */
export function recordError(error: unknown, apiPath?: string) {
  console.error(error)

  const span = trace.getTracer("payzo-app").startSpan("error")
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
  span.end()
}
