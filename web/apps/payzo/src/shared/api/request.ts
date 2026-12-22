import { refusalOf } from "./problem-of"
import { type RequestOptions, send, ServerError } from "./send"
import { lock, noteUse, sessionWasRefused } from "./session"

/** What a failed call throws; the generated hooks use it as their error type. */
export type ErrorType<_Problem> = Error

/**
 * Every call that the generated client makes goes through here. The browser adds the cookie of whoever
 * is signed in, and the server can end that session at any time, such as from another phone. It also
 * refuses everything once nobody has used the app for five minutes.
 */
export async function request<T>(
  url: string,
  options: RequestOptions,
): Promise<T> {
  try {
    const answer = await send<T>(url, options)
    noteUse()
    return answer
  } catch (error) {
    if (error instanceof ServerError && error.status === 401)
      sessionWasRefused()
    if (refusalOf(error) === "looked") lock()
    throw error
  }
}
