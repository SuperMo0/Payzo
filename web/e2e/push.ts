import { createECDH, randomBytes } from "node:crypto"
import { type CDPSession, expect, type Page } from "@playwright/test"
import { test as base } from "./customer.ts"
import { idOf } from "./payments.ts"

/** What people choose in the settings of their phone, or in the browser's own question. "prompt" is neither yet. */
type Permission = "prompt" | "granted" | "denied"

/** Where a browser gets its notifications, as its `PushSubscription.toJSON()` says it. */
type Subscription = {
  endpoint: string
  expirationTime: null
  keys: { p256dh: string; auth: string }
}

/** A notification as the browser shows it. */
type Shown = {
  title: string
  body: string
  lang: string
  dir: string
  tag: string
  icon: string
  badge: string
}

/**
 * Such an address as Google gives a browser, with keys that are real. Nobody is there: in the stack of the tests, what would go to
 * a phone goes to the inbox.
 */
function newSubscription(): Subscription {
  return {
    endpoint: `https://fcm.googleapis.com/fcm/send/${randomBytes(20).toString("hex")}`,
    expirationTime: null,
    keys: {
      p256dh: newKey(),
      auth: randomBytes(16).toString("base64url"),
    },
  }
}

/** What the server sends: `PushContent.cs` writes it, and NotificationTests.cs reads it there. */
export const message = (navigate: string, change: object = {}) => ({
  web_push: 8030,
  notification: {
    title: "أموال تجريبية: وصلتك 1,500 ليرة",
    body: "من لمى حداد. المال في حسابك.",
    lang: "ar",
    dir: "rtl",
    tag: `payment-${idOf(0)}`,
    navigate,
    ...change,
  },
})

/** The public half of a key like Payzo's, or like a browser's. */
export const newKey = () => createECDH("prime256v1").generateKeys("base64url")

/**
 * The browser of a phone, as far as notifications go. Most of it is Chromium itself: whether they are allowed, the service worker,
 * what arrives there and what it shows. Two things no test can have:
 *
 * - a person who answers the browser's question. So `answer` does, and `asked` says how often it came up, and whether after a tap;
 * - an address for notifications, which only Google gives. So this makes one, by the rules of the W3C's Push API: only if they are
 *   allowed, one at a time, and only for the key that it was made with.
 */
export class PhoneBrowser {
  /** Each time the browser would have asked the person. */
  readonly asked: ("after a tap" | "by itself")[] = []
  subscription: Subscription | undefined
  /** While this is set, ending a subscription never comes to an end. */
  neverEnds = false
  /** Google's service can't be reached. */
  isServiceDown = false

  /** What the subscription was made with. */
  key: string | undefined
  private readonly answers: ((permission: Permission) => void)[] = []
  private readonly page: Page
  private readonly session: CDPSession
  private browser: CDPSession | undefined
  /** What the browser calls the service worker of the app, once that can take messages. */
  private registrationId: string | undefined
  /** Whose notifications these are. A permission belongs to an address. */
  private readonly origin: string

  private constructor(page: Page, session: CDPSession, origin: string) {
    this.page = page
    this.session = session
    this.origin = origin
  }

  static async of(page: Page, origin: string) {
    const context = page.context()
    const session = await context.newCDPSession(page)
    const it = new PhoneBrowser(page, session, origin)
    // Only once it is active: until then the browser throws a message away.
    session.on("ServiceWorker.workerVersionUpdated", ({ versions }) => {
      for (const { scriptURL, status, registrationId } of versions)
        if (scriptURL === `${origin}/sw.js` && status === "activated")
          it.registrationId = registrationId
    })
    await session.send("ServiceWorker.enable")
    await context.exposeBinding(
      "personAnswers",
      async (_, wasTapped: boolean) => {
        it.asked.push(wasTapped ? "after a tap" : "by itself")
        const permission = await new Promise<Permission>((answer) =>
          it.answers.push(answer),
        )
        await it.set(permission)
      },
    )
    await context.exposeBinding("pushService", (_, what: string, key: string) =>
      it.serve(what, key),
    )
    await context.addInitScript(playBrowser)
    return it
  }

  /** What the person says to the browser's question. "prompt" stands for closing it, or for letting it time out. */
  async answer(permission: Permission) {
    await expect.poll(() => this.answers.length).toBe(1)
    this.answers.pop()!(permission)
  }

  /** Somebody changes it in the settings of their phone. */
  async set(permission: Permission) {
    // Chromium takes it back as soon as this session ends, so there is one for the whole test.
    this.browser ??= await this.page.context().browser()!.newBrowserCDPSession()
    const { targetInfo } = await this.session.send("Target.getTargetInfo")
    await this.browser.send("Browser.setPermission", {
      origin: this.origin,
      browserContextId: targetInfo.browserContextId,
      permission: { name: "notifications" },
      setting: permission,
    })
    // Then a browser forgets where they went.
    if (permission !== "granted") this.subscription = undefined
  }

  /** The browser gets its notifications at another address from now on, as it may at any time. */
  move() {
    this.subscription = newSubscription()
  }

  /** What `pushManager` does. */
  private serve(what: string, key: string) {
    switch (what) {
      case "subscribe":
        if (this.isServiceDown) return { error: "AbortError" }
        if (this.subscription && this.key !== key)
          return { error: "InvalidStateError" }
        this.key = key
        this.subscription ??= newSubscription()
        return this.subscription
      case "end":
        this.subscription = undefined
        return this.neverEnds ? new Promise(() => undefined) : null
      default:
        return this.subscription ?? null
    }
  }

