/** The page of one payment: the only kind of address that Payzo sends with a notification (`PushContent.cs`). */
const PAYMENT = /^\/activity\/[\w-]+$/

/**
 * Where a tap on a notification leads. Whatever stands in the message, that is the page of a payment, at our own address.
 * Otherwise it is the list of them. The service worker asks this, and so does the app that hears from it.
 */
export function addressOf(sent: unknown, origin: string) {
  try {
    const url = new URL(String(sent), origin)
    if (url.origin === origin && PAYMENT.test(url.pathname)) return url.pathname
  } catch {
    // It is no address at all. `URL.canParse` would say so too, but older phones don't have it.
  }
  return "/activity"
}
