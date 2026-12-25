/*
 * Shows what Payzo sends to this phone, and leads to it. The message is the W3C's declarative push message, which `PushContent.cs`
 * writes: Safari shows it by itself, and every other browser wakes this up for it. Nothing in it is kept or recorded.
 */
import { addressOf } from "../shared/notifications/address"

declare const self: ServiceWorkerGlobalScope

type Message = {
  notification: NotificationOptions & { title: string; navigate: string }
}

self.addEventListener("push", (event) => {
  event.waitUntil(show(event.data).catch(showUnreadable))
})

/**
 * Fails for a message that isn't like this, such as one of a later Payzo. The browser itself judges most of it. Zod would do the same,
 * but it makes this file, which every phone fetches with each release, almost twice as large.
 */
async function show(data: PushMessageData | null) {
  const { notification } = data!.json() as Message
  const { title, body, lang, dir, tag, navigate } = notification
  if (typeof title !== "string" || !title) throw new Error("It has no title")
  // The address goes along, and is looked at when somebody taps it.
  await display(title, { body, lang, dir, tag, data: navigate })
}

/**
 * Browsers take the permission away from an app that is woken up and shows nothing. Nobody knows here which language the app is in, so
 * this says it in both.
 */
const showUnreadable = () =>
  display("بايزو · Payzo", {
    body: "هناك جديد يخص أموالك. افتح بايزو.\nSomething happened with your money. Open Payzo.",
  })

const display = (title: string, options: NotificationOptions) =>
  self.registration.showNotification(title, {
    ...options,
    icon: "/icon-192.png",
    badge: "/badge-96.png", // Android takes only its shape
  })

self.addEventListener("notificationclick", (event) => {
  event.notification.close()
  event.waitUntil(open(addressOf(event.notification.data, self.origin)))
})

/** In the window of the app that was used last, or in a new one. If the app is locked, its lock screen comes first. */
async function open(address: string) {
  const [last] = await self.clients.matchAll({ type: "window" })
  try {
    if (last) {
      await openIn(last, address)
      return
    }
  } catch {
    // Somebody has closed it in this moment.
  }
  await self.clients.openWindow(self.origin + address)
}

async function openIn(window: WindowClient, address: string) {
  await window.focus().catch(() => undefined) // some browsers bring it to the front by themselves
  if (!(await goesThere(window, address))) await window.navigate(address)
}

/** How long the app has for its answer. A page that slept in the background takes a while to wake up. */
const PATIENCE_MS = 3_000

/**
 * Asks the app to go there by itself, as after a tap on a link of its own, so that it needn't start again. It can't answer while it is
 * still starting, or if it is an older one, or if nobody is signed in: see `in-step.tsx`.
 */
const goesThere = (window: WindowClient, address: string) =>
  new Promise<boolean>((answer) => {
    const { port1, port2 } = new MessageChannel()
    port1.onmessage = () => {
      answer(true)
    }
    setTimeout(() => {
      answer(false)
    }, PATIENCE_MS)
    window.postMessage({ type: "OPEN", address }, [port2])
  })
