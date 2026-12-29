import { expect, type Page } from "@playwright/test"
import type {
  MoneyBackResponse,
  PaymentDetails,
} from "../../apps/payzo/src/shared/api/generated/model"
import { signUp } from "../customer.ts"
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
  drawnOn,
  goesBack,
  idOf,
  noteDrawn,
  rightAfter,
  STATES,
  withArrivals,
  withPayments,
  written,
} from "../payments.ts"
import { sendBack } from "../test-bank.ts"

// Money of a payment that had arrived went back later. The payment stays completed, and nothing in the app says "it's there" any more. What an
// open app says about it at that moment is in arrivals.spec.ts, and in arrivals-push.spec.ts together with the notification.

const main = (page: Page) => page.getByRole("main")
/** The payments in a list, on Home and in Activity. */
const rows = (page: Page, person: string | RegExp) =>
  main(page).getByRole("link", { name: person })
const sheet = (page: Page) => page.getByRole("dialog")
const receipt = (page: Page) => sheet(page).getByRole("img")

const speak = (page: Page, language: "ar" | "en") =>
  page.addInitScript((settings) => {
    localStorage.setItem("payzo.preferences", settings)
  }, JSON.stringify({ language }))

/** What one of the two people reads on the page. */
type Words = {
  /** The largest line. */
  title: string
  /** The sentence below it. */
  where: string
  /** What it says about the day. */
  day: string
  why?: string
  whatToDo?: string
}
const ALL_BACK: Record<"ar" | "en", Words> = {
  ar: {
    title: "عادت إليك",
    where: "المبلغ كله في حسابك من جديد.",
    day: "عادت",
    why: "لم يذكر البنك سبباً واضحاً.",
    whatToDo: "اسأل لمى حداد قبل أن ترسل مرة أخرى.",
  },
  en: {
    title: "It came back",
    where: "All of it is in your account again.",
    day: "It came back",
    why: "The bank didn’t give a clear reason.",
    whatToDo: "Ask لمى حداد before you send it again.",
  },
}
const NOT_USABLE = {
  ar: {
    why: "أحد الحسابين لا يقبل الدفعات الآن.",
    whatToDo: "اسأل لمى حداد، أو اسأل بنكك.",
  },
  en: {
    why: "One of the two accounts can’t be used for payments now.",
    whatToDo: "Ask لمى حداد, or ask your bank.",
  },
}
const PAGES: Record<string, Record<"ar" | "en", Words>> = {
  // This one came back before it had arrived. To whoever sent it that is the same.
  returned: ALL_BACK,
  "returned because of an account": {
    ar: { ...ALL_BACK.ar, ...NOT_USABLE.ar },
    en: { ...ALL_BACK.en, ...NOT_USABLE.en },
  },
  "all back": ALL_BACK,
  "partly back": {
    ar: {
      title: "عادت إليك 300 ليرة",
      where:
        "كنت قد أرسلت 750 ليرة إلى لمى حداد. هذا جزء منها، وهو في حسابك من جديد.",
      day: "عادت",
      ...NOT_USABLE.ar,
    },
    en: {
      title: "300 lira came back to you",
      where:
        "You had sent 750 lira to لمى حداد. This is a part of it, and it is in your account again.",
      day: "It came back",
      ...NOT_USABLE.en,
    },
  },
  "partly gone again": {
    ar: {
      title: "عادت 234,567.50 ليرة من حسابك إلى المرسل",
      where: "كانت قد وصلتك 1,234,567.89 ليرة من لمى حداد، وهذا جزء منها.",
      day: "عادت",
    },
    en: {
      title: "234,567.50 lira left your account again",
      where:
        "You had got 1,234,567.89 lira from لمى حداد. This part of it went back to the sender.",
      day: "It went back",
    },
  },
  "all gone again": {
    ar: {
      title: "عادت من حسابك إلى المرسل",
      where: "كانت قد وصلتك من لمى حداد، وعاد المبلغ كله.",
      day: "عادت",
    },
    en: {
      title: "It left your account again",
      where: "You had got it from لمى حداد. All of it went back to the sender.",
      day: "It went back",
    },
  },
}
/** What nobody may read there: who has the money now, what is left of it, or who sent it back. Only the person's own bank has spoken. */
const NEVER =
  /البنك الآخر|المال عند|The other bank|has the money|\D450\D|1,000,000|It’s there|You got it/

