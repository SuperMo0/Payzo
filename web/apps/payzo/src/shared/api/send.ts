import { onlineManager } from "@tanstack/react-query"
import * as z from "zod/mini"
import { checkConnection } from "@/shared/connection/connection"
import { recordError } from "@/shared/telemetry/record-error"
import { ProblemDetails } from "./generated/model"

/** How long to wait for the whole answer. */
const TIMEOUT_MS = 10_000

/** How the `type` of every problem begins that Payzo itself names. The server's half is in `Problems.cs`. */
export const PROBLEMS = "/problems/"

/** The gateway in front of the servers answers with these when no server does. */
const NO_SERVER = [502, 503, 504]

/** No answer: the phone is offline, the connection is too slow, or no server is running. */
export class UnreachableError extends Error {
  readonly timedOut: boolean

  constructor({ timedOut, cause }: { timedOut: boolean; cause?: unknown }) {
    super("Payzo can't be reached", { cause })
    this.name = "UnreachableError"
    this.timedOut = timedOut
  }
}

/** What some problems say besides: how often a wrong PIN can still be typed. */
const Problem = z.extend(ProblemDetails, { triesLeft: z.optional(z.int()) })
type Problem = z.infer<typeof Problem>

/** The server answered with an error. `problem` is its RFC 9457 description, when it sent one. */
export class ServerError extends Error {
  readonly status: number
  readonly problem: Problem | undefined
  /** How long to wait before the next try, when the server said so. */
  readonly retryAfterSeconds: number | undefined
  /** How often it is allowed, when a limit was reached: `q` in the header `RateLimit-Policy`. */
  readonly most: number | undefined

  constructor(status: number, problem: Problem | undefined, headers: Headers) {
    super(problem?.title ?? `The server answered ${status}`)
    this.name = "ServerError"
    this.status = status
    this.problem = problem
    this.retryAfterSeconds = Number(headers.get("Retry-After")) || undefined
    const policy = headers.get("RateLimit-Policy")
    this.most = Number(/;q=(\d+)/.exec(policy ?? "")?.[1]) || undefined
  }
}

/**
 * What to send, and `schema`, which the answer is checked against so the rest of the app can trust its
 * shape. Only an answer without a body has none.
 */
export type RequestOptions = RequestInit & { schema?: z.ZodMiniType }

/** Sends one request to the API and reads the answer. `T` is what its `schema` lets through. */
export async function send<T>(
  url: string,
  { schema, ...init }: RequestOptions,
): Promise<T> {
  const { status, ok, headers, text } = await exchange(url, init)
  const body = parseJson(text)
  if (!ok) {
    const problem = Problem.safeParse(body).data
    // Payzo itself says it with a name of its own, such as when Telegram is down.
    if (NO_SERVER.includes(status) && !problem?.type?.startsWith(PROBLEMS))
      throw new UnreachableError({ timedOut: false })
    throw new ServerError(status, problem, headers)
  }
  if (!schema) return undefined as T

  const checked = schema.safeParse(body)
  if (checked.success) return checked.data as T
  recordError(checked.error, url.split("?")[0])
  throw checked.error
}

async function exchange(url: string, { signal, ...init }: RequestInit) {
  const timeout = AbortSignal.timeout(TIMEOUT_MS)
  const sent = new Headers(init.headers)
  sent.set("Accept-Language", document.documentElement.lang)
  try {
    const response = await fetch(url, {
      ...init,
      headers: sent,
      signal: signal ? AbortSignal.any([signal, timeout]) : timeout,
    })
    const { status, ok, headers } = response
    const text = await response.text()
    onlineManager.setOnline(true)
    return { status, ok, headers, text }
  } catch (cause) {
    if (signal?.aborted) throw cause // the app itself no longer wants the answer
    if (!timeout.aborted) checkConnection()
    throw new UnreachableError({ timedOut: timeout.aborted, cause })
  }
}

function parseJson(text: string): unknown {
  try {
    return JSON.parse(text)
  } catch {
    return undefined
  }
}
