import { expect, type Locator, type Page, type Route } from "@playwright/test"
import type {
  MoneyBackResponse,
  PaymentDetails,
} from "../../apps/payzo/src/shared/api/generated/model"
import {
  expectAccessible,
  expectFits,
  expectOneSignal,
  LOOKS,
} from "../accessibility.ts"
import { ARRIVALS, refuse, signUp, tapPin } from "../customer.ts"
import {
  balanceOf,
  button,
  payQuietly,
  somebodyElse,
  test,
  title,
  withBank,
} from "../paying.ts"
import {
  ago,
  type Change,
  goesBack,
  idOf,
  intentOf,
  LONG_NAME,
  messagesOn,
  noteMessages,
  payment,
  withAccounts,
  withArrivals,
  withPayments,
  written,
} from "../payments.ts"

// What an open app does when money arrives: on Home it lands in the list, and on every other screen there is a small message.
// arrivals-push.spec.ts has what happens when a notification comes at the same time.

const YAZAN = "يزن خوري"
const HOME_ASKS_MS = 5_000
const OTHERS_ASK_MS = 15_000

/** The small message at the top. It has a name only once it has something to say. */
const message = (page: Page) =>
  page.getByRole("region", { name: "الإشعارات" }).getByRole("dialog")
const main = (page: Page) => page.getByRole("main")
const rows = (page: Page) => main(page).getByRole("listitem")
const amounts = (page: Page) => page.locator("[data-slot=amount]")
const amountIn = (part: Locator) => part.locator("[data-slot=amount]")
const backLink = (page: Page) => page.locator("header").getByRole("link")

/**
 * Somebody has the app open on this screen, and `before` is what came earlier. The server's answers are played, so the test says what
 * arrives and when, and moves the time with `ask`.
 */
async function open(page: Page, address: string, ...before: Change[]) {
  const ready = await prepare(page, ...before)
  await page.goto(address)
  await expect(title(page)).toBeVisible()
  await expect.poll(() => ready.asked.times).toBe(1)
  return ready
}

/** The same, before the app is open. */
async function prepare(page: Page, ...before: Change[]) {
  await signUp(page)
  await page.clock.install()
  const payments = await withPayments(page, ...before)
  const parts: MoneyBackResponse[] = []
  const asked = await withArrivals(page, payments, parts)
  return {
    asked,
    payments,
    /** Money of a payment that was completed goes back. The app doesn't know that yet either. */
    goesBack: (one: PaymentDetails, amount: number) =>
      goesBack(one, amount, parts),
    /** Money comes. The app doesn't know that yet. */
    arrive: (change: Change = {}) => {
      const now = new Date().toISOString()
      const place = payments.length
      payments.unshift(
        payment(place, {
          ...{ direction: "in", person: YAZAN, amount: 75_000 },
          ...{ at: now, changedAt: now },
          ...change,
        }),
      )
      return payments[0]!
    },
    /** So much time goes by that the app asks once more. */
    ask: async (after = OTHERS_ASK_MS) => {
      const { times } = asked
      await page.clock.fastForward(after)
      await expect.poll(() => asked.times).toBeGreaterThan(times)
      await settle(page)
    },
  }
}

/** Somebody looks at the app again, so it asks at once. */
const lookAgain = (page: Page) =>
  page.evaluate(() => window.dispatchEvent(new Event("visibilitychange")))

/** What whoever listens hears about this person's payment. */
const heard = (page: Page, person = YAZAN) =>
  page.getByRole("status").filter({ hasText: person })

/** The app has done what it does about an answer that has just come. */
const settle = (page: Page) =>
  page.evaluate(async () => {
    for (let i = 0; i < 3; i++)
      await new Promise((resolve) => requestAnimationFrame(resolve))
  })

/** From now on, notes on which parts of a page something has moved, by their name. */
const noteMovements = (page: Page) =>
  page.addInitScript(() => {
    const moved: string[] = []
    Object.assign(window, { moved })
    // eslint-disable-next-line @typescript-eslint/unbound-method -- it is called with its element below
    const { animate } = Element.prototype
    Element.prototype.animate = function (this: Element, ...how) {
      moved.push(this.getAttribute("data-part") ?? this.tagName)
      return animate.apply(this, how)
    }
  })
const moved = (page: Page) =>
  page.evaluate(() => (window as unknown as { moved: string[] }).moved)

test("money that arrives shows at the top of any screen, and a tap opens its page", async ({
  page,
}) => {
  const { arrive, ask } = await open(page, "/me", {})
  const { id } = arrive({ note: "حصتي من العشاء" })
  await ask()

  await expect(message(page)).toHaveAccessibleName(YAZAN)
  await expect(message(page)).toContainText("وصلتك")
  await expect(message(page)).toContainText("+750 ل.س")
  await expect(message(page)).toContainText("أموال تجريبية")
  // Whoever wrote the note could speak in our name here, and nobody has to know about the bank.
  await expect(message(page)).not.toContainText("حصتي")
  await expect(message(page)).not.toContainText("بنك")
  await expect(page).toHaveURL("/me")
  // Whoever listens hears one sentence, and not the parts of the message with its button.
  await expect(page.getByRole("status").filter({ hasText: YAZAN })).toHaveText(
    /^وصلتك \D*750\D* ليرة من يزن خوري\.$/,
  )

  await message(page).tap()

  await expect(page).toHaveURL(`/activity/${id}`)
  await expect(title(page)).toHaveText(new RegExp(`^وصلتك من\\s*${YAZAN}$`))
  await expect(main(page)).toBeFocused()
  await expect(message(page)).toHaveCount(0)
  for (const said of [
    "+750",
    "بنك الياسمين التجريبي",
    "4417",
    "حصتي من العشاء",
  ])
    await expect(main(page)).toContainText(said)
  await expect(page.locator("[data-slot=payment-number]")).toHaveText(
    "0193 8F00 0000 7000 8000 0000 0000 0002",
  )
  await ask()
  await expect(message(page)).toHaveCount(0) // once is enough
})

test("the small message stays six seconds, and longer while somebody is on it with the keyboard", async ({
  page,
}) => {
  const { arrive, ask } = await open(page, "/me")
  arrive()
  await ask()
  await expect(message(page)).toBeVisible()
  await page.clock.fastForward(5_000)
  await expect(message(page)).toBeVisible()
  await page.clock.fastForward(1_500)
  await expect(message(page)).toHaveCount(0)

  const { id } = arrive()
  await ask()
  await expect(message(page)).toBeVisible()
  await page.keyboard.press("F6") // leads there from anywhere
  await page.keyboard.press("Tab")
  await page.keyboard.press("Tab")
  await expect(message(page).getByRole("link", { name: YAZAN })).toBeFocused()
  await page.clock.fastForward(10_000)
  await expect(message(page)).toBeVisible()
  await page.keyboard.press("Enter")
  await expect(page).toHaveURL(`/activity/${id}`)
  await expect(message(page)).toHaveCount(0)
})

/** A finger goes up from the middle of something, as far as this. */
async function swipeUp(page: Page, target: Locator, by: number) {
  await target.tap({ trial: true }) // it takes a finger by now
  const chrome = await page.context().newCDPSession(page)
  const { x, y, width, height } = (await target.boundingBox())!
  const at = (up: number) => [{ x: x + width / 2, y: y + height / 2 - up }]
  const touch = (
    type: "touchStart" | "touchMove" | "touchEnd",
    touchPoints: { x: number; y: number }[],
  ) => chrome.send("Input.dispatchTouchEvent", { type, touchPoints })
  await touch("touchStart", at(0))
  for (let up = 4; up <= by; up += 4) await touch("touchMove", at(up))
  await touch("touchEnd", [])
}