for (const [state, words] of Object.entries(PAGES))
  test(`the page of a payment that is ${state} says what came back or left, and why only to whoever sent it`, async ({
    page,
  }) => {
    await signUp(page)
    await withPayments(page, STATES[state]!)
    for (const language of ["ar", "en"] as const) {
      const { title: says, where, day, why, whatToDo } = words[language]
      await speak(page, language)
      await page.goto(`/activity/${idOf(0)}`)

      await expect(title(page)).toHaveText(written(says))
      await expect(main(page)).toContainText(written(where))
      await expect(main(page)).not.toContainText(NEVER)
      // The sentence says how much it was altogether, so whoever listens doesn't hear that once more.
      const [whole] = /\d[\d,.]*\d/.exec(where) ?? []
      if (whole)
        expect((await main(page).textContent())!.split(whole)).toHaveLength(2)
      await expect(page.locator("[data-seated]")).toHaveCount(0)
      await expect(
        main(page).getByRole("definition").nth(1),
        "the last time that something came back",
      ).toHaveText(/\d:\d\d/)
      await expect(main(page).getByRole("term").nth(1)).toHaveText(day)
      if (why) {
        await expect(main(page)).toContainText(why)
        await expect(main(page)).toContainText(whatToDo!)
      } else
        await expect(main(page)).not.toContainText(
          /أحد الحسابين|سبباً|accounts can’t|reason|اسأل|Ask/,
        )
    }
  })

test("without a reason that helps, a part that came back asks nobody to do anything", async ({
  page,
}) => {
  await signUp(page)
  await withPayments(page, { ...STATES["partly back"]!, reason: "other" })
  await page.goto(`/activity/${idOf(0)}`)

  await expect(main(page)).toContainText("لم يذكر البنك سبباً واضحاً.")
  await expect(main(page)).not.toContainText("اسأل")
})

test("the picture has only what came back, and the money that left again is on its way and not with the sender", async ({
  page,
}) => {
  await signUp(page)
  await withPayments(
    page,
    STATES["partly back"]!,
    STATES["partly gone again"]!,
    STATES["all gone again"]!,
  )
  for (const [place, ball, amount] of [
    [0, "mine", "300 ل.س"],
    [1, "going", "234,567.50 ل.س"],
    [2, "going", "750 ل.س"],
  ] as const) {
    await page.goto(`/activity/${idOf(place)}`)
    await expect(page.locator("[data-ball]")).toHaveAttribute("data-ball", ball)
    await expect(
      page.locator("[data-rail]").locator("[data-slot=amount]"),
    ).toHaveText(amount)
  }
})

test("a payment that somebody has just sent and that came back in part shows no money that has arrived", async ({
  page,
}) => {
  await rightAfter(page, { ...STATES["partly back"]!, amount: 150_000 })

  await expect(title(page)).toHaveText(written("عادت إليك 300 ليرة"))
  await expect(page.locator("[data-seated]")).toHaveCount(0)
  // Whoever listens hears both amounts, each in its sentence.
  await expect(
    page.getByRole("status").filter({ hasText: "عادت إليك" }),
  ).toHaveText(
    written(
      "عادت إليك 300 ليرة. كنت قد أرسلت 1,500 ليرة إلى لمى حداد. هذا جزء منها، وهو في حسابك من جديد.",
    ),
  )
  await page.getByRole("link", { name: "تم", exact: true }).tap()
  await expect(page).toHaveURL("/")
})

/**
 * Somebody has the page of a payment that has arrived open, and money goes back. The app asks every 15 seconds there.
 * @param before So much had gone back already.
 */
async function openPage(page: Page, direction: "in" | "out", before = 0) {
  await signUp(page)
  await page.clock.install()
  const payments = await withPayments(page, { direction, amount: 75_000 })
  const parts: MoneyBackResponse[] = []
  if (before) goesBack(payments[0]!, before, parts)
  const asked = await withArrivals(page, payments, parts)
  await page.goto(`/activity/${idOf(0)}`)
  await expect(title(page)).toHaveText(before ? /^عادت/ : /^وصلت/)
  await expect.poll(() => asked.times).toBeGreaterThan(0)
  return {
    goesBack: async (amount: number) => {
      goesBack(payments[0]!, amount, parts)
      const { times } = asked
      await page.clock.fastForward(15_000)
      await expect.poll(() => asked.times).toBeGreaterThan(times)
    },
  }
}

