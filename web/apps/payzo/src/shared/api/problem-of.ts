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

/** The server's name for what it refused, such as "wrong-code": the end of the problem's `type`. */
export const refusalOf = (error: unknown) =>
  error instanceof ServerError
    ? /^urn:payzo:problem:(.+)$/.exec(error.problem?.type ?? "")?.[1]
    : undefined