test("a swipe up, the button or Escape puts the small message away, and nothing opens", async ({
  page,
}) => {
  const { arrive, ask } = await open(page, "/me")
  const escape = async () => {
    await message(page).focus()
    await page.keyboard.press("Escape")
  }
  for (const putAway of [
    () => swipeUp(page, message(page), 60),
    () => message(page).getByRole("button", { name: "إغلاق" }).tap(),
    escape,
  ]) {
    arrive()
    await ask()
    await expect(message(page)).toBeVisible()

    await putAway()

    await expect(message(page)).toHaveCount(0)
    await expect(page).toHaveURL("/me")
    // Whoever uses the keyboard goes on from the content, and not from the top of the page.
    if (putAway === escape) await expect(main(page)).toBeFocused()
  }
})

test("a finger that is on its way to the button below the message gets there, while that comes and while it goes", async ({
  page,
}) => {
  const { arrive, ask } = await open(page, "/me/notifications")
  const { x, y, width, height } = (await backLink(page).boundingBox())!
  /** Stops the time in which it takes no finger, so that the test isn't in a hurry. */
  await page.evaluate(() => {
    const noted: string[] = []
    Object.assign(window, { noted })
    new MutationObserver(() => {
      const shown = document.querySelector("[data-slot=message]")
      if (!shown) return
      for (const one of shown.getAnimations())
        if (one instanceof CSSAnimation) one.pause()
      if (shown.hasAttribute("data-ending-style"))
        noted.push(getComputedStyle(shown).pointerEvents)
    }).observe(document, { subtree: true, childList: true, attributes: true })
  })
  arrive()
  await ask()
  await expect(message(page)).toBeVisible()

  await page.touchscreen.tap(x + width / 2, y + height / 2)

  await expect(page).toHaveURL("/me")
  // A little later it takes a finger, and while it goes away it doesn't.
  await expect(message(page)).toBeVisible()
  await page.locator("[data-slot=message]").evaluate((shown) => {
    for (const one of shown.getAnimations()) one.finish()
  })
  await message(page).getByRole("button", { name: "إغلاق" }).tap()
  await expect(message(page)).toHaveCount(0)
  const noted = await page.evaluate(
    () => (window as unknown as { noted: string[] }).noted,
  )
  expect(new Set(noted)).toEqual(new Set(["none"]))
})

test("in English a name stays on one line, and the page says whose money it is", async ({
  page,
}) => {
  await page.addInitScript(() => {
    localStorage.setItem("payzo.preferences", '{"language":"en"}')
  })
  await page.setViewportSize({ width: 390, height: 844 })
  const { arrive, ask } = await open(page, "/activity")
  const shown = page.locator("[data-slot=message]")
  arrive({ state: "settled", person: "سلمى قباني", amount: 1_250_050 })
  await ask()
  await expect(shown).toContainText("On its way to you")
  await expect(heard(page, "سلمى قباني")).toHaveText(
    /^\D*12,500\.50\D* lira is on its way to you from سلمى قباني\. Your bank is adding it now\.$/,
  )
  expect(
    await shown
      .getByRole("heading")
      .locator("bdi")
      .evaluate((name) => name.getClientRects().length),
  ).toBe(1)

  arrive()
  await ask()
  await shown.tap()
  await expect(title(page)).toHaveText(/^Money from\s*يزن خوري$/)
})

test("what was there before is no news, also when it only comes into view later", async ({
  page,
}) => {
  await noteMessages(page)
  const before = (minutes: number): Change => ({
    ...{ direction: "in", person: "هدى سلوم" },
    ...{ at: ago(minutes), changedAt: ago(minutes) },
  })
  // The app hears only of the last five, and there are seven.
  const { arrive, ask, payments } = await open(
    page,
    "/activity",
    ...[10, 20, 30, 40, 50, 60, 70].map(before),
  )
  await ask()
  await expect(message(page)).toHaveCount(0)

  // Nobody is sure about two of them any more. So two that are older take their places in the answer.
  payments[0]!.state = "checking"
  payments[1]!.state = "checking"
  await ask()
  await expect(message(page)).toHaveCount(0)

  arrive()
  await ask()
  await expect(message(page)).toHaveAccessibleName(YAZAN)
  await expect(message(page)).not.toContainText("أخرى")
  expect((await messagesOn(page)).join()).not.toContain("هدى سلوم")
})

test("money on its way, and the same money once it is there, are two pieces of news and never three", async ({
  page,
}) => {
  const { arrive, ask } = await open(page, "/me")
  const one = arrive({ state: "settled" })
  const becomes = async (state: Change["state"]) => {
    one.state = state!
    one.changedAt = new Date().toISOString()
    await ask()
  }
  await ask()
  await expect(message(page)).toContainText("في الطريق إليك. بنكك يضيفها الآن.")
  await expect(message(page)).not.toContainText("وصلتك")

  // The bank isn't sure any more, and then it is again (ADR 0005).
  for (const state of ["checking", "settled"] as const) {
    await becomes(state)
    await expect(message(page)).toHaveCount(0)
  }

  await becomes("completed")
  await expect(message(page)).toContainText("وصلتك")
  await expect(message(page)).not.toContainText("في الطريق")
  for (let times = 0; times < 2; times++) {
    await ask()
    await expect(message(page)).toHaveCount(0)
  }
})

test("money on its way that arrives while its message still stands is one payment, and not two", async ({
  page,
}) => {
  const { arrive, ask } = await open(page, "/me")
  const one = arrive({ state: "settled" })
  await ask()
  await expect(message(page)).toContainText("في الطريق إليك")

  one.state = "completed"
  one.changedAt = new Date().toISOString()
  await lookAgain(page)

  await expect(message(page)).toContainText("وصلتك")
  await expect(message(page)).not.toContainText("أخرى")
  await message(page).tap()
  await expect(page).toHaveURL(`/activity/${one.id}`)
})

test("of several at once the newest is there, with how many more came, and a tap leads to the list", async ({
  page,
}) => {
  const { arrive, ask } = await open(page, "/me")
  arrive({ person: "هدى سلوم" })
  arrive()
  await ask()
  await expect(message(page)).toHaveAccessibleName(YAZAN)
  await expect(message(page)).toContainText("وحركة أخرى")

  // One more, while that is still there.
  arrive({ person: "سامر ديب" })
  await lookAgain(page)
  await expect(message(page)).toHaveCount(1)
  await expect(message(page)).toHaveAccessibleName("سامر ديب")
  await expect(message(page)).toContainText("وحركتان أخريان")
  await message(page).tap()
  await expect(page).toHaveURL("/activity")

  // The app hears only of the last five. If all of them are new, there can be more, and it doesn't say a number.
  for (let more = 0; more < 6; more++) arrive()
  await ask()
  await expect(message(page)).toContainText("وحركات أخرى")
  await expect(message(page)).not.toContainText(/\d حركات/)
  // Nor when one more comes, because it still doesn't know how many there were.
  arrive({ person: "هدى سلوم" })
  await lookAgain(page)
  await expect(message(page)).toHaveAccessibleName("هدى سلوم")
  await expect(message(page)).toContainText("وحركات أخرى")
  await expect(message(page)).not.toContainText(/\d حركات/)
})

test("money that went back never reads as money that has arrived", async ({
  page,
}) => {
  const { arrive, ask } = await open(page, "/me")
  for (const [direction, says, sentence] of [
    [
      "out",
      "عادت إليك",
      /^عادت إليك \D*750\D* ليرة كنت قد أرسلتها إلى يزن خوري\.$/,
    ],
    ["in", "عادت إلى المرسل", /^عادت \D*750\D* ليرة إلى المرسل، يزن خوري\.$/],
  ] as const) {
    arrive({ direction, state: "returned" })
    await ask()
    await expect(message(page)).toContainText(says)
    await expect(heard(page)).toHaveText(sentence)
    await expect(message(page)).not.toContainText("وصلت")
    await expect(message(page)).not.toContainText(/[+−]/)
  }

  // Whoever was waiting for it can do something, and reads what.
  await message(page).tap()
  await expect(title(page)).toHaveText("عادت إلى المرسل")
  await expect(main(page)).toContainText("اسأل يزن خوري.")
  await expect(main(page)).toContainText(
    "إن كنت ما زلت تنتظر المال، فاطلب إرساله مرة أخرى.",
  )
  await expect(main(page)).not.toContainText("لا حاجة لأن تفعل شيئاً")
})