for (const [who, direction, first, second, all] of [
  ["sent it", "out", "عادت إليك 300 ليرة", "عادت إليك 400 ليرة", "عادت إليك"],
  [
    "had got it",
    "in",
    "عادت 300 ليرة من حسابك إلى المرسل",
    "عادت 400 ليرة من حسابك إلى المرسل",
    "عادت من حسابك إلى المرسل",
  ],
] as const)
  test(`the open page of whoever ${who} changes with each part, and a screen reader hears it`, async ({
    page,
  }) => {
    const open = await openPage(page, direction)
    const heard = (words: string) =>
      page
        .getByRole("status")
        .filter({ hasText: new RegExp(`^${written(words)}$`) })

    for (const [amount, says] of [
      [30_000, first],
      [10_000, second],
      [35_000, all],
    ] as const) {
      await open.goesBack(amount)
      await expect(title(page)).toHaveText(written(says))
      await expect(heard(says)).toHaveCount(1)
      await expect(page.locator("[data-seated]")).toHaveCount(0)
      // The page says it already.
      await expect(page.locator("[data-slot=message]")).toHaveCount(0)
    }
  })

test("whoever opens the page after the first part hears of the next one too, and nothing before that", async ({
  page,
}) => {
  const open = await openPage(page, "out", 30_000)
  const heard = page.getByRole("status").filter({ hasText: "عادت" })
  await expect(heard).toHaveCount(0) // the page itself has just said it

  await open.goesBack(10_000)

  await expect(title(page)).toHaveText(written("عادت إليك 400 ليرة"))
  await expect(heard).toHaveText(written("عادت إليك 400 ليرة"))
})

/** From now on nobody gets an answer about this payment, until the test gives them back. */
async function loseAnswers(page: Page) {
  const lost = { isOver: false }
  await page.route(`**/api/v1/payments/${idOf(0)}`, (route) =>
    lost.isOver ? route.fallback() : route.abort(),
  )
  return lost
}

test("if the open page doesn't get its answer when a part goes back, the small message says it, and the page as soon as it can", async ({
  page,
}) => {
  const open = await openPage(page, "out")
  const lost = await loseAnswers(page)

  await open.goesBack(30_000)
  const message = page.locator("[data-slot=message]")
  await expect(message).toContainText(written("عادت إليك، من أصل 750 ليرة"))
  await expect(title(page)).toHaveText("وصلت")

  lost.isOver = true
  await page.clock.fastForward(30_000)
  await expect(title(page)).toHaveText(written("عادت إليك 300 ليرة"))
})

test("if an open receipt doesn't get its answer when a part goes back, it asks again by itself", async ({
  page,
}) => {
  const open = await openPage(page, "out")
  await button(page, "مشاركة الإيصال").tap()
  await expect(receipt(page)).toHaveAccessibleName(/\. وصلت\. 750/)
  const lost = await loseAnswers(page)
  const isLost = page.waitForEvent("requestfailed")
  await open.goesBack(30_000)
  await isLost // the page counts from here until it asks again

  lost.isOver = true
  await page.clock.fastForward(30_000)

  await expect(receipt(page)).toHaveAccessibleName(/عاد جزء منها/)
})

test("a part that goes back while the page opens is there soon after, although it is no news", async ({
  page,
}) => {
  await signUp(page)
  await page.clock.install()
  const payments = await withPayments(page, { amount: 75_000 })
  const before = structuredClone(payments[0])
  const parts: MoneyBackResponse[] = []
  goesBack(payments[0]!, 30_000, parts)
  const asked = await withArrivals(page, payments, parts)
  // The page has asked a moment before that.
  await page.route(
    `**/api/v1/payments/${idOf(0)}`,
    (route) => route.fulfill({ json: before }),
    { times: 1 },
  )
  await page.goto(`/activity/${idOf(0)}`)
  await expect(title(page)).toHaveText("وصلت")
  await expect.poll(() => asked.times).toBe(1)

  await page.clock.fastForward(30_000)

  await expect(title(page)).toHaveText(written("عادت إليك 300 ليرة"))
})

