import { type RequestOptions, send, ServerError } from "./send"
import { accessToken } from "./session"

/** What a failed call throws; the generated hooks use it as their error type. */
export type ErrorType<_Problem> = Error

/** Every call that the generated client makes goes through here, in the name of whoever is signed in. */
export async function request<T>(
  url: string,
  options: RequestOptions,
): Promise<T> {
  const token = await accessToken()
  try {
    return await sendAs<T>(token, url, options)
  } catch (error) {
    // The server can end access before its time, such as when another tab signs out.
    const refused = error instanceof ServerError && error.status === 401
    if (!token || !refused) throw error
    const newToken = await accessToken(token)
    if (!newToken) throw error
    return sendAs<T>(newToken, url, options)
  }
}

function sendAs<T>(
  token: string | undefined,
  url: string,
  options: RequestOptions,
) {
  const headers = new Headers(options.headers)
  if (token) headers.set("Authorization", `Bearer ${token}`)
  return send<T>(url, { ...options, headers })
}