/** Somebody paid Yazan 750 lira, or got it from Yazan. It arrived long ago, and now so much of it goes back. */
const PARTS = [
  {
    what: "a part of what somebody sent",
    direction: "out",
    amount: 30_000,
    shows: "300 ل.س",
    says: "عادت إليك، من أصل 750 ليرة",
    heard: "عادت إليك 300 ليرة، من أصل 750 ليرة كنت قد أرسلتها إلى يزن خوري.",
    title: "عادت إليك 300 ليرة",
  },
  {
    what: "all of what somebody sent",
    direction: "out",
    amount: 75_000,
    shows: "750 ل.س",
    says: "عادت إليك",
    heard: "عادت إليك 750 ليرة كنت قد أرسلتها إلى يزن خوري.",
    title: "عادت إليك",
  },
  {
    what: "a part of what somebody got",
    direction: "in",
    amount: 30_000,
    shows: "300 ل.س",
    says: "عادت من حسابك إلى المرسل، من أصل 750 ليرة",
    heard:
      "عادت 300 ليرة من حسابك إلى المرسل، من أصل 750 ليرة كانت قد وصلتك من يزن خوري.",
    title: "عادت 300 ليرة من حسابك إلى المرسل",
  },
  {
    what: "all of what somebody got",
    direction: "in",
    amount: 75_000,
    shows: "750 ل.س",
    says: "عادت من حسابك إلى المرسل",
    heard: "عادت 750 ليرة من حسابك إلى المرسل، يزن خوري.",
    title: "عادت من حسابك إلى المرسل",
  },
] as const

for (const { what, direction, amount, shows, says, ...then } of PARTS)
  test(`when ${what} goes back after it had arrived, an open app says so once`, async ({
    page,
  }) => {
    const { payments, goesBack, ask } = await open(page, "/me", {
      ...{ direction, person: YAZAN, amount: 75_000 },
    })
    goesBack(payments[0]!, amount)
    await ask()

    await expect(message(page)).toHaveAccessibleName(YAZAN)
    await expect(message(page)).toContainText(written(says))
    await expect(amountIn(message(page))).toHaveText(shows) // of this part, and without a sign
    await expect(message(page)).not.toContainText(/وصلت|أخرى/)
    if (amount === 75_000)
      await expect(message(page)).not.toContainText("من أصل")
    await expect(heard(page)).toHaveText(written(then.heard))

    await message(page).tap()
    await expect(page).toHaveURL(`/activity/${idOf(0)}`)
    await expect(title(page)).toHaveText(written(then.title))
    for (let times = 0; times < 2; times++) await ask()
    await expect(message(page)).toHaveCount(0)
  })

test("in English too, the small message says what came back or went back to the sender, and out of how much", async ({
  page,
}) => {
  await page.addInitScript(() => {
    localStorage.setItem("payzo.preferences", '{"language":"en"}')
  })
  const shown = page.locator("[data-slot=message]")
  const { payments, goesBack, ask } = await open(
    page,
    "/me",
    { person: YAZAN, amount: 75_000 },
    { person: "هدى سلوم", amount: 75_000, direction: "in" },
    { person: "سامر ديب", amount: 75_000, direction: "in" },
  )
  for (const [place, amount, says, sentence] of [
    [
      0,
      30_000,
      "It came back to you, out of 750 lira",
      "300 lira came back to you, out of 750 lira that you had sent to يزن خوري.",
    ],
    [
      1,
      30_000,
      "It went back to the sender, out of 750 lira",
      "300 lira left your account again and went back to the sender, out of 750 lira that you had got from هدى سلوم.",
    ],
    [
      2,
      75_000,
      "It went back to the sender",
      "750 lira left your account again and went back to the sender, سامر ديب.",
    ],
  ] as const) {
    const one = payments[place]!
    goesBack(one, amount)
    await ask()
    await expect(shown).toContainText(written(says))
    await expect(heard(page, one.person)).toHaveText(written(sentence))
    await ask() // by then the message has gone
  }
})

test("two parts of one payment at the same moment are two pieces of news, and a tap leads to that payment", async ({
  page,
}) => {
  const change = { person: YAZAN, amount: 75_000 }
  const { payments, goesBack, ask } = await open(page, "/me", change)
  goesBack(payments[0]!, 30_000)
  goesBack(payments[0]!, 10_000)
  await ask()

  await expect(amountIn(message(page))).toHaveText("100 ل.س") // the last one, and never a sum of our own
  await expect(message(page)).toContainText("وحركة أخرى")
  for (const part of ["عادت إليك 300 ليرة", "عادت إليك 100 ليرة"])
    await expect(heard(page)).toContainText(written(part))

  await message(page).tap()
  await expect(page).toHaveURL(`/activity/${idOf(0)}`)
  await expect(title(page)).toHaveText(written("عادت إليك 400 ليرة"))
})

test("payments and parts together can be more than five without anybody losing count", async ({
  page,
}) => {
  const { payments, arrive, goesBack, ask } = await open(page, "/me", {
    ...{ person: YAZAN, amount: 75_000 },
  })
  for (let more = 0; more < 3; more++) arrive()
  const sent = payments.at(-1)!
  goesBack(sent, 10_000)
  goesBack(sent, 20_000)
  await ask()

  await expect(message(page)).toContainText("و4 حركات أخرى")
})

test("what had gone back before the app was opened is no news, and the next part is", async ({
  page,
}) => {
  const change = { person: YAZAN, amount: 75_000 }
  await noteMessages(page)
  const { payments, goesBack, ask, asked } = await prepare(page, change)
  goesBack(payments[0]!, 30_000)
  goesBack(payments[0]!, 10_000)
  await page.goto("/me")
  await expect.poll(() => asked.times).toBe(1)
  await ask()
  await expect(message(page)).toHaveCount(0)
  await expect(heard(page)).toHaveCount(0)

  goesBack(payments[0]!, 5_000)
  await ask()
  await expect(amountIn(message(page))).toHaveText("50 ل.س")
  await expect(message(page)).not.toContainText("أخرى")
  // Nor was there a message in between, which would be gone by now.
  expect((await messagesOn(page)).join()).not.toMatch(/[13]00/)
})

test("while somebody types a PIN a part waits, and nobody hears afterwards that they got what is going back already", async ({
  page,
}) => {
  await page.route("**/payment-intents/*", (route) =>
    route.fulfill({ json: intentOf() }),
  )
  await withAccounts(page)
  const { arrive, goesBack, ask } = await open(page, `/pay/approve/${idOf(0)}`)
  await expect(button(page, "5")).toBeVisible()
  const one = arrive()
  await ask()
  goesBack(one, 30_000)
  await ask()
  await expect(message(page)).toHaveCount(0)

  await backLink(page).first().tap()

  await expect(message(page)).toContainText(
    written("عادت من حسابك إلى المرسل، من أصل 750 ليرة"),
  )
  await expect(message(page)).not.toContainText("أخرى")
  await expect(heard(page)).toHaveText(/^عادت/)
})

test("a part that goes back while the message about the money still stands takes its place", async ({
  page,
}) => {
  const { arrive, goesBack, ask } = await open(page, "/me")
  const one = arrive()
  await ask()
  await expect(message(page)).toContainText("وصلتك")

  goesBack(one, 30_000)
  await lookAgain(page)

  await expect(message(page)).toContainText(
    written("عادت من حسابك إلى المرسل، من أصل 750 ليرة"),
  )
  await expect(message(page)).not.toContainText(/وصلتك|أخرى/)
  await message(page).tap()
  await expect(page).toHaveURL(`/activity/${one.id}`)
})