test("whoever has seen the page before never reads there again that the money is with the other one", async ({
  page,
}) => {
  const open = await openPage(page, "out")
  await page.getByRole("link", { name: "رجوع" }).tap()
  await expect(title(page)).toHaveText("الحركات")
  await open.goesBack(30_000)
  const { promise: answer, resolve } = Promise.withResolvers<undefined>()
  await page.route(`**/api/v1/payments/${idOf(0)}`, async (route) => {
    await answer
    await route.fallback()
  })

  await page.locator("[data-slot=message]").tap()

  await expect(page).toHaveURL(`/activity/${idOf(0)}`)
  await expect(title(page)).toHaveCount(0) // nothing is known yet, and what was there before doesn't count
  resolve(undefined)
  await expect(title(page)).toHaveText(written("عادت إليك 300 ليرة"))
})

test("in a list each payment stays one row in its place, which says what came back of it", async ({
  page,
}) => {
  await withBank(page)
  await withPayments(
    page,
    { person: "هدى سلوم" },
    STATES["partly back"]!,
    STATES["partly gone again"]!,
    STATES["all back"]!,
    STATES["all gone again"]!,
  )
  const all = rows(page, /لمى حداد|هدى سلوم/)
  for (const path of ["/activity", "/"]) {
    await page.goto(path)
    await expect(all).toHaveCount(5)
    await expect(all.first()).toContainText("هدى سلوم")
    for (const [row, says, amount] of [
      [1, "عادت إليك 300 ليرة", /−750 ل\.س/],
      [2, "عادت 234,567.50 ليرة إلى المرسل", /\+1,234,567\.89 ل\.س/],
      // As for a payment that came back before it had arrived: nothing has moved in the end.
      [3, "عادت إليك", /^750 ل\.س/],
      [4, "عادت إلى المرسل", /^750 ل\.س/],
    ] as const) {
      const one = all.nth(row)
      await expect(one).toContainText(written(says))
      await expect(one.locator("[data-slot=amount]")).toHaveText(amount)
      await expect(one).not.toContainText(/وصلت|450/)
    }
  }

  await speak(page, "en")
  await page.goto("/activity")
  await expect(all.nth(1)).toContainText(written("300 lira came back"))
  await expect(all.nth(2)).toContainText(written("234,567.50 lira went back"))
})

test("the receipt says on the picture that a part came back, how much and when", async ({
  page,
}) => {
  await signUp(page)
  await noteDrawn(page)
  await withPayments(page, {
    ...STATES["partly back"]!,
    ...{ at: "2026-12-20T07:31:00Z", backAt: "2026-12-23T15:05:00Z" },
  })
  for (const [language, share, name, lines] of [
    [
      "ar",
      "مشاركة الإيصال",
      /^أموال تجريبية\. عاد جزء منها\. كانت قد وصلت كلها\. 750 ل\.س\. إلى: لمى حداد\. من: رامي الخطيب\. متى: 20 كانون الأول 2026، 10:31\. عاد منها: 300 ل\.س حتى 23 كانون الأول 2026، 18:05\. رقم العملية: /,
      ["عاد جزء منها", "كانت قد وصلت كلها.", "عاد منها"],
    ],
    [
      "en",
      "Share receipt",
      /^Test money\. A part of it came back\. All of it had arrived\. 750 SYP\. To: لمى حداد\. From: رامي الخطيب\. When: [^:]+:31\. Came back: 300 SYP until [^:]+:05\. Payment no\.: /,
      ["A part of it came back", "All of it had arrived.", "Came back"],
    ],
  ] as const) {
    await speak(page, language)
    await page.goto(`/activity/${idOf(0)}`)
    await button(page, share).tap()

    await expect(receipt(page)).toHaveAccessibleName(name)
    // Whoever gets the picture reads all of it too.
    await expect.poll(() => drawnOn(page)).not.toHaveLength(0)
    const drawn = await drawnOn(page)
    expect(drawn.filter(({ fits }) => !fits)).toEqual([])
    const texts = drawn.map(({ text }) => text)
    for (const line of lines) expect(texts).toContain(line)
    expect(texts, "the check mark is for money that is there").not.toContain(
      "✓",
    )
  }
})

