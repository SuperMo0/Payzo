import { recordError } from "@/shared/telemetry/record-error"
import { ServerError, UnreachableError } from "./send"

/** Which of the two problems `ErrorState` explains to the person. */
export const problemOf = (error: unknown) =>
  error instanceof UnreachableError ? "unreachable" : "failed"

/** The same, for something a person did that failed. It is also sent to telemetry. */
export function recordProblem(error: unknown) {
  recordError(error)
  return problemOf(error)
}

/** How the `type` of every problem begins that Payzo itself names. The server's half is in `Problems.cs`. */
const TYPES = "/problems/"

/** The server's name for what it refused, such as "wrong-code": the end of the problem's `type`. */
export function refusalOf(error: unknown) {
  const type = error instanceof ServerError ? error.problem?.type : undefined
  return type?.startsWith(TYPES) ? type.slice(TYPES.length) : undefined
}