/** Every kind of screen on which nobody is interrupted: how to get there from Me or Pay without loading the app again, and away. */
const BUSY: Record<string, { from: string; go: (page: Page) => unknown }> = {
  "types the PIN for a payment": {
    from: `/pay/approve/${idOf(0)}`,
    go: () => undefined,
  },
  "types the number of whom they pay": {
    from: "/pay",
    go: (page) => page.getByRole("link", { name: "رقم الهاتف" }).tap(),
  },
  "types the PIN to change it": {
    from: "/me",
    go: (page) => page.getByRole("link", { name: "تغيير الرقم السري" }).tap(),
  },
}

for (const [what, { from, go }] of Object.entries(BUSY))
  test(`while somebody ${what} the message waits, and comes afterwards`, async ({
    page,
  }) => {
    await page.route("**/payment-intents/*", (route) =>
      route.fulfill({ json: intentOf() }),
    )
    await withAccounts(page)
    const { arrive, ask, asked } = await open(page, from)
    await go(page)
    await expect(button(page, "5")).toBeVisible()
    arrive()
    await ask()
    await button(page, "4").tap()
    await ask()
    expect(asked.times).toBeGreaterThan(2)
    await expect(message(page)).toHaveCount(0)
    await expect(page.getByText(YAZAN)).toHaveCount(0)

    await backLink(page).first().tap()

    await expect(button(page, "5")).toBeHidden()
    await expect(message(page)).toHaveAccessibleName(YAZAN)
  })

test("while somebody approves an email address the message waits, and a PIN pad that comes takes one away", async ({
  page,
}) => {
  const { arrive, ask } = await open(page, "/me/notifications")
  await page.getByRole("button", { name: "أضف بريدك الإلكتروني" }).tap()
  await page.getByLabel("البريد الإلكتروني").fill("somebody@mail.example")
  arrive({ person: "هدى سلوم" })
  await ask()
  await expect(message(page)).toBeVisible()

  await button(page, "متابعة").tap()
  await expect(button(page, "5")).toBeVisible()
  await expect(message(page)).toHaveCount(0)
  arrive()
  await ask()
  await expect(message(page)).toHaveCount(0)

  await page.locator("header").getByRole("button").tap()
  await expect(message(page)).toHaveAccessibleName(YAZAN)
  await expect(message(page)).not.toContainText("أخرى") // that one was there already
})

test("a locked app asks nothing and shows nothing, and says nothing afterwards about that time", async ({
  page,
}) => {
  const { arrive, ask, asked } = await open(page, "/me")
  arrive({ person: "هدى سلوم" })
  await ask()
  await expect(message(page)).toBeVisible()
  // It stays while somebody is on it. So it is still there when the five minutes after this key are over.
  await page.keyboard.press("F6")
  await page.keyboard.press("Tab")
  await page.clock.fastForward("04:45")
  await expect(message(page)).toBeVisible()

  await page.clock.fastForward("00:16")
  await expect(title(page)).toHaveText("اكتب رقمك السري لفتح بايزو")
  await expect(page.locator("body")).not.toContainText("هدى سلوم")
  await expect(message(page)).toHaveCount(0)

  const { times } = asked
  arrive()
  await page.clock.fastForward("02:00")
  await lookAgain(page)
  await settle(page)
  expect(asked.times).toBe(times)
  await expect(page.locator("body")).not.toContainText(YAZAN)

  await tapPin(page)
  await expect(title(page)).toHaveText("ملفي")
  await expect.poll(() => asked.times).toBeGreaterThan(times)
  await ask()
  await expect(message(page)).toHaveCount(0)
  arrive({ person: "سامر ديب" })
  await ask()
  await expect(message(page)).toHaveAccessibleName("سامر ديب")
  await expect(message(page)).not.toContainText("أخرى")
})

test("asking doesn't count as using the app: it locks after five minutes as before", async ({
  page,
}) => {
  const { arrive, ask, asked } = await open(page, "/me")
  let told = 0
  page.on("request", (request) => {
    if (request.url().endsWith("/api/v1/session/activity")) told++
  })
  for (let quarter = 0; quarter < 19; quarter++) {
    if (quarter === 10) arrive()
    await ask()
  }
  await expect(title(page)).toHaveText("ملفي") // 04:45
  await page.clock.fastForward("00:16")

  await expect(title(page)).toHaveText("اكتب رقمك السري لفتح بايزو")
  expect(asked.times).toBeGreaterThan(19)
  expect(told).toBe(0)
})

test("whoever signs out in another tab takes the message away with them, and nothing asks any more", async ({
  page,
  context,
}) => {
  const { arrive, ask, asked } = await open(page, "/me")
  const second = await context.newPage()
  await second.goto("/me")
  await second.getByRole("button", { name: "تسجيل الخروج" }).tap()
  await page.bringToFront()
  arrive()
  await ask()
  await expect(message(page)).toBeVisible()

  await second
    .getByRole("alertdialog")
    .getByRole("button", { name: "تسجيل الخروج" })
    .tap()

  await expect(message(page)).toHaveCount(0)
  await expect(page).toHaveURL("/welcome")
  await expect(page.locator("body")).not.toContainText(YAZAN)
  const { times } = asked
  await page.clock.fastForward("01:00")
  await settle(page)
  expect(asked.times).toBe(times)
})

test("without a connection the app doesn't ask, and once it is back it hears at once what came meanwhile", async ({
  page,
  context,
}) => {
  const { arrive, asked } = await open(page, "/me")
  await context.setOffline(true)
  await expect(page.getByText("أنت غير متصل بالإنترنت")).toBeVisible()
  const { times } = asked
  arrive()
  await page.clock.fastForward("01:00")
  await settle(page)
  expect(asked.times).toBe(times)

  await context.setOffline(false)

  await expect(message(page)).toHaveAccessibleName(YAZAN)
})

test("in the background the app doesn't ask, and in front again it asks at once", async ({
  page,
}) => {
  const { arrive, asked } = await open(page, "/me")
  const show = (state: "hidden" | "visible") =>
    page.evaluate((value) => {
      Object.defineProperty(document, "visibilityState", {
        value,
        configurable: true,
      })
      document.dispatchEvent(new Event("visibilitychange", { bubbles: true }))
    }, state)
  await show("hidden")
  const { times } = asked
  arrive()
  for (let minute = 0; minute < 3; minute++)
    await page.clock.fastForward("01:00")
  await settle(page)
  expect(asked.times).toBe(times)

  await show("visible")

  await expect(message(page)).toHaveAccessibleName(YAZAN)
})

/** From now on the server doesn't answer this question, as `answer` says. Counts how often the app asks, and lets the time go by. */
async function failing(page: Page, answer: (route: Route) => Promise<void>) {
  let asked = 0
  await page.route(ARRIVALS, async (route) => {
    await answer(route)
    asked++
  })
  /** After so many quarters of a minute, the app has asked so often. */
  return async (quarters: number, times: number) => {
    for (let quarter = 0; quarter < quarters; quarter++) {
      await page.clock.fastForward(OTHERS_ASK_MS)
      await settle(page)
    }
    await expect.poll(() => asked).toBe(times)
    await settle(page)
  }
}

test("a question that gets lost costs a few seconds, and after three in a row the app asks once a minute", async ({
  page,
}) => {
  const { arrive, asked } = await open(page, "/me")
  let isLost = true
  const after = await failing(page, (route) =>
    isLost ? route.abort() : route.fallback(),
  )
  await after(1, 1)
  await after(1, 2)
  await after(1, 3)
  await after(3, 3)
  await after(1, 4)
  await after(3, 4)

  isLost = false
  await after(1, 5)
  expect(asked.times).toBe(2)
  arrive()
  await after(1, 6)
  await expect(message(page)).toHaveAccessibleName(YAZAN)
})

