import { type RequestOptions, send, ServerError } from "./send"
import { sessionWasRefused } from "./session"

/** What a failed call throws; the generated hooks use it as their error type. */
export type ErrorType<_Problem> = Error

/**
 * Every call that the generated client makes goes through here. The browser adds the cookie of whoever
 * is signed in, and the server can end that session at any time, such as from another phone.
 */
export async function request<T>(
  url: string,
  options: RequestOptions,
): Promise<T> {
  try {
    return await send<T>(url, options)
  } catch (error) {
    if (error instanceof ServerError && error.status === 401)
      sessionWasRefused()
    throw error
  }
}
