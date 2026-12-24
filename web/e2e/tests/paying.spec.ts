import { expect, type Page, type Route } from "@playwright/test"
import {
  endPinPause,
  lockOnServer,
  newNumber,
  PIN,
  refuse,
  signIn,
  tapPin,
  waitUntilLocked,
} from "../customer.ts"
import {
  accountsOf,
  balanceOf,
  button,
  choosePerson,
  CLOUD,
  giveMoney,
  endsWith,
  JASMINE,
  payQuietly,
  pinIsWanted,
  paymentsOf,
  prepare,
  takeMoney,
  tapKeys,
  tellBankOf,
  test,
  title,
  upToPin,
  withBank,
} from "../paying.ts"

// The way to a payment, with the real server and the real test bank. journeys.spec.ts has the usual way, from one phone to
// another. unanswered.spec.ts has what goes wrong between the tap and the answer.

const PAY = "**/api/v1/payments"
/** A screen reader hears that the button is off, so Playwright would wait. People can press it all the same, to read why. */
const TOO_EARLY = { force: true }
const SEARCH = "**/api/v1/recipients/search"
const ACCOUNTS = "**/api/v1/linked-accounts"
const alert = (page: Page) => page.getByRole("alert")
const amounts = (page: Page) => page.getByRole("main").locator("output")
const sheet = (page: Page) => page.getByRole("dialog")

test("a bank that refuses says why, and the way on leads to another account with everything filled in", async ({
  page,
  other,
}) => {
  const me = await withBank(page, [JASMINE, CLOUD])
  takeMoney(me, 240_000)
  await page.reload()
  await choosePerson(page, other)

  await tapKeys(page, "10000.5")
  // Only a hint: the bank decides, and not the app.
  await expect(alert(page)).toHaveText(`أكثر من رصيدك في ${JASMINE}`)
  await page.getByRole("link", { name: "أضف ملاحظة" }).tap()
  await page.getByRole("textbox").fill("إيجار")
  await button(page, "حفظ").tap()
  await button(page, "متابعة").tap()
  await pinIsWanted(page)
  await tapPin(page)

  await endsWith(page, "لم تُرسل")
  await expect(page.getByText("المال ما زال في حسابك.")).toBeVisible()
  await expect(page.getByRole("main")).toContainText(
    `رصيدك في ${JASMINE} لا يكفي.`,
  )
  await expect(button(page, "مشاركة الإيصال")).toBeHidden()
  expect(await balanceOf(page)).toBe(1_000_000)

  await page.getByRole("link", { name: "من حساب آخر" }).tap()
  await expect(title(page)).toContainText(other.name)
  await expect(amounts(page)).toContainText("10,000.50")
  await expect(page.getByRole("link", { name: "إيجار" })).toBeVisible()
  await expect(
    page.getByRole("button", { name: "غيّر الحساب الذي ترسل منه" }),
  ).toContainText(CLOUD)
  await button(page, "حذف آخر رقم").tap()
  await button(page, "حذف آخر رقم").tap()
  await button(page, "متابعة").tap()
  await expect(page.getByText(`من حسابك في ${CLOUD}`)).toBeVisible()
  await tapPin(page)

  await endsWith(page, "وصلت!")
  expect(await balanceOf(page)).toBe(1_000_000) // that of the first account, still
})

test("more than the bank moves in a day is the bank's limit, and says so", async ({
  page,
  other,
}) => {
  const me = await withBank(page)
  // The bank lets 250,000 go in a day, and another app has taken most of that already.
  giveMoney(me, 10_000)
  takeMoney(me, 220_000, { byAnotherApp: true })
  await page.reload()
  await expect(page.getByText("40,000 ل.س")).toBeVisible()
  await upToPin(page, other, "35000")
  await tapPin(page)

  await endsWith(page, "لم تُرسل")
  await expect(page.getByRole("main")).toContainText(
    `هذا أكثر مما يسمح به ${JASMINE}.هذا حدّ البنك، وليس حدّ بايزو.`,
  )
  await page.getByRole("link", { name: "غيّر المبلغ" }).tap()
  await expect(title(page)).toContainText(other.name)
  await expect(amounts(page)).toContainText("35,000")
  expect(await balanceOf(page)).toBe(4_000_000)
})

test("more than Payzo lets anybody send in a day is no error of ours, and nothing is prepared", async ({
  page,
  other,
}) => {
  const says = "هذا أكثر مما تستطيع إرساله الآن. غيّر المبلغ."
  await withBank(page)
  await choosePerson(page, other)
  await tapKeys(page, "50001")
  await button(page, "متابعة").tap()

  await expect(alert(page)).toHaveText(says)
  await expect(amounts(page)).toContainText("50,001")
  for (let i = 0; i < 4; i++) await button(page, "حذف آخر رقم").tap()
  await expect(alert(page)).toBeHidden()
  await button(page, "متابعة").tap()
  await pinIsWanted(page)

  // The limit can also be used up in between, on another phone.
  await page.route(PAY, (route) => refuse(route, 409, "over-limit"))
  await tapPin(page)
  await expect(alert(page)).toHaveText(says)
  await page.locator("header").getByRole("link").tap()
  await expect(amounts(page)).toContainText("5")
  expect(await paymentsOf(page)).toEqual([])
})