test("while our server is down the app asks once a minute, and after a refusal not at all", async ({
  page,
}) => {
  await open(page, "/me")
  let status = 500
  const after = await failing(page, (route) => refuse(route, status, "x"))
  await after(1, 1)
  await after(3, 1)
  await after(1, 2)

  status = 404 // it has gone back to a release that doesn't know the question
  await after(4, 3)
  await after(6, 3)
})

test("whoever has asked too often waits as long as the server says", async ({
  page,
}) => {
  await open(page, "/me")
  const after = await failing(page, (route) => refuse(route, 429, "x", 90))
  await after(1, 1)
  await after(5, 1)
  await after(1, 2)
})

test.describe("while a part of the app doesn't come", () => {
  test.use({ serviceWorkers: "block" }) // it would answer in place of `page.route`

  test("money still lands in the list, without a message", async ({ page }) => {
    let wanted = 0
    await page.route("**/assets/arrival-message-*.js", (route) => {
      wanted++
      return route.abort()
    })
    const { arrive, ask } = await open(page, "/activity", {})
    arrive()
    await ask()

    await expect(rows(page).getByText(YAZAN)).toBeVisible()
    await expect.poll(() => wanted).toBeGreaterThan(0)
    await expect(message(page)).toHaveCount(0)
    await expect(title(page)).toHaveText("الحركات")
  })
})

test("on the page of the payment itself there is no message, and the page changes as soon as the app hears of it", async ({
  page,
}) => {
  const { payments, ask } = await open(page, `/activity/${idOf(0)}`, {
    ...{ direction: "in", state: "settled", person: YAZAN },
  })
  await expect(title(page)).toHaveText("في الطريق إليك")
  await expect(page.locator("[data-rail]")).toBeVisible() // on its way, so in no seat yet

  payments[0]!.state = "completed"
  payments[0]!.changedAt = new Date().toISOString()
  await ask()

  await expect(title(page)).toContainText("وصلتك من")
  await expect(
    page.getByRole("status").filter({ hasText: "وصلتك" }),
  ).toHaveCount(1)
  await expect(message(page)).toHaveCount(0)
})

/** The same for somebody with so many accounts at a bank. The test says what the bank answers. */
async function prepareHome(page: Page, accounts: number, ...before: Change[]) {
  const bank = {
    amount: 4_825_000,
    isSilent: false,
    asked: 0,
    /** For which accounts. */
    askedFor: [] as string[],
    /** Until this has happened, its answers don't arrive. They say what was in the account when somebody asked. */
    holds: Promise.resolve(undefined),
  }
  await withAccounts(page, accounts)
  await page.route("**/api/v1/linked-accounts/*/balance", async (route) => {
    const { amount, isSilent, holds } = bank
    bank.asked++
    bank.askedFor.push(new URL(route.request().url()).pathname.split("/")[4]!)
    await holds
    if (isSilent) await refuse(route, 424, "bank-silent")
    else await route.fulfill({ json: { amount, currency: "SYP" } })
  })
  const ready = await prepare(page, ...before)
  const { ask } = ready
  return { ...ready, bank, ask: (after = HOME_ASKS_MS) => ask(after) }
}

/** The same, and Home is open. */
async function openHome(page: Page, ...before: Change[]) {
  return openHomeWith(page, 1, ...before)
}
async function openHomeWith(page: Page, accounts: number, ...before: Change[]) {
  const ready = await prepareHome(page, accounts, ...before)
  await page.goto("/")
  await expect(title(page)).toBeVisible()
  await expect.poll(() => ready.asked.times).toBe(1)
  await expect(amounts(page).first()).toHaveText("48,250 ل.س")
  Object.assign(ready.bank, { asked: 0, askedFor: [] })
  return ready
}

const now = (page: Page) => page.getByText("رصيدك في بنك الياسمين، الآن")

/** Counts how often a row lights up. */
const noteLights = (page: Page) =>
  page.evaluate(() => {
    const lit: (string | null)[] = []
    Object.assign(window, { lit })
    new MutationObserver((changes) => {
      for (const { addedNodes } of changes)
        for (const node of addedNodes)
          if (node instanceof HTMLElement && "lights" in node.dataset)
            lit.push(node.parentElement!.textContent)
    }).observe(document, { subtree: true, childList: true })
  })
const lit = (page: Page) =>
  page.evaluate(() => (window as unknown as { lit: string[] }).lit)

test("on Home there is no message: the payment lands in the list, lights up once, and the balance is the bank's new number", async ({
  page,
}) => {
  const { arrive, ask, bank } = await openHome(page, {})
  await noteLights(page)
  arrive()
  bank.amount = 4_900_100 // not what the app would get by adding: something else happened too
  await ask()

  await expect(rows(page).first()).toContainText(YAZAN)
  await expect(rows(page).first()).toContainText("+750")
  await expect(amounts(page).first()).toHaveText("49,001 ل.س")
  await expect(now(page)).toBeVisible()
  await expect.poll(() => lit(page)).toHaveLength(1)
  expect((await lit(page))[0]).toContain(YAZAN)
  await expect(message(page)).toHaveCount(0)
  // Whoever listens hears it all the same.
  await expect(
    page.getByRole("status").filter({ hasText: `من ${YAZAN}.` }),
  ).toHaveText(/^وصلتك \D*750\D* ليرة من يزن خوري\.$/)

  for (let times = 0; times < 3; times++) await ask()
  expect(await lit(page)).toHaveLength(1)
  // Nothing of the light stays.
  await expect(page.locator("[data-lights]")).toHaveCount(0)
  expect(await rows(page).first().getAttribute("style")).toBeFalsy()
  expect(bank.asked).toBe(1)
})

for (const [why, makeSo] of Object.entries({
  "was made before the last five": async (page: Page) => {
    const old = ago(3_000)
    const before = [{}, {}, {}, {}, {}, { person: YAZAN, at: old }]
    const { payments, ask, bank } = await openHome(page, ...before)
    const one = payments[5]!
    one.state = "returned"
    one.changedAt = new Date().toISOString()
    await ask()
    await expect.poll(() => bank.asked).toBe(1)
    return { id: one.id, says: "عادت إليك" }
  },
  "goes back in part after it had arrived long ago": async (page: Page) => {
    const old = { person: YAZAN, at: ago(3_000), direction: "in" } as const
    const { payments, goesBack, ask, bank } = await openHome(
      page,
      ...[{}, {}, {}, {}, {}, old],
    )
    const one = payments[5]!
    goesBack(one, 30_000)
    await ask()
    await expect.poll(() => bank.asked).toBe(1)
    return { id: one.id, says: "عادت من حسابك إلى المرسل" }
  },
  "comes while the list doesn't": async (page: Page) => {
    const { arrive, ask } = await openHome(page, {})
    await page.route("**/api/v1/payments/latest", (route) =>
      refuse(route, 500, "x"),
    )
    const { id } = arrive()
    await ask()
    return { id, says: "وصلتك" }
  },
  "changes while the list still has it as it was": async (page: Page) => {
    const settled: Change = { direction: "in", state: "settled", person: YAZAN }
    const { payments, ask } = await openHome(page, settled)
    await page.route("**/api/v1/payments/latest", (route) =>
      refuse(route, 500, "x"),
    )
    const one = payments[0]!
    one.state = "completed"
    one.changedAt = new Date().toISOString()
    await ask()
    return { id: one.id, says: "وصلتك" }
  },
  "comes to somebody without an account here": async (page: Page) => {
    const { arrive, ask } = await open(page, "/")
    const { id } = arrive()
    await ask(HOME_ASKS_MS)
    return { id, says: "وصلتك" }
  },
}))
  test(`on Home, the small message says what the list doesn't: money that ${why}`, async ({
    page,
  }) => {
    const { id, says } = await makeSo(page)

    await expect(message(page)).toHaveAccessibleName(YAZAN, { timeout: 15_000 })
    await expect(message(page)).toContainText(says)
    await expect(heard(page)).toHaveCount(1)
    await expect(page).toHaveURL("/")

    await message(page).tap()
    await expect(page).toHaveURL(`/activity/${id}`)
  })

