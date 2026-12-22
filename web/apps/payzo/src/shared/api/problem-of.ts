import { UnreachableError } from "./request"

/** Which of the two problems `ErrorState` explains to the person. */
export const problemOf = (error: unknown) =>
  error instanceof UnreachableError ? "unreachable" : "failed"
