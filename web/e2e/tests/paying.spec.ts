import { expect, type Page } from "@playwright/test"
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
  silenceBank,
  takeMoney,
  tapKeys,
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
  const letAnswer = await silenceBank(me)

  await tapPin(page)

  await expect(page.getByText("نسأل البنك…").first()).toBeVisible()
  await expect(page.getByRole("link")).toHaveCount(0) // no way back into what was approved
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

  letAnswer()
  expect(await paymentsOf(page)).toHaveLength(1)
})

test("a phone that locks while the bank is asked opens again with the truth", async ({
  page,
  other,
}) => {
  const me = await withBank(page)
  await upToPin(page, other, "1000")
  const letAnswer = await silenceBank(me)
  await tapPin(page)
  await expect(page.getByText("نسأل البنك…").first()).toBeVisible()

  lockOnServer(me.number)
  const lockScreen = page.getByRole("heading", { name: "لفتح بايزو" })
  await expect(lockScreen).toBeVisible()
  await expect(page.getByText(other.name)).toHaveCount(0)
  await tapPin(page)

  await expect(lockScreen).toBeHidden()
  await expect(page).toHaveURL(/\/pay\/approve\//)
  letAnswer()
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

    // A number from another country, with and without its plus. Ten of its digits would be somebody else's number here.
    for (const foreign of ["+961 70 123 456", "961 70 123 456"]) {
      await button(page, "حذف آخر رقم").tap()
      await page.evaluate(
        (text) => navigator.clipboard.writeText(text),
        foreign,
      )
      await button(page, "لصق").tap()
      await expect(
        page.getByText("تأكد من الرقم. نحتاج إلى رقم هاتف محمول سوري."),
      ).toBeVisible()
    }
    await expect(page.getByRole("textbox", { name: "رقم الهاتف" })).toHaveValue(
      "",
    )
    await expect(page.getByText(name)).toBeHidden()
  })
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

  await from.tap()
  await expect(sheet(page)).toHaveAccessibleName("من أي حساب تدفع؟")
  await sheet(page).getByRole("button", { name: CLOUD }).tap()
  await expect(sheet(page)).toBeHidden()

  await expect(from).toContainText(`${CLOUD}ينتهي بـ ${ending[1]!}`)
  await expect(from).not.toContainText("فيه") // this bank shows no balance
  await expect(from).toBeFocused()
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