test("on Home, of two that come together the list has one, and the small message the other", async ({
  page,
}) => {
  const before = [{}, {}, {}, {}, {}, { person: YAZAN, at: ago(3_000) }]
  const { payments, arrive, ask } = await openHome(page, ...before)
  await noteLights(page)
  payments[5]!.state = "returned"
  payments[5]!.changedAt = new Date().toISOString()
  arrive({ person: "هدى سلوم" })
  await ask()

  await expect(message(page)).toHaveAccessibleName(YAZAN)
  await expect(message(page)).not.toContainText("أخرى")
  await expect(rows(page).first()).toContainText("هدى سلوم")
  await expect.poll(() => lit(page)).toHaveLength(1)
  await expect(heard(page)).toContainText("هدى سلوم")
})

test.describe("while the file of the small message is still coming", () => {
  test.use({ serviceWorkers: "block" }) // it would answer in place of `page.route`

  test("what Home has said isn't said again with the next payment", async ({
    page,
  }) => {
    const file = Promise.withResolvers<undefined>()
    await page.route("**/assets/arrival-message-*.js", async (route) => {
      await file.promise
      await route.continue()
    })
    const before = [{}, {}, {}, {}, {}, { person: YAZAN, at: ago(3_000) }]
    const { payments, arrive, ask } = await openHome(page, ...before)
    payments[5]!.state = "returned"
    payments[5]!.changedAt = new Date().toISOString()
    await ask()
    await expect(heard(page)).toHaveCount(1)

    arrive({ person: "هدى سلوم" })
    await ask()
    await expect(heard(page, "هدى سلوم")).toHaveCount(1)
    await expect(heard(page)).toHaveCount(0)

    file.resolve(undefined)
    await expect(message(page)).toHaveAccessibleName(YAZAN)
    await expect(heard(page)).toHaveCount(0)
  })
})

test("money that comes while Home opens is in its list and in the balance, and is no news", async ({
  page,
}) => {
  const { arrive, ask, asked, bank, payments } = await prepareHome(page, 1, {})
  // Home asks for its list, and only after that the app asks what has arrived. In between, the money comes.
  await page.route(
    "**/api/v1/payments/latest*",
    async (route) => {
      const before = [...payments]
      arrive()
      bank.amount = 4_900_100
      await route.fulfill({ json: { payments: before } })
    },
    { times: 1 },
  )
  await page.goto("/")
  await expect.poll(() => asked.times).toBeGreaterThan(0)

  await expect(rows(page).first()).toContainText(YAZAN)
  await expect(amounts(page).first()).toHaveText("49,001 ل.س")
  await ask()
  await expect(message(page)).toHaveCount(0)
  await expect(heard(page)).toHaveCount(0)
})

test("whoever has only sent lately isn't asked about twice when Home opens", async ({
  page,
}) => {
  const got = { direction: "in", at: ago(60), changedAt: ago(60) } as const
  const { ask, asked, bank } = await prepareHome(
    page,
    1,
    ...[{}, {}, {}, {}, {}, got],
  )
  let lists = 0
  page.on("request", (request) => {
    if (request.url().endsWith("/payments/latest")) lists++
  })
  await page.goto("/")
  await expect.poll(() => asked.times).toBe(1)
  await ask()

  expect(lists).toBe(1)
  expect(bank.asked).toBe(1)
})

test("if the bank doesn't answer, the balance stays as it was, and isn't called the one from now", async ({
  page,
}) => {
  const { arrive, ask, bank } = await openHome(page, {})
  arrive()
  bank.isSilent = true
  await ask()

  await expect(rows(page).first()).toContainText(YAZAN)
  await expect.poll(() => bank.asked).toBe(1)
  await expect(now(page)).toBeHidden()
  await expect(page.getByText("رصيدك في بنك الياسمين")).toBeVisible()
  await expect(amounts(page).first()).toHaveText("48,250 ل.س")
  await expect(page.getByRole("alert")).toHaveCount(0)
})

test("whoever has hidden the balance keeps it hidden, and the bank isn't asked", async ({
  page,
}) => {
  const { arrive, ask, bank } = await openHome(page, {})
  await button(page, "أخفِ الرصيد").tap()
  arrive()
  await ask()

  await expect(rows(page).first()).toContainText(YAZAN)
  await expect(page.getByRole("img", { name: "الرصيد مخفي" })).toBeVisible()
  expect(bank.asked).toBe(0)
})

test("several payments within a few seconds are one question to the bank, and money on its way is none", async ({
  page,
}) => {
  const { arrive, ask, bank } = await openHome(page, {})
  arrive({ state: "settled" })
  await ask()
  await expect(rows(page).first()).toContainText("بنكك يضيفها")
  expect(bank.asked).toBe(0)

  arrive({ person: "هدى سلوم" })
  await ask()
  await expect.poll(() => bank.asked).toBe(1)
  arrive({ person: "سامر ديب" })
  await ask()
  await expect(rows(page).first()).toContainText("سامر ديب")
  expect(bank.asked).toBe(1)

  // But that one counts too, a little later.
  bank.amount = 5_000_000
  await page.clock.fastForward(HOME_ASKS_MS)
  await expect.poll(() => bank.asked).toBe(2)
  await expect(amounts(page).first()).toHaveText("50,000 ل.س")
})

test("an older answer of the bank never takes the place of a newer one", async ({
  page,
}) => {
  const { arrive, ask, asked, bank } = await openHome(page, {})
  const answers = "**/api/v1/linked-accounts/*/balance"

  // The money comes, and right after that somebody looks at the app again. The first answer is the last to arrive.
  const first = Promise.withResolvers<undefined>()
  bank.amount = 4_900_000
  bank.holds = first.promise
  arrive()
  await ask()
  await expect.poll(() => bank.asked).toBe(1)
  bank.amount = 5_000_000
  bank.holds = Promise.resolve(undefined)
  await lookAgain(page)
  await expect(amounts(page).first()).toHaveText("50,000 ل.س")
  let arrived = page.waitForResponse(answers)
  first.resolve(undefined)
  await (await arrived).finished()
  await settle(page)
  await expect(amounts(page).first()).toHaveText("50,000 ل.س")
  await expect(now(page)).toBeVisible()

  // The other way round: somebody has just looked again, and then the money comes.
  await page.clock.fastForward("00:20")
  const second = Promise.withResolvers<undefined>()
  bank.asked = 0
  bank.holds = second.promise
  const { times } = asked
  await lookAgain(page)
  await expect.poll(() => bank.asked).toBe(1)
  // The app has also asked at once what has arrived. While that is open it doesn't ask again, however far the clock jumps.
  await expect.poll(() => asked.times).toBeGreaterThan(times)
  await settle(page)
  bank.amount = 5_100_000
  bank.holds = Promise.resolve(undefined)
  arrive({ person: "سامر ديب" })
  await ask()
  await expect(rows(page).first()).toContainText("سامر ديب")
  await page.clock.fastForward(100)
  await settle(page)
  arrived = page.waitForResponse(answers)
  second.resolve(undefined)
  await (await arrived).finished()
  await settle(page)
  await expect(amounts(page).first()).toHaveText("51,000 ل.س")
  expect(bank.asked).toBe(2)
})