test("while the bank says nothing, nobody reads that the money left or arrived, or can pay it twice", async ({
  page,
  other,
}) => {
  test.slow() // the bank takes its time
  const me = await withBank(page)
  await upToPin(page, other, "1000")
  tellBankOf(me, { isSilent: true })
  const pad = page.getByRole("group", { name: "اكتب رقمك السري" })
  await pad.evaluate((it) => (it.dataset.same = "yes"))
  const isAccepted = page.waitForResponse(PAY)

  await tapPin(page)

  await expect(page.getByText("نسأل البنك…").first()).toBeVisible()
  await expect(page.getByRole("link")).toHaveCount(0) // no way back into what was approved
  // When the server has taken it, nothing jumps: it is still the same pad, and whoever uses a keyboard is where they were.
  await isAccepted
  await expect.poll(() => paymentsOf(page)).toHaveLength(1)
  await expect(pad).toHaveAttribute("data-same", "yes")
  await expect(button(page, "6")).toBeFocused()
  await expect(title(page)).toHaveText("ما زلنا نسأل البنك", {
    timeout: 20_000,
  })
  // What a screen reader says at that moment.
  await expect(
    page.getByRole("status").filter({ hasText: "ما زلنا نسأل البنك" }),
  ).toHaveText(new RegExp(`1,000.* ليرة، إلى ${other.name}$`))
  await expect(
    page.getByText("لا نعرف بعد إن خرج المال من حسابك."),
  ).toBeVisible()
  await expect(page.getByText("لا تدفع مرة أخرى.")).toBeVisible()
  await expect(button(page, "مشاركة الإيصال")).toBeHidden()

  await page.getByRole("link", { name: "تم", exact: true }).tap()
  const row = page.getByRole("link", { name: other.name })
  await expect(row).toContainText("نسأل البنك")
  await expect(row).not.toContainText(/[+−-]1,000/) // nobody knows whether it moved

  // The same amount again: the server doesn't let that happen, so there is no button for it.
  await choosePerson(page, other)
  await tapKeys(page, "1000")
  await button(page, "متابعة").tap()
  await expect(sheet(page)).toContainText("انتظر الدفعة الأولى")
  await expect(button(page, "نعم، ادفع مرة أخرى")).toBeHidden()
  await sheet(page).getByRole("link", { name: "افتح الدفعة الأولى" }).tap()
  await expect(title(page)).toHaveText("ما زلنا نسأل البنك")

  // It had paid all the time. Payzo hears of it with one of its next questions, and later it asks only once a minute.
  tellBankOf(me, {})
  await expect(title(page)).toHaveText("وصلت", { timeout: 70_000 })
  expect(await paymentsOf(page)).toHaveLength(1)
  expect(await balanceOf(page)).toBe(24_900_000)
})