  /**
   * A message arrives from Google, and the browser wakes the service worker up for it. Waits until that has shown something, as it has to
   * each time. Whoever asks a fresh Chromium what is shown before that makes it throw its first notification away.
   */
  async deliver(message: unknown) {
    const before = await this.countShown()
    await this.bring(message)
    await this.hasShown(before + 1)
  }

  /** How many it has shown since the test first asked. */
  async countShown() {
    await expect.poll(() => this.registrationId).toBeDefined()
    return this.worker.evaluate(countShown)
  }

  /** Waits until it has shown so many since then. */
  hasShown = (times: number) =>
    expect
      .poll(() => this.worker.evaluate(countShown), "notifications shown")
      .toBe(times)

  /** The service worker of the app. */
  get worker() {
    return this.page.context().serviceWorkers()[0]!
  }

  /** A message arrives, and nobody says yet what the service worker does with it. While the app is in front, it may show nothing. */
  async bring(message: unknown) {
    await expect.poll(() => this.registrationId).toBeDefined()
    await this.session.send("ServiceWorker.deliverPushMessage", {
      origin: this.origin,
      registrationId: this.registrationId!,
      data: typeof message === "string" ? message : JSON.stringify(message),
    })
  }

  /** What stands on the screen of the phone now. */
  shown = () =>
    this.page.evaluate(async () => {
      const registration = await navigator.serviceWorker.ready
      return (await registration.getNotifications()).map((it) => {
        const { title, body, lang, dir, tag, icon } = it
        const { badge } = it as unknown as { badge: string }
        return { title, body, lang, dir, tag, icon, badge } satisfies Shown
      })
    })

  /**
   * Somebody taps the only notification. The browser tells the service worker so, and lets it open one window or bring one to the
   * front. It allows that only after a real finger, so here it is written down instead.
   */
  async tapNotification() {
    return this.worker.evaluate(async () => {
      const did = { opened: [] as string[], broughtToFront: 0 }
      const scope = globalThis as unknown as {
        registration: ServiceWorkerRegistration
        clients: { openWindow: (address: string) => Promise<null> }
        WindowClient: { prototype: { focus: () => Promise<unknown> } }
        NotificationEvent: new (type: string, init: object) => Event
      }
      scope.clients.openWindow = (address) => {
        did.opened.push(address)
        return Promise.resolve(null)
      }
      scope.WindowClient.prototype.focus = function () {
        did.broughtToFront++
        return Promise.resolve(this)
      }
      const [notification] = await scope.registration.getNotifications()
      const event = new scope.NotificationEvent("notificationclick", {
        notification,
      })
      const work: unknown[] = []
      Object.defineProperty(event, "waitUntil", {
        value: (until: unknown) => work.push(until),
      })
      dispatchEvent(event)
      await Promise.all(work)
      return did
    })
  }
}

/** Runs in the service worker: how many notifications it has shown since somebody asked first. */
function countShown() {
  const scope = globalThis as unknown as {
    registration: ServiceWorkerRegistration
    shown?: number
  }
  if (scope.shown === undefined) {
    scope.shown = 0
    const { registration } = scope
    const show = registration.showNotification.bind(registration)
    registration.showNotification = async (...all) => {
      await show(...all)
      scope.shown!++
    }
  }
  return scope.shown
}

/** Runs in every page before the app does. */
function playBrowser() {
  const { personAnswers, pushService } = window as unknown as {
    personAnswers: (wasTapped: boolean) => Promise<void>
    pushService: (
      what: string,
      key?: string,
    ) => Promise<(Subscription & { error?: string }) | null>
  }
  if (!("PushManager" in window)) return

  Notification.requestPermission = async () => {
    if (Notification.permission === "default")
      await personAnswers(navigator.userActivation.isActive)
    return Notification.permission
  }

  const asBrowsersGiveIt = (it: Subscription) =>
    ({
      endpoint: it.endpoint,
      expirationTime: null,
      toJSON: () => it,
      unsubscribe: async () => {
        await pushService("end")
        return true
      },
    }) as unknown as PushSubscription
  PushManager.prototype.getSubscription = async () => {
    const found = await pushService("find")
    return found && asBrowsersGiveIt(found)
  }
  PushManager.prototype.subscribe = async (options) => {
    if (Notification.permission !== "granted")
      throw new DOMException("Not allowed", "NotAllowedError")
    if (!options?.userVisibleOnly)
      throw new DOMException("Not visible", "NotAllowedError")
    const made = (await pushService(
      "subscribe",
      options.applicationServerKey as string,
    ))!
    if (made.error) throw new DOMException(made.error, made.error)
    return asBrowsersGiveIt(made)
  }
}

/** Tests with a new customer, on a phone whose browser hasn't asked about notifications yet. */
export const test = base.extend<{ phone: PhoneBrowser }>({
  phone: async ({ page, baseURL }, use) => {
    const phone = await PhoneBrowser.of(page, new URL(baseURL!).origin)
    await phone.set("prompt")
    await use(phone)
  },
})

/** What the server knows about this phone and this person. */
export async function onServer(page: Page) {
  const answer = await page.request.get("/api/v1/notifications")
  await expect(answer).toBeOK()
  return (await answer.json()) as {
    moneyReceived: boolean
    moneyReturned: boolean
    isOnHere: boolean
    pushKey: string
    language: "ar" | "en"
    email: { address: string; getsReceipts: boolean } | null
    newEmail: { address: string } | null
  }
}