for (const [direction, says] of [
  ["out", "عادت إليك 300 ليرة"],
  ["in", "عادت 300 ليرة إلى المرسل"],
] as const)
  test(`on Home a part that goes back lights up in its old row, and every balance is the bank's new number: ${direction}`, async ({
    page,
  }) => {
    const { payments, goesBack, ask, bank } = await openHomeWith(
      page,
      2,
      { person: "هدى سلوم" },
      { direction, person: YAZAN, amount: 75_000 },
    )
    await noteLights(page)
    goesBack(payments[1]!, 30_000)
    bank.amount = 4_900_100
    await ask()

    const row = main(page).getByRole("link", { name: YAZAN })
    await expect(row).toContainText(written(says))
    await expect(row).toContainText("750 ل.س")
    await expect(
      main(page)
        .getByRole("link", { name: /هدى سلوم|يزن خوري/ })
        .last(),
    ).toContainText(YAZAN) // where it was
    await expect.poll(() => lit(page)).toHaveLength(1)
    await expect(heard(page)).toHaveText(/^عادت/)
    await expect(message(page)).toHaveCount(0)
    // Nobody says from which account it left, or into which one it came.
    await expect(amounts(page).nth(1)).toHaveText("49,001 ل.س")
    expect(bank.askedFor.toSorted()).toEqual([idOf(0), idOf(1)])

    await ask()
    expect(await lit(page)).toHaveLength(1)
  })

test("money that comes back can belong to any account, and money that comes only to the main one", async ({
  page,
}) => {
  const { arrive, ask, bank } = await openHomeWith(page, 2, {})
  await expect(amounts(page).nth(1)).toHaveText("48,250 ل.س")
  arrive({ direction: "out", state: "returned" })
  bank.amount = 4_900_000
  await ask()
  await expect(amounts(page).nth(1)).toHaveText("49,000 ل.س")
  expect(bank.askedFor.toSorted()).toEqual([idOf(0), idOf(1)])

  bank.askedFor = []
  await page.clock.fastForward("00:20")
  arrive()
  await ask()
  await expect.poll(() => bank.askedFor).toEqual([idOf(0)])
})

test("the balance counts up only if the bank's number is higher", async ({
  page,
}) => {
  const { arrive, ask, bank } = await openHome(page, {})
  /** Notes every number that the large amount shows, also for a moment. */
  await page.evaluate(() => {
    const seen: (string | null)[] = []
    Object.assign(window, { seen })
    const large = document.querySelector("[data-slot=amount]")!
    new MutationObserver(() => {
      for (const digits of large.querySelectorAll("bdi"))
        if (seen.at(-1) !== digits.textContent) seen.push(digits.textContent)
    }).observe(large, { subtree: true, childList: true, characterData: true })
  })
  const seen = () =>
    page.evaluate(() =>
      (window as unknown as { seen: string[] }).seen
        .splice(0)
        .map((digits) => Number(digits.replace(",", ""))),
    )
  await page.clock.runFor(1_000) // what counts when Home comes is over
  await seen()

  arrive()
  bank.amount = 4_900_000
  await ask()
  await page.clock.runFor(1_000)
  await expect(amounts(page).first()).toHaveText("49,000 ل.س")
  const counted = await seen()
  expect(counted.length).toBeGreaterThan(3)
  expect(Math.min(...counted)).toBeGreaterThanOrEqual(48_250) // from the old number, and never below it
  expect(Math.max(...counted)).toBe(49_000)

  // They have bought something meanwhile.
  await page.clock.fastForward("00:10")
  arrive()
  bank.amount = 4_000_000
  await ask()
  await page.clock.runFor(1_000)
  await expect(amounts(page).first()).toHaveText("40,000 ل.س")
  expect(new Set(await seen())).toEqual(new Set([40_000]))
})

test("whoever wants no motion sees the values change, and nothing else", async ({
  page,
}) => {
  await page.emulateMedia({ reducedMotion: "reduce" })
  await noteMovements(page)
  const { arrive, ask, bank } = await openHome(page, {})
  const { id } = arrive()
  bank.amount = 4_900_000
  await ask()
  await expect(rows(page).first()).toContainText(YAZAN)
  await expect(amounts(page).first()).toHaveText("49,000 ل.س")
  await expect(page.locator("[data-lights]")).toHaveCount(0)

  await page.getByRole("link", { name: "ملفي" }).tap()
  await expect(title(page)).toHaveText("ملفي") // it asks less often there, and begins to count anew
  arrive()
  await ask(OTHERS_ASK_MS)
  await message(page).tap()
  await expect(title(page)).toContainText("وصلتك من")
  await expect(page).not.toHaveURL(`/activity/${id}`)
  expect(await moved(page)).toEqual([])
})

test("the ball falls into its seat for whoever comes from the message, and not from the list or after a reload", async ({
  page,
}) => {
  // Without `page.clock`: that takes away what the browser knows about how the page was loaded.
  await signUp(page)
  await noteMovements(page)
  const payments = await withPayments(page)
  const asked = await withArrivals(page, payments)
  await page.goto("/me")
  await expect.poll(() => asked.times).toBe(1)
  payments.push(payment(0, { direction: "in", person: YAZAN }))
  await lookAgain(page)

  await message(page).tap()
  await expect(title(page)).toContainText("وصلتك من")
  await expect.poll(() => moved(page)).toContain("money")
  // Everything is there from the start, and a tap ends the movement.
  await page.touchscreen.tap(8, 300)
  expect(
    await page
      .locator("[data-part=money]")
      .evaluate((money) => money.getAnimations().length),
  ).toBe(0)

  await page.reload()
  await expect(title(page)).toContainText("وصلتك من")
  expect(await moved(page)).not.toContain("money")

  await backLink(page).tap()
  await main(page).getByRole("link", { name: YAZAN }).tap()
  await expect(title(page)).toContainText("وصلتك من")
  expect(await moved(page)).not.toContain("money")

  // As the browser opens the app for a notification.
  await page.goto("about:blank")
  await page.goto(`/activity/${idOf(0)}`)
  await expect(title(page)).toContainText("وصلتك من")
  await expect.poll(() => moved(page)).toContain("money")
})

test("in high contrast the page of money that has arrived has one edge around it", async ({
  page,
}) => {
  await page.emulateMedia({ forcedColors: "active" })
  await open(page, `/activity/${idOf(0)}`, { direction: "in", person: YAZAN })
  await expect(title(page)).toContainText("وصلتك من")

  const edges = await page
    .locator("[data-seated] [data-part=panel], [data-part=ground]")
    .evaluateAll((parts) =>
      parts.map((part) => {
        const { borderTopWidth, borderTopColor } = getComputedStyle(part)
        return parseFloat(borderTopWidth) > 0 &&
          borderTopColor !== "rgba(0, 0, 0, 0)"
          ? part.getAttribute("data-part")
          : null
      }),
    )
  expect(edges.filter(Boolean)).toEqual(["ground"])
  await expect(page.locator("[data-part=money]")).toBeVisible()
})

for (const look of [LOOKS[0], LOOKS[3]])
  test(`the small message is accessible and fits a small phone, with a long name and a large amount: ${look.language}, ${look.theme}`, async ({
    page,
  }) => {
    await page.setViewportSize({ width: 360, height: 640 })
    await page.addInitScript((settings) => {
      localStorage.setItem("payzo.preferences", settings)
    }, JSON.stringify(look))
    const { arrive, goesBack, ask } = await open(page, "/activity", {})
    const shown = page.locator("[data-slot=message]")
    const large = 1_234_567_890
    for (const [change, back] of [
      [{ state: "settled", amount: large }],
      [{ state: "completed" }],
      [{ state: "returned", direction: "out" }],
      [{ amount: large }, large - 1],
      [{ amount: large, direction: "out" }, large - 1],
    ] satisfies [Change, number?][]) {
      arrive({ person: LONG_NAME })
      const one = arrive({ person: LONG_NAME, ...change })
      if (back) goesBack(one, back)
      await ask()
      await expect(shown).toBeVisible()
      await page.keyboard.press("Shift") // the browser sees that somebody uses the keyboard,
      await shown.focus() // so the message stays
      await expectOneSignal(page)
      await expectAccessible(page)
      await expectFits(page)
      await page.keyboard.press("Escape")
      await expect(shown).toHaveCount(0)
    }
  })

