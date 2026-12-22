import type { ZodType } from "zod"
import { ProblemDetails } from "./generated/model"

/** How long to wait for an answer before treating the server as unreachable. */
const TIMEOUT_MS = 10_000

/** The server answered with an error. `problem` is its RFC 9457 description, when it sent one. */
export class ServerError extends Error {
  readonly status: number
  readonly problem: ProblemDetails | undefined

  constructor(status: number, problem: ProblemDetails | undefined) {
    super(problem?.title ?? `The server answered ${status}`)
    this.name = "ServerError"
    this.status = status
    this.problem = problem
  }
}

/** What a failed call throws; the generated hooks use it as their error type. */
export type ErrorType<_Problem> = Error

/**
 * Every call to the API goes through here. The answer is checked against the API's description, so
 * the rest of the app can trust its shape.
 */
export async function request<T>(
  url: string,
  { schema, signal, ...init }: RequestInit & { schema?: ZodType<T> },
): Promise<T> {
  const timeout = AbortSignal.timeout(TIMEOUT_MS)
  const response = await fetch(url, {
    ...init,
    signal: signal ? AbortSignal.any([signal, timeout]) : timeout,
  })
  const body: unknown = await response.json().catch(() => undefined)
  if (!response.ok) {
    throw new ServerError(response.status, ProblemDetails.safeParse(body).data)
  }
  return schema ? schema.parse(body) : (body as T)
}
