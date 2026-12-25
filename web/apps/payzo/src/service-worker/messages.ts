/*
 * Shows what Payzo sends to this phone, and leads to it. The message is the W3C's declarative push message, which `PushContent.cs`
 * writes: Safari shows it by itself, and every other browser wakes this up for it. Nothing in it is kept or recorded.
 */
import { addressOf } from "../shared/notifications/address"

declare const self: ServiceWorkerGlobalScope

type Notification = NotificationOptions & { title: string; navigate: string }

self.addEventListener("push", (event) => {
  event.waitUntil(tell(event.data).catch(showUnreadable))
})

/** Fails for a message that isn't like this, such as one of a later Payzo. */
async function tell(data: PushMessageData | null) {
  const { notification } = data!.json() as { notification: Notification }
  if (!(await isSaidByApp(notification))) await show(notification)
}

/**
 * The browser itself judges most of a message. Zod would do the same, but it makes this file, which every phone fetches with each release,
 * almost twice as large.
 */
async function show({ title, body, lang, dir, tag, navigate }: Notification) {
  if (typeof title !== "string" || !title) throw new Error("It has no title")
  // The address goes along, and is looked at when somebody taps it.
  await display(title, { body, lang, dir, tag, data: navigate })
}

/**
 * Whether the app is in front, and has promised to say it itself. Browsers want to see a notification for each message, and count it
 * against us if there is none. Only Chromium, which alone has `userAgentData`, lets it be while a window of ours can be seen (ADR 0011).
 */
async function isSaidByApp(notification: Notification) {
  if (!("userAgentData" in navigator)) return false
  const windows = await self.clients.matchAll({ type: "window" })
  const inFront = windows.find((it) => it.visibilityState === "visible")
  if (!inFront) return false
  const { navigate: address } = notification
  return (await ask(inFront, { type: "SAY", address, notification })) === true
}

/** The app has promised that, and couldn't: it was locked, or somebody has left it, before it had its turn. */
self.addEventListener("message", (event) => {
  const { type, notification } = event.data as {
    type: string
    notification: Notification
  }
  if (type === "SHOW") event.waitUntil(show(notification))
})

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

/** The app goes there by itself, as after a tap on a link of its own, so that it needn't start again. */
async function openIn(window: WindowClient, address: string) {
  await window.focus().catch(() => undefined) // some browsers bring it to the front by themselves
  const answer = await ask(window, { type: "OPEN", address })
  if (answer === undefined) await window.navigate(address)
}

/** How long the app has for its answer. A page that slept in the background takes a while to wake up. */
const PATIENCE_MS = 3_000

/**
 * What the app answers, if it does. It can't while it is still starting, or if it is an older one, or if nobody is signed in: see
 * `in-step.tsx`.
 */
const ask = (window: WindowClient, question: object) =>
  new Promise<unknown>((answer) => {
    const { port1, port2 } = new MessageChannel()
    port1.onmessage = ({ data }) => {
      answer(data)
    }
    setTimeout(() => {
      answer(undefined)
    }, PATIENCE_MS)
    window.postMessage(question, [port2])
  })
