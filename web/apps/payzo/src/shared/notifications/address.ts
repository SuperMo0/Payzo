/** The page of one payment: the only kind of address that Payzo sends with a notification (`PushContent.cs`). */
const PAYMENT = /^\/activity\/[\w-]+$/

/**
 * Where a tap on a notification leads. Whatever stands in the message, that is the page of a payment, at our own address.
 * Otherwise it is the list of them. The service worker asks this, and so does the app that hears from it.
 */
export function addressOf(sent: unknown, origin: string) {
  const url =
    typeof sent === "string" && URL.canParse(sent, origin)
      ? new URL(sent, origin)
      : undefined
  return url && (url.origin === origin || PAYMENT.test(url.pathname))
    ? url.pathname
    : "/activity"
}