test("a phone that locks while the bank is asked opens again with the truth", async ({
  page,
  other,
}) => {
  const me = await withBank(page)
  await upToPin(page, other, "1000")
  tellBankOf(me, { isSilent: true })
  await tapPin(page)
  await expect(page.getByText("نسأل البنك…").first()).toBeVisible()

  lockOnServer(me.number)
  const lockScreen = page.getByRole("heading", { name: "لفتح بايزو" })
  await expect(lockScreen).toBeVisible()
  await expect(page.getByText(other.name)).toHaveCount(0)
  await tapPin(page)

  await expect(lockScreen).toBeHidden()
  await expect(page).toHaveURL(/\/pay\/approve\//)
  tellBankOf(me, {})
  await endsWith(page, /^وصلت!?$/)
  expect(await paymentsOf(page)).toHaveLength(1)
})

test("each wrong PIN says how many tries are left, and after the last one a new PIN is the way on", async ({
  page,
  other,
}) => {
  const me = await withBank(page)
  await upToPin(page, other, "1000")

  for (const left of ["4 محاولات", "3 محاولات", "محاولتان", "محاولة واحدة"]) {
    await tapPin(page, "135790")
    await expect(alert(page)).toHaveText(
      `الرقم السري غير صحيح. بقيت لك ${left}.`,
    )
    await expect(title(page)).toContainText(other.name) // still the same payment
  }
  await tapPin(page, "135790")

  await expect(title(page)).toHaveText("أوقفنا الدفع")
  await expect(page.getByRole("main")).toContainText("لم يُرسل شيء")
  expect(await paymentsOf(page)).toEqual([])
  // Every way to a payment says the same at once, and nobody goes through all the steps in vain.
  await page.goto("/")
  await page.getByRole("link", { name: "إرسال", exact: true }).tap()
  await expect(title(page)).toHaveText("أوقفنا الدفع")

  await page.getByRole("link", { name: "اختر رقماً سرياً جديداً" }).tap()
  await tapPin(page, PIN)
  await expect(alert(page)).toContainText("سجّل خروجك") // five are all that this phone has
  endPinPause(me.number) // it lasts 15 minutes, everywhere
  await page.context().clearCookies()
  await signIn(page, me.number)
  await page.goto("/pay")
  await expect(title(page)).toHaveText("أوقفنا الدفع") // still
  await page.getByRole("link", { name: "اختر رقماً سرياً جديداً" }).tap()
  await tapPin(page, PIN)
  await expect(title(page)).toHaveText("اختر رقماً سرياً جديداً")
  await tapPin(page, "730264")
  await expect(title(page)).toHaveText("أعد كتابة الرقم السري")
  await tapPin(page, "730264")
  await expect(title(page)).toHaveText("تغيّر رقمك السري")

  await page.goto("/pay")
  await expect(title(page)).toHaveText("لمن ترسل؟")
})

test("the same amount to the same person is asked about first, and the strong answer is no", async ({
  page,
  other,
}) => {
  await withBank(page)
  await payQuietly(page, other.number, 100_000)
  await page.goto("/pay")
  await page.getByRole("link", { name: other.name }).tap()
  await expect(amounts(page)).toContainText("0") // another payment, so another amount
  await tapKeys(page, "1000")

  await button(page, "متابعة").tap()
  await expect(sheet(page)).toHaveAccessibleName("دفعت هذا المبلغ قبل قليل")
  await expect(sheet(page)).toContainText("هل تدفع مرة أخرى؟")
  await expect(sheet(page).getByRole("listitem")).toContainText(other.name)
  await button(page, "لا، مرة واحدة تكفي").tap()
  await expect(sheet(page)).toBeHidden()
  await expect(amounts(page)).toContainText("1,000")
  expect(await paymentsOf(page)).toHaveLength(1)

  await button(page, "متابعة").tap()
  await button(page, "نعم، ادفع مرة أخرى").tap()
  await pinIsWanted(page)
  await tapPin(page)
  await endsWith(page, "وصلت!")
  expect(await paymentsOf(page)).toHaveLength(2)

  // An address that was kept, of a payment that is waiting for this question: the question comes first there too.
  await page.goto("/pay")
  await page.getByRole("link", { name: other.name }).tap()
  await tapKeys(page, "1000")
  await button(page, "متابعة").tap()
  await button(page, "نعم، ادفع مرة أخرى").tap()
  await pinIsWanted(page)
  await page.reload()
  await expect(sheet(page)).toBeVisible()
})

test.describe("while the code of the page with the PIN doesn't come", () => {
  test.use({ serviceWorkers: "block" }) // it would answer in place of `page.route`

  test("only that page says that nobody knows, and the amount is still there on the way back", async ({
    page,
    other,
  }) => {
    await withBank(page)
    await page.route(/\/assets\/pay_\.approve[\w.-]*\.js/, (route) =>
      route.abort(),
    )
    await choosePerson(page, other)
    await tapKeys(page, "100")
    await button(page, "متابعة").tap()
    await expect(title(page)).toHaveText("لا نعرف إن أُرسلت الدفعة")

    await page.goBack()

    await expect(page).toHaveURL("/pay/amount")
    await expect(button(page, "متابعة")).toBeVisible()
    await expect(amounts(page)).toContainText("100")
    await expect(page.getByRole("main")).not.toContainText("لا تدفع مرة أخرى")
  })
})

test.describe("while the question about the same payment isn't there yet", () => {
  test.use({ serviceWorkers: "block" }) // it would answer in place of `page.route`

  test("no PIN is taken, also if its file never comes, and then one tap asks for it again", async ({
    page,
    other,
  }) => {
    await withBank(page)
    await payQuietly(page, other.number, 100_000)
    const file = /\/assets\/same-payment-[\w-]{8}\.js/
    const pad = page.getByRole("group", { name: "اكتب رقمك السري" })
    let arrives = () => {}
    const wait = new Promise<void>((resolve) => (arrives = resolve))
    await page.route(file, async (route) => {
      await wait
      await route.continue()
    })
    await page.goto(
      `/pay/approve/${await prepare(page, other.number, 100_000)}`,
    )

    await expect(title(page)).toContainText(other.name)
    await expect(pad).toHaveCount(0)
    arrives()
    await expect(sheet(page)).toBeVisible()
    await expect(pad).toHaveCount(0)

    await page.unroute(file)
    await page.route(file, (route) => route.abort())
    await page.reload()
    await expect(alert(page)).toBeVisible()
    await expect(pad).toHaveCount(0)
    await page.unroute(file)
    await button(page, "حاول مرة أخرى").tap()
    await expect(sheet(page)).toBeVisible()
    await button(page, "نعم، ادفع مرة أخرى").tap()
    await pinIsWanted(page)
  })

  test("what somebody has typed survives a part of the page that doesn't come", async ({
    page,
    other,
  }) => {
    await withBank(page, [JASMINE, CLOUD])
    await payQuietly(page, other.number, 100_000)
    const files = /\/assets\/(same-payment|choose-account|sheet)-[\w-]{8}\.js/
    await page.route(files, (route) => route.abort())
    await page.goto("/")
    await choosePerson(page, other)
    await tapKeys(page, "1000")

    // Which account, and the question whether to pay the same again.
    for (const name of ["غيّر الحساب الذي ترسل منه", "متابعة"]) {
      await page.getByRole("button", { name }).tap()
      await expect(alert(page)).toContainText("حاول مرة أخرى")
      await expect(amounts(page)).toContainText("1,000")
      await expect(title(page)).toContainText(other.name)
    }

    await page.unroute(files)
    await button(page, "متابعة").tap()
    await expect(sheet(page)).toBeVisible()
  })
})

test("what was paid since a payment was prepared is asked about first, and the answer counts for a new one", async ({
  page,
  other,
}) => {
  await withBank(page)
  await upToPin(page, other, "1000")
  // Now and then this page asks how its payment stands. Here, whoever types is faster.
  await page.route("**/payment-intents/*", (route) => route.abort())
  await payQuietly(page, other.number, 100_000) // in another window
  await tapPin(page)

  await expect(page).toHaveURL("/pay/amount")
  await page.unrouteAll()
  await expect(alert(page)).toHaveText(
    "دفعت هذا المبلغ لهذا الشخص قبل قليل. تابع، وسنسألك إن كنت تريد الدفع مرة أخرى.",
  )
  await expect(amounts(page)).toContainText("1,000")
  expect(await paymentsOf(page)).toHaveLength(1)

  await button(page, "متابعة").tap()
  await expect(sheet(page)).toHaveAccessibleName("دفعت هذا المبلغ قبل قليل")
  await button(page, "نعم، ادفع مرة أخرى").tap()
  await pinIsWanted(page)
  await tapPin(page)
  await endsWith(page, "وصلت!")
  expect(await paymentsOf(page)).toHaveLength(2)
})

test("whoever sees the page with the PIN while the same is paid in another window is asked once, and types one PIN", async ({
  page,
  other,
}) => {
  await withBank(page)
  await page.clock.install()
  await page.goto("/")
  await upToPin(page, other, "1000")
  let approvals = 0
  page.on("request", (request) => {
    if (request.method() === "POST" && request.url().endsWith("/v1/payments"))
      approvals++
  })
  await payQuietly(page, other.number, 100_000)

  await page.clock.fastForward(10_000) // now the page asks how its payment stands
  await expect(page).toHaveURL("/pay/amount")
  await expect(alert(page)).toHaveText(
    "دفعت هذا المبلغ لهذا الشخص قبل قليل. تابع، وسنسألك إن كنت تريد الدفع مرة أخرى.",
  )
  expect(approvals).toBe(0)

  await button(page, "متابعة").tap()
  await button(page, "نعم، ادفع مرة أخرى").tap()
  await pinIsWanted(page)
  await tapPin(page)
  await endsWith(page, "وصلت!")
  expect(approvals).toBe(1)
  expect(await paymentsOf(page)).toHaveLength(2)
})

test("an account that is removed while its payment waits for the PIN says so, and without any other the way leads to a bank", async ({
  page,
  other,
}) => {
  await withBank(page, [JASMINE, CLOUD])
  const accounts = await accountsOf(page)
  /** As on another phone. */
  const remove = async (place: number, receiveAt?: string) => {
    const answer = await page.request.post("/api/v1/account-removals", {
      data: { account: accounts[place]!.id, receiveAt, pin: PIN },
    })
    await expect(answer).toBeOK()
  }
  const link = (name: string) => page.getByRole("link", { name, exact: true })
  await upToPin(page, other, "100")

  await remove(0, accounts[1]!.id)
  await tapPin(page)

  await expect(page).toHaveURL("/pay/amount")
  await expect(alert(page)).toHaveText(
    "لم يعد الحساب الذي كان هنا مرتبطاً. راجع الحساب الجديد، ثم تابع.",
  )
  await expect(page.getByRole("main")).toContainText(
    `${CLOUD}ينتهي بـ ${accounts[1]!.ending}`,
  )
  await expect(amounts(page)).toContainText("100")

  // The other one is at a bank from which Payzo doesn't pay now. There is no third.
  const intents = "**/api/v1/payment-intents"
  await page.route(intents, (route) =>
    refuse(route, 409, "bank-without-payments"),
  )
  await button(page, "متابعة").tap()
  await expect(alert(page)).toContainText("ادفع من حساب في بنك آخر.")
  await expect(link("اربط حساباً آخر")).toHaveAttribute("href", "/link")
  await expect(button(page, "متابعة")).toBeHidden()
  await expect(page.getByRole("main")).toBeFocused() // the button that they tapped is gone
  await page.unroute(intents)
  await tapKeys(page, "0") // another payment can be possible
  await expect(link("اربط حساباً آخر")).toBeHidden()

  // And then that one goes too.
  await remove(1)
  await button(page, "متابعة").tap()
  await expect(alert(page)).toHaveText(
    "لم يعد لديك حساب مرتبط. اربط حساباً لتدفع منه.",
  )
  await expect(amounts(page)).toContainText("1,000")
  await link("اربط حسابي").tap()
  await expect(page).toHaveURL("/link")
  expect(await paymentsOf(page)).toEqual([])
})

for (const [why, problem, says] of [
  [
    "took longer than two minutes",
    "intent-over",
    "مرّت أكثر من دقيقتين. راجع الدفعة، ثم تابع.",
  ],
  [
    "found that the recipient has another account now",
    "recipient-changed",
    "تغيّر الحساب الذي يستلم فيه هذا الشخص المال. تابع، ثم راجع الاسم.",
  ],
] as const)
  test(`whoever ${why} is back at the amount, with everything they typed`, async ({
    page,
    other,
  }) => {
    await withBank(page)
    await upToPin(page, other, "1250.5")
    await page.route(PAY, (route) => refuse(route, 409, problem))

    await tapPin(page)

    await expect(page).toHaveURL("/pay/amount")
    await expect(alert(page)).toHaveText(says)
    await expect(amounts(page)).toContainText("1,250.5")
    expect(await paymentsOf(page)).toEqual([])

    await page.unroute(PAY)
    await button(page, "متابعة").tap()
    await pinIsWanted(page)
    await tapPin(page)
    await endsWith(page, "وصلت!")
  })

test("when Payzo can't pay from one of the banks any more, or to it, the page says so, and leads back to where that can be changed", async ({
  page,
  other,
}) => {
  const bankStopped =
    "لا يستطيع بايزو الدفع من هذا البنك الآن. ادفع من حساب في بنك آخر."
  const cantReceive = "لا يستطيع هذا الشخص استلام المال الآن."
  const stopped = (route: Route) => refuse(route, 409, "bank-without-payments")
  await withBank(page, [JASMINE, CLOUD])
  await upToPin(page, other, "100")

  // Since this was prepared, somebody at Payzo has stopped the payments of the sender's bank.
  await page.route(PAY, stopped)
  await tapPin(page)
  await expect(page).toHaveURL("/pay/amount")
  await expect(alert(page)).toHaveText(bankStopped)
  await expect(amounts(page)).toContainText("100")
  await page.route("**/api/v1/payment-intents", stopped)
  await button(page, "متابعة").tap()
  await expect(alert(page)).toHaveText(bankStopped) // it says the same before anybody types a PIN
  await expect(button(page, "متابعة")).toBeVisible() // there is another bank, so nobody has to link one
  await page.unroute("**/api/v1/payment-intents")
  await page.getByRole("button", { name: "غيّر الحساب الذي ترسل منه" }).tap()
  await sheet(page).getByRole("button", { name: CLOUD }).tap()
  await expect(alert(page)).toBeHidden()

  // The same for the recipient's bank. Which one that is, is nobody's business.
  await button(page, "متابعة").tap()
  await pinIsWanted(page)
  await page.unroute(PAY)
  await page.route(PAY, (route) => refuse(route, 404, "not-on-payzo"))
  await tapPin(page)
  await expect(page).toHaveURL("/pay/amount")
  await expect(alert(page)).toHaveText(cantReceive)

  // After a reload, nobody knows what was typed. The page says why, and where to begin.
  await page.goto(`/pay/approve/${await prepare(page, other.number, 100_000)}`)
  await tapPin(page)
  await expect(title(page)).toHaveText("لم تعد هذه الدفعة هنا")
  await expect(page.getByRole("main")).toContainText(cantReceive)
  await expect(page.getByRole("link", { name: "لمن ترسل؟" })).toBeVisible()

  await page.unroute(PAY)
  await page.route(PAY, (route) => refuse(route, 404, "unknown-account"))
  await page.goto(`/pay/approve/${await prepare(page, other.number, 100_000)}`)
  await tapPin(page)
  await expect(page.getByRole("main")).toContainText(
    "لم يعد الحساب الذي اخترته مرتبطاً.",
  )
  await expect(page.getByRole("link", { name: "لمن ترسل؟" })).toBeVisible()
  expect(await paymentsOf(page)).toEqual([])
})

test("after a reload there is nothing to go back to, and the page says that this payment is over", async ({
  page,
  other,
}) => {
  await withBank(page)
  await page.goto(`/pay/approve/${await prepare(page, other.number, 100_000)}`)
  await page.route(PAY, (route) => refuse(route, 409, "intent-over"))
  await tapPin(page)

  await expect(title(page)).toHaveText("لم تعد هذه الدفعة هنا")
  expect(await paymentsOf(page)).toEqual([])
  await page.getByRole("link", { name: "لمن ترسل؟" }).tap()
  await expect(page).toHaveURL("/pay")
})

test("whatever a number leads to, the page says it, and what to do next", async ({
  page,
}) => {
  const me = await withBank(page)
  await page.goto("/pay/phone")
  const next = button(page, "متابعة")
  const status = page.getByRole("status")
  const field = page.getByRole("textbox", { name: "رقم الهاتف" })

  await next.tap(TOO_EARLY)
  await expect(status).toContainText(["اكتب رقم الهاتف أولاً."])
  await tapKeys(page, "094412")
  await next.tap(TOO_EARLY)
  await expect(status).toContainText(["ينقصه 4 أرقام."])
  for (let i = 0; i < 5; i++) await button(page, "حذف آخر رقم").tap()
  await tapKeys(page, "8")
  await expect(status).toContainText(["يجب أن يبدأ الرقم بـ 09."])
  await expect(page).toHaveURL("/pay/phone")

  // However somebody writes it, it is one number. And nobody can pay themselves.
  await field.fill(`+963 ${me.number}`)
  await expect(status).toContainText(["هذا رقمك أنت"])
  await field.fill("")

  const nobody = newNumber()
  await tapKeys(page, `0${nobody}`)
  await expect(status).toContainText(["ليس على بايزو بعد"])
  await expect(button(page, "أرسل دعوة")).toBeVisible()
  await expect(next).toBeHidden()

  // The next answer belongs to the next number.
  await button(page, "حذف آخر رقم").tap()
  await expect(page.getByText("ليس على بايزو بعد")).toBeHidden()
})

test("a number without an answer can be asked again, and the limit for looking people up says when it ends", async ({
  page,
  other,
}) => {
  await withBank(page)
  await page.goto("/pay/phone")
  await page.route(SEARCH, (route) => route.abort())
  await tapKeys(page, `0${other.number}`)
  await expect(page.getByText("تعذّر الاتصال ببايزو الآن")).toBeVisible()
  await expect(button(page, "متابعة")).toBeHidden()

  await page.unroute(SEARCH)
  await button(page, "حاول مرة أخرى").tap()
  await expect(page.getByRole("status").getByText(other.name)).toBeVisible()
  await expect(page.getByText("هل هذا من تقصده؟")).toBeVisible()

  await page.route(SEARCH, (route) =>
    route.fulfill({
      status: 429,
      contentType: "application/problem+json",
      headers: {
        "retry-after": "18000",
        "ratelimit-policy": '"people";q=20;w=86400',
      },
      json: { type: "/problems/too-many-people", title: "No", status: 429 },
    }),
  )
  await button(page, "حذف آخر رقم").tap()
  await tapKeys(page, String((Number(other.number.at(-1)) + 1) % 10))
  await expect(page.getByText("انتهى حدّ البحث لليوم")).toBeVisible()
  await expect(page.getByRole("main")).toContainText("بحثت اليوم عن 20 من")
  await button(page, "اختر ممن دفعت لهم").tap()
  await expect(page).toHaveURL("/pay")
})

test.describe("with a number that was copied somewhere", () => {
  test.use({ permissions: ["clipboard-read", "clipboard-write"] })

  test("one tap pastes it, in whatever form it was", async ({
    page,
    other,
  }) => {
    await withBank(page)
    await page.goto("/pay/phone")
    const { number, name } = other
    await page.evaluate(
      (text) => navigator.clipboard.writeText(text),
      `رقمي: 00963 ${number.slice(0, 3)}-${number.slice(3)}`,
    )

    await button(page, "لصق").tap()

    await expect(page.getByRole("status").getByText(name)).toBeVisible()

    // A number from another country, with and without its plus, and two in one text. Ten digits of each would be somebody's number
    // here. What can be a phone number stays as it was pasted, and nobody is looked up.
    const asked: string[] = []
    page.on("request", (request) => {
      if (request.url().endsWith("/recipients/search"))
        asked.push(request.url())
    })
    for (const [foreign, stays] of [
      ["+961 70 123 456", "+96170123456"],
      ["961 70 123 456", "96170123456"],
      [`0${number} / 0933123456`, ""],
    ] as const) {
      await button(page, "حذف آخر رقم").tap()
      await page.evaluate(
        (text) => navigator.clipboard.writeText(text),
        foreign,
      )
      await button(page, "لصق").tap()
      await expect(
        page.getByText("تأكد من الرقم. نحتاج إلى رقم هاتف محمول سوري."),
      ).toBeVisible()
      await expect(
        page.getByRole("textbox", { name: "رقم الهاتف" }),
      ).toHaveValue(stays)
      await expect(page.getByText(name)).toBeHidden()
    }
    expect(asked).toEqual([])
  })
})

test("every digit counts, however somebody types: no part of a number is taken for somebody else's", async ({
  page,
  other,
}) => {
  await withBank(page)
  await page.goto("/pay/phone")
  const { number, name } = other
  const field = page.getByRole("textbox", { name: "رقم الهاتف" })
  const status = page.getByRole("status")
  const found = page.getByRole("status").getByText(name)
  const next = button(page, "متابعة")
  const asked: unknown[] = []
  page.on("request", (request) => {
    if (request.url().endsWith("/recipients/search"))
      asked.push(request.postDataJSON())
  })

  // On our keys, with the country's code, whose first nine digits look like a whole number.
  await expect(button(page, "لصق")).toBeVisible()
  await tapKeys(page, `963${number.slice(0, 6)}`)
  await next.tap(TOO_EARLY)
  await expect(status).toContainText([
    "ينقصه 3 أرقام. إن كان الرقم يبدأ بـ 0963، فاكتب الصفر أيضاً.",
  ])
  await tapKeys(page, number.slice(6))
  await expect(found).toBeVisible()

  // One too many is nobody's number, at once, and one tap takes it away again.
  await tapKeys(page, "7")
  await expect(found).toBeHidden()
  await expect(status).toContainText(["فيه رقم زائد."])
  await expect(field).toHaveAttribute("aria-invalid", "true")
  await next.tap(TOO_EARLY)
  await expect(page).toHaveURL("/pay/phone")
  await button(page, "حذف آخر رقم").tap()
  await expect(found).toBeVisible()

  // On a real keyboard, and pasted there.
  for (const typed of [`+963${number}`, `00963${number}`, number]) {
    await field.fill("")
    await field.pressSequentially(typed)
    await expect(found).toBeVisible()
  }
  await field.fill(`+963 ${number.slice(0, 3)} ${number.slice(3, 6)}`)
  await expect(found).toBeHidden()
  await next.tap(TOO_EARLY)
  await expect(status).toContainText(["ينقصه 3 أرقام."])
  await expect(status.first()).not.toContainText("0963") // with a plus, it is surely the country

  // The number 0963 123 456 without its 0 doesn't even begin like one.
  await field.fill("963123456")
  await expect(status).toContainText([
    "يجب أن يبدأ الرقم بـ 09. إن كان الرقم يبدأ بـ 0963، فاكتب الصفر أيضاً.",
  ])

  // A sign in the middle is taken out, and the next digit goes where somebody types it.
  await field.fill(`0${number.slice(0, 2)}${number.slice(3)}`)
  await field.evaluate((it: HTMLInputElement) => {
    it.setSelectionRange(3, 3)
  })
  await field.press("-")
  await field.press(number[2]!)
  await expect(field).toHaveValue(`0${number}`)
  await expect(found).toBeVisible()
  await field.fill(`0${number}`)
  await field.press("End")
  await field.press("5")
  await expect(status).toContainText(["فيه رقم زائد."])

  expect(new Set(asked.map((body) => JSON.stringify(body)))).toEqual(
    new Set([JSON.stringify({ phone: `0${number}` })]),
  )
})

test("a note goes along as people typed it, on one line and without signs that nobody sees", async ({
  page,
  other,
}) => {
  await withBank(page)
  await choosePerson(page, other)
  await tapKeys(page, "500")
  await page.getByRole("link", { name: "أضف ملاحظة" }).tap()
  const field = page.getByRole("textbox", {
    name: `ما هذه الدفعة إلى ${other.name}؟`,
  })
  await expect(field).toBeFocused()

  await field.fill("\u202Eحصتي\nمن العشاء\u2069 🙂")
  await expect(field).toHaveValue("حصتي من العشاء 🙂")
  await expect(page.getByText("17 من 80 حرفاً")).toBeVisible()
  await field.press("Enter")
  await expect(page).toHaveURL("/pay/amount")
  await expect(amounts(page)).toContainText("500")
  await button(page, "متابعة").tap()
  await pinIsWanted(page)
  await expect(page.getByText("حصتي من العشاء 🙂")).toBeVisible()
  await tapPin(page)

  await endsWith(page, "وصلت!")
  expect((await paymentsOf(page))[0]!.note).toBe("حصتي من العشاء 🙂")
})

test("what was typed on the way to a payment is gone when the phone locks, and after a reload", async ({
  page,
  other,
}) => {
  await withBank(page)
  await page.clock.install()
  await page.goto("/")
  await choosePerson(page, other)
  await tapKeys(page, "1250")

  await waitUntilLocked(page)
  await expect(page.getByText("لفتح بايزو")).toBeVisible()
  await tapPin(page)

  await expect(title(page)).toHaveText("لمن ترسل؟")
  await expect(page).toHaveURL("/pay")
  await page.getByRole("link", { name: "رقم الهاتف" }).tap()
  await expect(page.getByRole("textbox", { name: "رقم الهاتف" })).toHaveValue(
    "",
  )

  await page.goto("/")
  await choosePerson(page, other)
  await page.reload()
  await expect(page).toHaveURL("/pay")
  await expect(page.getByText(other.name)).toBeHidden()

  // A browser can bring a page back as it was. Meanwhile somebody else may have signed in, in the same tab.
  await page.goto("/")
  await choosePerson(page, other)
  await page.evaluate(() =>
    window.dispatchEvent(
      new PageTransitionEvent("pageshow", { persisted: true }),
    ),
  )
  await expect(page).toHaveURL("/pay")
  await expect(page.getByText(other.name)).toBeHidden()
})

test("of several accounts somebody chooses the one that pays, and only its bank is asked", async ({
  page,
  other,
}) => {
  await withBank(page, [JASMINE, CLOUD])
  const ending = (await accountsOf(page)).map((account) => account.ending)
  await choosePerson(page, other)
  const from = page.getByRole("button", { name: "غيّر الحساب الذي ترسل منه" })
  await expect(from).toContainText(JASMINE)
  await expect(from).toContainText("250,000 ل.س")

  // It is gone meanwhile, for example because somebody has removed it on another phone, and the app hears of it.
  const gone = "لم يعد الحساب الذي كان هنا مرتبطاً. راجع الحساب الجديد، ثم تابع."
  let missing: number | undefined
  await page.route(ACCOUNTS, async (route) => {
    const answer = await route.fetch()
    const all = (await answer.json()) as object[]
    await route.fulfill({ json: all.filter((_, i) => i !== missing) })
  })
  const hearOfAccounts = () =>
    page.evaluate(() =>
      document.dispatchEvent(new Event("visibilitychange", { bubbles: true })),
    )
  missing = 0
  await hearOfAccounts()
  await expect(alert(page)).toHaveText(gone)
  await expect(page.getByRole("main")).toContainText(
    `${CLOUD}ينتهي بـ ${ending[1]!}`,
  )
  missing = undefined
  await hearOfAccounts()
  await expect(alert(page)).toBeHidden()

  // Whoever goes on has read it, and hears what else is missing.
  missing = 0
  await hearOfAccounts()
  await expect(alert(page)).toHaveText(gone)
  await button(page, "متابعة").tap(TOO_EARLY)
  await expect(alert(page)).toHaveText("اكتب المبلغ أولاً.")
  missing = undefined
  await hearOfAccounts()

  await from.tap()
  await expect(sheet(page)).toHaveAccessibleName("من أي حساب تدفع؟")
  await sheet(page).getByRole("button", { name: CLOUD }).tap()
  await expect(sheet(page)).toBeHidden()

  await expect(from).toContainText(`${CLOUD}ينتهي بـ ${ending[1]!}`)
  await expect(from).not.toContainText("فيه") // this bank shows no balance
  await expect(from).toBeFocused()

  // Whoever approves sees and hears which one it is, also of two at the same bank, and so does whoever has paid.
  const account = `من حسابك في ${CLOUD}، ينتهي بـ ${ending[1]!}`
  await tapKeys(page, "100")
  await button(page, "متابعة").tap()
  await pinIsWanted(page)
  await expect(page.getByText(account)).toBeVisible()
  await expect(
    page.getByRole("group", { name: "اكتب رقمك السري" }),
  ).toHaveAccessibleDescription(new RegExp(account))
  await page.locator("header").getByRole("link").tap()

  // The one that they chose goes away too.
  missing = 1
  await page.getByRole("link", { name: "أضف ملاحظة" }).tap()
  await button(page, "حفظ").tap()
  await expect(alert(page)).toHaveText(gone)
  await expect(page.getByRole("main")).toContainText(JASMINE)
  await expect(amounts(page)).toContainText("100")
  await button(page, "متابعة").tap()
  await pinIsWanted(page)
  await tapPin(page)
  await endsWith(page, "وصلت!")
  await expect(page.getByRole("main")).toContainText(
    `${JASMINE}ينتهي بـ ${ending[0]!}`,
  )
})

test("nothing about a payment stays in an address, a title, the console or the browser", async ({
  page,
  other,
}) => {
  const seen: string[] = []
  const refused: string[] = []
  page.on("request", (request) => seen.push(request.url()))
  page.on("console", (message) => {
    seen.push(message.text())
    // Such as a style that our rules for the browser don't allow.
    if (message.type() === "error") refused.push(message.text())
  })
  page.on("framenavigated", (frame) => seen.push(frame.url()))
  await withBank(page)
  await page.addInitScript(() => {
    // Every title that a page ever had, also for a moment.
    const titles: string[] = []
    Object.assign(window, { titles })
    new MutationObserver(() => titles.push(document.title)).observe(document, {
      childList: true,
      subtree: true,
      characterData: true,
    })
  })
  const noteWhatIsKept = async () => {
    seen.push(
      await page.evaluate(async () => {
        const kept: unknown[] = [
          ...[location.href, document.title, history.state as unknown],
          (window as unknown as { titles: string[] }).titles,
          ...[Object.entries(localStorage), Object.entries(sessionStorage)],
          ...[document.cookie, await indexedDB.databases()],
        ]
        for (const name of await caches.keys())
          for (const { url } of await (await caches.open(name)).keys())
            kept.push(url)
        return JSON.stringify(kept)
      }),
    )
  }
  await page.goto("/")
  await choosePerson(page, other)
  await noteWhatIsKept()
  await tapKeys(page, "12345")
  await page.getByRole("link", { name: "أضف ملاحظة" }).tap()
  await page.getByRole("textbox").fill("سرّ صغير")
  await noteWhatIsKept()
  await button(page, "حفظ").tap()
  await button(page, "متابعة").tap()
  await pinIsWanted(page)
  await noteWhatIsKept()
  await tapPin(page)
  await endsWith(page, "وصلت!")
  await noteWhatIsKept()
  await button(page, "مشاركة الإيصال").tap()
  await expect(sheet(page)).toBeVisible()
  await noteWhatIsKept()
  await button(page, "إغلاق").tap()
  await page.getByRole("link", { name: "تم", exact: true }).tap()
  await page.getByRole("link", { name: other.name }).tap()
  await expect(title(page)).toHaveText("وصلت")
  await noteWhatIsKept()

  expect(refused).toEqual([])
  const everything = seen.join("\n")
  expect(everything).toContain("payzo.signed-in-here") // so this looks in the right places
  expect(everything).toContain("تأكيد الدفعة")
  expect(everything).toContain("/pay/approve/")
  for (const secret of [other.name, "سرّ صغير", "12,345"])
    expect(everything).not.toContain(secret)
  // Digits also turn up by accident, inside of an id.
  expect(everything).not.toMatch(new RegExp(`(?<!\\w)(${PIN}|12345)(?!\\w)`))
  expect(everything).not.toMatch(
    new RegExp(other.number.split("").join("\\D?")),
  )
  expect(everything).not.toContain(encodeURIComponent(other.name))
})