test("two people: money lands on Home with the bank's balance, and on another screen with a message", async ({
  page,
  browser,
}) => {
  test.slow() // two people, and a bank for each
  const me = await withBank(page)
  const payer = await somebodyElse(browser)
  await expect(amounts(page)).toHaveText(["250,000 ل.س"])

  await payQuietly(payer.page, me.number, 75_000)

  await expect(rows(page).first()).toContainText(payer.name, {
    timeout: 15_000,
  })
  await expect(amounts(page)).toHaveText(["250,750 ل.س", /\+750/])
  expect(await balanceOf(page)).toBe(25_075_000)
  await expect(message(page)).toHaveCount(0)

  await page.getByRole("link", { name: "ملفي" }).tap()
  const second = await payQuietly(payer.page, me.number, 12_000, "والباقي")
  await expect(message(page)).toHaveAccessibleName(payer.name, {
    timeout: 25_000,
  })
  await expect(message(page)).toContainText("+120")
  await message(page).tap()
  await expect(page).toHaveURL(`/activity/${second}`)
  await expect(title(page)).toContainText(payer.name)
  await expect(main(page)).toContainText("والباقي")
})

/** Somebody shows their code. Nobody has it: the server doesn't know them. */
const openCode = async (page: Page, ...before: Change[]) => {
  const ready = await prepare(page, ...before)
  await withAccounts(page)
  await page.route("**/api/v1/qr-code", (route) =>
    route.fulfill({ json: { text: "a code", name: "رامي الخطيب" } }),
  )
  await page.goto("/receive")
  await expect(myCode(page)).toBeVisible()
  await expect.poll(() => ready.asked.times).toBe(1)
  return ready
}
const myCode = (page: Page) => page.locator("main [data-part=code]")

test("money that arrives while my code shows opens its page, after as short a time as on Home", async ({
  page,
}) => {
  await noteMovements(page)
  const { arrive, ask } = await openCode(page, {})
  const { id } = arrive({ note: "حصتي من العشاء" })
  await ask(HOME_ASKS_MS)

  await expect(page).toHaveURL(`/activity/${id}`)
  await expect(title(page)).toHaveText(new RegExp(`^وصلتك من\\s*${YAZAN}$`))
  await expect(main(page)).toContainText("+750")
  await expect(main(page)).toContainText("حصتي من العشاء")
  await expect(heard(page)).toHaveCount(1)
  await expect(main(page)).toBeFocused()
  await expect(message(page)).toHaveCount(0)
  // The money has fallen on my code, light blue has covered it, and six small balls have jumped to the amount.
  expect(await moved(page)).toEqual(
    expect.arrayContaining(["code-before", "ground", "money", "sign"]),
  )
  await expect(page.locator("[data-part=code-before]")).toHaveCount(0)
  await expect(page.locator("[data-flying]")).toHaveCount(0)

  await page.reload()
  await expect(title(page)).toBeVisible()
  await backLink(page).tap()
  await expect(myCode(page)).toBeVisible()
})

test("a tap ends the movement on my code, and everything is in its place", async ({
  page,
}) => {
  const { arrive, ask } = await openCode(page, {})
  arrive()
  await ask(HOME_ASKS_MS)
  await expect(title(page)).toHaveText(new RegExp(YAZAN))

  await title(page).tap()

  await expect(page.locator("[data-part=code-before]")).toHaveCount(0)
  await expect(page.locator("[data-flying]")).toHaveCount(0)
  expect(
    await page.evaluate(
      () =>
        document
          .getAnimations()
          .filter(({ playState }) => playState === "running").length,
    ),
  ).toBe(0)
})

test("without motion the page of the money is just there, and nothing of my code stays on it", async ({
  page,
}) => {
  await page.emulateMedia({ reducedMotion: "reduce" })
  await noteMovements(page)
  const { arrive, ask } = await openCode(page, {})
  arrive()
  await ask(HOME_ASKS_MS)

  await expect(title(page)).toHaveText(new RegExp(YAZAN))
  await expect(page.locator("[data-part^=code]")).toHaveCount(0)
  expect(await moved(page)).toEqual([])
})

test("money that is only on its way doesn't take my code away", async ({
  page,
}) => {
  const { arrive, ask, payments } = await openCode(page, {})
  arrive({ state: "settled" })
  await ask(HOME_ASKS_MS)

  await expect(message(page)).toContainText("في الطريق إليك")
  await expect(myCode(page)).toBeVisible()
  await expect(page).toHaveURL("/receive")

  payments[0] = {
    ...payments[0]!,
    state: "completed",
    changedAt: new Date(Date.now() + 1_000).toISOString(),
  }
  await ask(HOME_ASKS_MS)
  await expect(title(page)).toHaveText(new RegExp(YAZAN))
})

test("money that goes back doesn't take my code away", async ({ page }) => {
  const before = { direction: "in", person: YAZAN, amount: 75_000 } as const
  const { goesBack, ask, payments } = await openCode(page, before)
  goesBack(payments[0]!, 30_000)
  await ask(HOME_ASKS_MS)

  await expect(message(page)).toContainText("عادت من حسابك إلى المرسل")
  await expect(myCode(page)).toBeVisible()
  await expect(page).toHaveURL("/receive")
})

test("if a part goes back while the page of the money is still coming, my code stays and only the part is said", async ({
  page,
}) => {
  const { arrive, goesBack, ask, asked } = await openCode(page, {})
  const one = arrive()
  const { promise, resolve } = Promise.withResolvers<undefined>()
  let isWanted = false
  await page.route(`**/api/v1/payments/${one.id}`, async (route) => {
    isWanted = true
    await promise
    await route.fallback()
  })
  await ask(HOME_ASKS_MS)
  await expect.poll(() => isWanted).toBe(true)
  goesBack(one, 30_000)
  await ask(HOME_ASKS_MS)
  expect(asked.times).toBeGreaterThan(2)

  resolve(undefined)

  await expect(message(page)).toContainText("عادت من حسابك إلى المرسل")
  await expect(myCode(page)).toBeVisible()
  await expect(page).toHaveURL("/receive")
})

test("two payments at my code at the same moment are both said", async ({
  page,
}) => {
  const { arrive, ask } = await openCode(page, {})
  arrive({ person: "لمى حداد" })
  const { id } = arrive()
  await ask(HOME_ASKS_MS)

  await expect(page).toHaveURL(`/activity/${id}`)
  await expect(title(page)).toHaveText(new RegExp(YAZAN))
  await expect(message(page)).toContainText("لمى حداد")
})

test("whoever has seen the money on Home meanwhile isn't taken to its page as well", async ({
  page,
}) => {
  const { arrive, ask } = await openCode(page, {})
  const { id } = arrive()
  const address = `**/api/v1/payments/${id}`
  let answer = () => {}
  const slowly = new Promise<void>((resolve) => (answer = resolve))
  await page.route(address, async (route) => {
    await slowly
    await route.fallback()
  })
  const asking = page.waitForRequest(address)
  await ask(HOME_ASKS_MS)
  await asking

  await page.getByRole("link", { name: "الرئيسية" }).tap()
  await expect(heard(page)).toHaveCount(1)
  await page.getByRole("link", { name: "استلام" }).tap()
  await expect(myCode(page)).toBeVisible()
  const answered = page.waitForResponse(address)
  answer()
  await (await answered).finished()
  await settle(page)

  await expect(page).toHaveURL("/receive")
  await expect(myCode(page)).toBeVisible()
})

test("while somebody scans, a message waits until they are done", async ({
  page,
}) => {
  const ready = await prepare(page, {})
  await withAccounts(page)
  await page.goto("/scan")
  await expect.poll(() => ready.asked.times).toBe(1)
  ready.arrive()
  await ready.ask()
  await expect(message(page)).toHaveCount(0)

  await page.getByRole("link", { name: "ملفي" }).tap()

  await expect(message(page)).toContainText(YAZAN)
})
