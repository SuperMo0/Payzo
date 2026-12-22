import { onlineManager } from "@tanstack/react-query"
import type { ZodMiniType } from "zod/mini"
import { checkConnection } from "@/shared/connection/connection"
import { recordError } from "@/shared/telemetry/record-error"
import { ProblemDetails } from "./generated/model"

/** How long to wait for the whole answer. */
const TIMEOUT_MS = 10_000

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
 * the rest of the app can trust its shape. Only an answer without a body has no `schema`.
 */
export async function request<T>(
  url: string,
  { schema, ...init }: RequestInit & { schema?: ZodMiniType<T> },
): Promise<T> {
  const { status, ok, text } = await send(url, init)
  if (NO_SERVER.includes(status))
    throw new UnreachableError({ timedOut: false })

  const body = parseJson(text)
  if (!ok) throw new ServerError(status, ProblemDetails.safeParse(body).data)
  if (!schema) return body as T

  const checked = schema.safeParse(body)
  if (checked.success) return checked.data
  recordError(checked.error, url.split("?")[0])
  throw checked.error
}

async function send(url: string, { signal, ...init }: RequestInit) {
  const timeout = AbortSignal.timeout(TIMEOUT_MS)
  const headers = new Headers(init.headers)
  headers.set("Accept-Language", document.documentElement.lang)
  try {
    const response = await fetch(url, {
      ...init,
      headers,
      signal: signal ? AbortSignal.any([signal, timeout]) : timeout,
    })
    const { status, ok } = response
    const text = await response.text()
    onlineManager.setOnline(true)
    return { status, ok, text }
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