test("a receipt that is open when money comes back is drawn again, and goes once all of it is back", async ({
  page,
}) => {
  await noteDrawn(page)
  const open = await openPage(page, "out")
  await button(page, "مشاركة الإيصال").tap()
  await expect(receipt(page)).toHaveAccessibleName(/\. وصلت\. 750/)
  await expect
    .poll(async () => (await drawnOn(page)).map(({ text }) => text))
    .toContain("✓")
  const save = button(page, "حفظ الصورة")
  await save.focus()

  await open.goesBack(30_000)
  await expect(receipt(page)).toHaveAccessibleName(/عاد جزء منها/)
  await expect
    .poll(async () => (await drawnOn(page)).map(({ text }) => text))
    .toContain("عاد جزء منها")
  // The page behind it can't be heard now, so the sheet says it. And whoever uses the keyboard stays where they were.
  await expect(sheet(page).getByRole("status")).toHaveText(
    written("عادت إليك 300 ليرة"),
  )
  await expect(save).toBeFocused()

  await open.goesBack(45_000)
  await expect(sheet(page)).toHaveCount(0)
  await expect(main(page)).toBeFocused()
  await expect(title(page)).toHaveText("عادت إليك")
  await expect(button(page, "مشاركة الإيصال")).toHaveCount(0)
})

/** What each of the two people's own bank has said so far about money that went back, in hundredths. Null is nothing. */
async function halvesOf(id: string, payer: Page, recipient: Page) {
  const backAt = async (page: Page) => {
    const answer = await page.request.get(`/api/v1/payments/${id}`)
    await expect(answer).toBeOK()
    const { amountBack } = (await answer.json()) as PaymentDetails
    return amountBack
  }
  return { payer: await backAt(payer), recipient: await backAt(recipient) }
}

test("two people: a part of what had arrived goes back, and each reads it in the app", async ({
  page,
  browser,
}) => {
  // Payzo asks both banks again a minute after one of them has spoken. That is three times as long, and still less than the app needs to lock.
  test.setTimeout(300_000)
  const payer = await withBank(page)
  const recipient = await somebodyElse(browser)
  const id = await payQuietly(page, recipient.number, 75_000)
  await page.goto(`/activity/${id}`)
  await expect(title(page)).toHaveText("وصلت")
  await recipient.page.goto("/")
  const row = rows(recipient.page, payer.name)
  await expect(row).toContainText("+750")

  sendBack(id, 300)

  await expect
    .poll(() => halvesOf(id, page, recipient.page), {
      message: "which bank has said that 300 of the 750 lira went back",
      timeout: 180_000,
      intervals: [2_000],
    })
    .toEqual({ payer: 30_000, recipient: 30_000 })

  // Both have the app open, and it asks by itself.
  await expect(title(page)).toHaveText(written("عادت إليك 300 ليرة"), {
    timeout: 30_000,
  })
  await expect(main(page)).toContainText(
    written(
      `كنت قد أرسلت 750 ليرة إلى ${recipient.name}. هذا جزء منها، وهو في حسابك من جديد.`,
    ),
  )
  await expect(main(page)).toContainText("أحد الحسابين لا يقبل الدفعات الآن.")
  await expect(row).toContainText(written("عادت 300 ليرة إلى المرسل"), {
    timeout: 30_000,
  })
  await expect(recipient.page.locator("[data-slot=amount]").first()).toHaveText(
    "250,450 ل.س",
    { timeout: 15_000 },
  )
  await row.tap()
  await expect(title(recipient.page)).toHaveText(
    written("عادت 300 ليرة من حسابك إلى المرسل"),
  )
  await expect(main(recipient.page)).toContainText(
    written(`كانت قد وصلتك 750 ليرة من ${payer.name}، وهذا جزء منها.`),
  )
  expect([await balanceOf(page), await balanceOf(recipient.page)]).toEqual([
    24_955_000, 25_045_000,
  ])
  await recipient.page.close()
})
