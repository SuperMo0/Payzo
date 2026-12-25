import { expect, type Locator, type Page, test } from "@playwright/test"
import {
  lockOnServer,
  openApp,
  signIn,
  signUp,
  signUpOnScreen,
  tapPin,
  waitUntilLocked,
} from "../customer.ts"
import { addFaceId, closeNextQuestion } from "../passkeys.ts"
import { openAndKeep, test as withServer } from "../release-server.ts"

const title = (page: Page) => page.getByRole("heading", { level: 1 })
const myNumber = (page: Page) => page.getByRole("img", { name: "رقم ينتهي" })
const tabs = (page: Page) => page.getByRole("navigation")
const unlock = (page: Page) => page.getByRole("button", { name: "فتح القفل" })
const alert = (page: Page) => page.getByRole("alert")
const faceIdRow = (page: Page) =>
  page.getByRole("link", { name: "بصمة الوجه أو الإصبع" })

const HOME = "أهلاً بك في بايزو"
/** The lock screen, where Face ID is turned off and where it is on. */
const WITH_PIN = "اكتب رقمك السري لفتح بايزو"
const LOCKED = "بايزو مقفل"

async function approveWithPin(page: Page) {
  await expect(title(page)).toHaveText("اكتب رقمك السري")
  await tapPin(page)
}

/**
 * Turns Face ID on in Me. They have to approve it, also if they have just signed up: only the page that
 * they signed up in can do without, and this one is loaded anew.
 */
async function turnFaceIdOn(page: Page) {
  await page.goto("/me")
  await faceIdRow(page).tap()
  await page.getByRole("button", { name: "تفعيل" }).tap()
  await approveWithPin(page)
  await expect(faceIdRow(page)).toContainText("مفعّلة")
  await expect(faceIdRow(page)).not.toContainText("غير")
}

test("after five minutes without use the app locks, and nothing about the person is left in the page", async ({
  page,
}) => {
  await page.clock.install()
  const number = await signUp(page)
  await page.goto("/me")
  await expect(myNumber(page)).toBeVisible()
  await page.clock.fastForward("04:50")
  await expect(myNumber(page)).toBeVisible()

  await page.clock.fastForward("00:11")

  await expect(title(page)).toHaveText(WITH_PIN)
  await expect(page).toHaveTitle(`${LOCKED} · بايزو`)
  await expect(tabs(page)).toBeHidden()
  await expect(
    page.getByRole("img", { name: "رقم ينتهي", includeHidden: true }),
  ).not.toBeAttached()
  // Its last digits aren't anywhere else either. The keypad has each digit on a line of its own.
  expect(await page.locator("body").innerText()).not.toContain(number.slice(-3))
  // Going back or to another screen helps nobody.
  await page.goto("/")
  await expect(title(page)).toHaveText(HOME) // the server hasn't locked it, because its clock didn't move
  await page.goBack()
  await expect(title(page)).toHaveText("ملفي")

  // The person comes back to where they were.
  await waitUntilLocked(page)
  await expect(title(page)).toHaveText(WITH_PIN)
  await tapPin(page)
  await expect(myNumber(page)).toBeVisible()
  await expect(page).toHaveURL("/me")
  await expect(page.getByRole("main")).toBeFocused()
})

test("half a minute before, the app says that it will lock, and one tap keeps it open", async ({
  page,
}) => {
  await page.clock.install()
  await signUp(page)
  await page.goto("/")
  await expect(title(page)).toHaveText(HOME)
  const notice = page.getByRole("status").getByText("بعد نصف دقيقة")
  const stay = page.getByRole("button", { name: "أبقه مفتوحاً" })

  for (let times = 0; times < 2; times++) {
    await page.clock.fastForward("04:15")
    await expect(notice).toBeHidden()
    await page.clock.fastForward("00:20")
    await expect(notice).toBeVisible()
    // As a screen reader does it, without a finger on the screen.
    await stay.focus()
    await page.keyboard.press("Enter")
    await expect(notice).toBeHidden()
  }

  await page.clock.fastForward("04:35")
  await expect(notice).toBeVisible()
  await page.clock.fastForward("00:26")
  await expect(title(page)).toHaveText(WITH_PIN)
  await expect(notice).toBeHidden()
})

test("a phone that slept is locked as soon as somebody looks at it", async ({
  page,
}) => {
  await page.clock.install()
  await signUp(page)
  await page.goto("/me")
  await expect(myNumber(page)).toBeVisible()

  // While a phone sleeps, time goes by, but no timer runs.
  await page.clock.setSystemTime(Date.now() + 60 * 60_000)
  await expect(myNumber(page)).toBeVisible()
  await page.evaluate(() =>
    document.dispatchEvent(new Event("visibilitychange")),
  )

  await expect(title(page)).toHaveText(WITH_PIN)
})

test("whoever uses the app isn't interrupted, and the server hears of it now and then", async ({
  page,
}) => {
  await page.clock.install()
  await signUp(page)
  await page.goto("/")
  await expect(title(page)).toHaveText(HOME)
  let told = 0
  page.on("request", (request) => {
    if (request.url().endsWith("/api/v1/session/activity")) told++
  })

  for (let minute = 0; minute < 8; minute++) {
    const heard = page.waitForResponse("**/api/v1/session/activity")
    // Ten taps within a moment are one use.
    for (let tap = 0; tap < 10; tap++) await title(page).tap()
    expect((await heard).status()).toBe(204)
    await page.clock.fastForward("01:00")
  }

  await expect(title(page)).toHaveText(HOME)
  expect(told).toBe(8)
  await page.clock.fastForward("04:01")
  await expect(title(page)).toHaveText(WITH_PIN)
})

test("what the app asks for by itself doesn't count as use", async ({
  page,
  context,
}) => {
  await page.clock.install()
  await signUp(page)
  await page.goto("/")
  await expect(title(page)).toHaveText(HOME)
  let told = 0
  page.on("request", (request) => {
    if (request.url().endsWith("/api/v1/session/activity")) told++
  })

  for (let minute = 0; minute < 4; minute++) {
    await page.clock.fastForward("01:00")
    // The connection comes back, so the app asks again for what is on the screen.
    await context.setOffline(true)
    await expect(page.getByText("أنت غير متصل بالإنترنت")).toBeVisible()
    const asked = page.waitForResponse("**/api/v1/welcome")
    await context.setOffline(false)
    await asked
  }
  await page.clock.fastForward("01:01")

  await expect(title(page)).toHaveText(WITH_PIN)
  expect(told).toBe(0)
})

test("when the server has locked the phone, the app shows it, and carries on after the PIN", async ({
  page,
}) => {
  const number = await signUp(page)
  await openApp(page)
  await expect(title(page)).toHaveText(HOME)
  lockOnServer(number)

  await page.getByRole("link", { name: "ملفي" }).tap()

  await expect(title(page)).toHaveText(WITH_PIN)
  await expect(tabs(page)).toBeHidden()
  // Somebody in front of the lock screen can't tell the server that the app is in use.
  await title(page).tap()
  expect((await page.request.get("/api/v1/me")).status()).toBe(403)
  await tapPin(page)
  await expect(myNumber(page)).toBeVisible()
  await expect(page).toHaveURL("/me")
})

/**
 * Puts a finger on something, and keeps it there until it is lifted. Playwright's `tap` does both at
 * once, but a person takes about a tenth of a second, and a lot can happen in it.
 */
async function touch(page: Page, target: Locator) {
  const chrome = await page.context().newCDPSession(page)
  const { x, y, width, height } = (await target.boundingBox())!
  await chrome.send("Input.dispatchTouchEvent", {
    type: "touchStart",
    touchPoints: [{ x: x + width / 2, y: y + height / 2 }],
  })
  return {
    lift: () =>
      chrome.send("Input.dispatchTouchEvent", {
        type: "touchEnd",
        touchPoints: [],
      }),
  }
}

/** Every title that the page has shown from now on, also those that were there only for a moment. */
async function watchTitles(page: Page) {
  await page.evaluate(() => {
    const seen: string[] = []
    const look = () => {
      const title = document.querySelector("h1")?.textContent
      if (title && title !== seen.at(-1)) seen.push(title)
    }
    look()
    new MutationObserver(look).observe(document, {
      subtree: true,
      childList: true,
      characterData: true,
    })
    Object.assign(window, { titlesSeen: seen })
  })
  return () =>
    page.evaluate(
      () => (window as unknown as { titlesSeen: string[] }).titlesSeen,
    )
}

/** Holds back the code of "Me" until it is let go. */
async function holdMe(page: Page) {
  let letGo = () => {}
  const wait = new Promise<void>((done) => (letGo = done))
  await page.route("**/assets/me-*.js", async (route) => {
    await wait
    await route.continue()
  })
  return letGo
}

test.describe("a tap in the moment in which the phone locks", () => {
  test.use({ serviceWorkers: "block" }) // it would answer in place of `page.route`

  const me = (page: Page) => page.getByRole("link", { name: "ملفي" })
  const pay = (page: Page) => page.getByRole("link", { name: "الدفع" })
  /** Sooner than an `expect` sees it: a finger that stays for half a second is no tap any more. */
  const locked = (page: Page) => tabs(page).waitFor({ state: "hidden" })

  test("counts when the server says so after the tap, before the screen's code is there", async ({
    page,
  }) => {
    const number = await signUp(page)
    await openApp(page)
    await expect(title(page)).toHaveText(HOME)
    const titles = await watchTitles(page)
    const letMeArrive = await holdMe(page)
    // The answer waits until the app is on its way to the screen.
    await page.route("**/api/v1/session/activity", async (route) => {
      const answer = await route.fetch()
      expect(answer.status()).toBe(403)
      await page.waitForURL("/me", { waitUntil: "commit" })
      await route.fulfill({ response: answer })
    })
    lockOnServer(number)

    await me(page).tap()
    await expect(title(page)).toHaveText(WITH_PIN)
    const code = page.waitForResponse("**/assets/me-*.js")
    letMeArrive()
    await (await code).finished()
    await tapPin(page)

    await expect(myNumber(page)).toBeVisible()
    await expect(page).toHaveURL("/me")
    expect(await titles()).toEqual([HOME, WITH_PIN, "ملفي"])
  })

  test("counts when the server says so while the finger is still on the link", async ({
    page,
  }) => {
    const number = await signUp(page)
    await openApp(page)
    await expect(title(page)).toHaveText(HOME)
    const titles = await watchTitles(page)
    const letMeArrive = await holdMe(page)
    lockOnServer(number)

    const finger = await touch(page, me(page))
    await locked(page)
    await finger.lift()
    await expect(page).toHaveURL("/me")
    const code = page.waitForResponse("**/assets/me-*.js")
    letMeArrive()
    await (await code).finished()
    await tapPin(page)

    await expect(myNumber(page)).toBeVisible()
    await expect(page).toHaveURL("/me")
    expect(await titles()).toEqual([HOME, WITH_PIN, "ملفي"])
    // It is a tap like any other, so the browser's Back leads to where they were.
    await page.goBack()
    await expect(title(page)).toHaveText(HOME)
  })

  test("counts however late the screen's code comes, and also if another tab unlocks", async ({
    page,
    context,
  }) => {
    const number = await signUp(page)
    const second = await context.newPage()
    for (const tab of [page, second]) {
      await openApp(tab)
      await expect(title(tab)).toHaveText(HOME)
    }
    const letMeArrive = await holdMe(page)
    lockOnServer(number)
    await second.reload()
    await expect(title(second)).toHaveText(WITH_PIN)

    const finger = await touch(page, me(page))
    await locked(page)
    await finger.lift()
    await tapPin(second)
    await expect(title(second)).toHaveText(HOME)
    await expect(title(page)).not.toHaveText(WITH_PIN)
    letMeArrive()

    await expect(myNumber(page)).toBeVisible()
    await expect(page).toHaveURL("/me")
  })

  test("is the one that counts when it is the second in a row", async ({
    page,
  }) => {
    const number = await signUp(page)
    await openApp(page)
    await expect(title(page)).toHaveText(HOME)
    await holdMe(page) // for good, or it would ask the server something, and lock too early
    // The answer to the first tap comes in the middle of the second.
    let secondTap = () => {}
    const inSecondTap = new Promise<void>((done) => (secondTap = done))
    await page.route("**/api/v1/session/activity", async (route) => {
      const answer = await route.fetch()
      await inSecondTap
      await route.fulfill({ response: answer })
    })
    lockOnServer(number)

    await me(page).tap()
    await expect(page).toHaveURL("/me")
    const finger = await touch(page, pay(page))
    secondTap()
    await locked(page)
    await finger.lift()
    await tapPin(page)

    await expect(title(page)).toHaveText("لمن ترسل؟")
    await expect(page).toHaveURL("/pay")
  })

  test("counts when it is what makes the app notice that it is late", async ({
    page,
  }) => {
    await page.clock.install()
    await signUp(page)
    await page.goto("/")
    await expect(title(page)).toHaveText(HOME)
    await page.clock.setSystemTime(Date.now() + 60 * 60_000) // and no timer runs

    const finger = await touch(page, me(page))
    await locked(page)
    await finger.lift()
    await tapPin(page)

    await expect(myNumber(page)).toBeVisible()
    await expect(page).toHaveURL("/me")
  })

  // Browsers cancel a touch that slides away, and say so. With a mouse, they leave that to the app.
  test("doesn't count when a mouse lets go somewhere else", async ({
    page,
  }) => {
    const number = await signUp(page)
    await openApp(page)
    await expect(title(page)).toHaveText(HOME)
    lockOnServer(number)

    await me(page).hover()
    await page.mouse.down()
    await locked(page)
    await page.mouse.move(10, 10)
    await page.mouse.up()
    await tapPin(page)

    await expect(title(page)).toHaveText(HOME)
    await expect(page).toHaveURL("/")
  })
})

test("unlocking one tab unlocks the others", async ({ page, context }) => {
  const number = await signUp(page)
  const second = await context.newPage()
  for (const tab of [page, second]) await tab.goto("/me")
  lockOnServer(number)
  for (const tab of [page, second]) {
    await tab.reload()
    await expect(title(tab)).toHaveText(WITH_PIN)
  }

  await tapPin(second)

  await expect(myNumber(second)).toBeVisible()
  await expect(myNumber(page)).toBeVisible()
})

test("whoever was signed out while the app was locked signs in again", async ({
  page,
}) => {
  const number = await signUp(page)
  await page.goto("/")
  lockOnServer(number)
  await page.reload()
  await expect(title(page)).toHaveText(WITH_PIN)
  await expect(await page.request.delete("/api/v1/session")).toBeOK()

  await tapPin(page)

  await expect(title(page)).toHaveText("ما رقم هاتفك؟")
})

test("after five wrong PINs the app says how long to wait, and that Face ID still works", async ({
  page,
}) => {
  await addFaceId(page)
  const number = await signUp(page)
  await turnFaceIdOn(page)
  lockOnServer(number)
  await page.reload()
  await expect(title(page)).toHaveText(LOCKED)

  for (let tries = 0; tries < 5; tries++) {
    await tapPin(page, "135790")
    await expect(alert(page)).toHaveText("الرقم السري غير صحيح. حاول مرة أخرى.")
  }
  await tapPin(page)
  await expect(alert(page)).toHaveText(
    /^أدخلت رقماً سرياً خاطئاً عدة مرات\. حاول مرة أخرى بعد \D*15\D* دقيقة\. ما زال بإمكانك استخدام بصمة الوجه أو الإصبع\.$/,
  )

  await unlock(page).tap()
  await expect(myNumber(page)).toBeVisible()
})

test("somebody new turns Face ID on, and from then on one tap unlocks the app", async ({
  page,
}) => {
  const phone = await addFaceId(page)
  const number = await signUpOnScreen(page, undefined, "/", {
    until: "بصمة الوجه أو الإصبع",
  })
  // They have just chosen their PIN, so nobody asks for it again.
  await page.getByRole("button", { name: "تفعيل" }).tap()
  await expect(title(page)).toHaveText(HOME)
  const [key] = await phone.keys()
  expect(key).toMatchObject({ rpId: "localhost", isResidentCredential: true })

  for (let times = 0; times < 2; times++) {
    lockOnServer(number)
    await page.reload()
    await expect(title(page)).toHaveText(LOCKED)
    await page.keyboard.press("Tab") // a keyboard starts from the lock screen
    await expect(unlock(page)).toBeFocused()
    await unlock(page).tap()
    await expect(title(page)).toHaveText(HOME)
  }
})

test("somebody new can leave Face ID for later", async ({ page }) => {
  await addFaceId(page)
  await signUpOnScreen(page, undefined, "/", { until: "بصمة الوجه أو الإصبع" })
  await page.getByRole("button", { name: "ليس الآن" }).tap()
  await expect(title(page)).toHaveText(HOME)

  await turnFaceIdOn(page)
})

test("when Face ID doesn't work, the person can try again or use their PIN", async ({
  page,
}) => {
  const phone = await addFaceId(page)
  const number = await signUp(page)
  await page.goto("/me/face-id")

  // They close the phone's question, and open it again.
  await closeNextQuestion(page, "create")
  await page.getByRole("button", { name: "تفعيل" }).tap()
  await approveWithPin(page)
  await expect(alert(page)).toHaveText("لم تُفعَّل بعد. حاول مرة أخرى متى شئت.")
  // What they approved still counts.
  await page.getByRole("button", { name: "تفعيل" }).tap()
  await expect(faceIdRow(page)).toBeVisible()

  lockOnServer(number)
  await page.reload()
  await expect(title(page)).toHaveText(LOCKED)
  // The button is within reach of a thumb, right above the PIN. What went wrong doesn't move it.
  const button = (await unlock(page).boundingBox())!
  const pad = page.getByRole("group", { name: "أو اكتب رقمك السري" })
  const above = (await pad.boundingBox())!.y - (button.y + button.height)
  expect(above).toBeGreaterThan(0)
  expect(above).toBeLessThan(16)
  await closeNextQuestion(page, "get")
  await unlock(page).tap()
  await expect(alert(page)).toHaveText(
    "لم ينجح ذلك. حاول مرة أخرى، أو اكتب رقمك السري.",
  )
  // After a tap it takes a moment to spring back.
  await expect.poll(() => unlock(page).boundingBox()).toEqual(button)
  // Somebody else's face opens nothing.
  await phone.seesOwner(false)
  await unlock(page).tap()
  await expect(unlock(page)).toBeEnabled() // the phone has answered
  await expect(alert(page)).toHaveText(
    "لم ينجح ذلك. حاول مرة أخرى، أو اكتب رقمك السري.",
  )
  expect((await page.request.get("/api/v1/me")).status()).toBe(403)
  await phone.seesOwner(true)
  await unlock(page).tap()
  await expect(myNumber(page)).toBeVisible()

  lockOnServer(number)
  await page.reload()
  await tapPin(page)
  await expect(myNumber(page)).toBeVisible()
})

test("turning Face ID off needs an approval, and then only the PIN is left", async ({
  page,
}) => {
  await addFaceId(page)
  const number = await signUp(page)
  await turnFaceIdOn(page)

  await faceIdRow(page).tap()
  await page.getByRole("button", { name: "إيقاف" }).tap()
  await expect(title(page)).toHaveText("أولاً، أكّد أنك أنت")
  await page.getByRole("button", { name: "استخدم بصمة الوجه أو الإصبع" }).tap()

  await expect(faceIdRow(page)).toContainText("غير مفعّلة")
  lockOnServer(number)
  await page.reload()
  await expect(title(page)).toHaveText(WITH_PIN)
  await expect(unlock(page)).toBeHidden()
})

test("a phone that already has the passkey, such as in Safari, uses it here too", async ({
  page,
  context,
}) => {
  const phone = await addFaceId(page)
  const number = await signUp(page)
  await turnFaceIdOn(page)

  // The same phone signs in once more, and the first session goes on.
  await context.clearCookies()
  await page.evaluate(() => {
    localStorage.clear()
  })
  await signIn(page, number)
  await page.goto("/me/face-id")
  await page.getByRole("button", { name: "تفعيل" }).tap()
  await approveWithPin(page)
  await expect(page.getByText("هي مفعّلة على هذا الهاتف من قبل")).toBeVisible()
  await page.getByRole("button", { name: "استخدامها هنا" }).tap()

  await expect(faceIdRow(page)).toBeVisible()
  expect(await phone.keys()).toHaveLength(1)
  lockOnServer(number)
  await page.reload()
  await unlock(page).tap()
  await expect(myNumber(page)).toBeVisible()
})

test("a phone without Face ID or a screen lock says what to do", async ({
  page,
}) => {
  await signUp(page)
  await page.goto("/me/face-id")

  await expect(page.getByText("من إعدادات هاتفك")).toBeVisible()
  await expect(page.getByRole("button")).toHaveCount(0)
})

test("when the connection breaks while the PIN changes, the person hears which one to try", async ({
  page,
}) => {
  const newPin = "730264"
  await signUp(page)
  await page.goto("/me/pin")
  await tapPin(page)
  await expect(title(page)).toHaveText("اختر رقماً سرياً جديداً")
  await tapPin(page, newPin)
  // It arrives, but the answer doesn't.
  await page.route("**/api/v1/me/pin", async (route) => {
    await route.fetch()
    await route.abort()
  })
  await tapPin(page, newPin)

  await expect(title(page)).toHaveText("اكتب رقمك السري")
  await expect(alert(page)).toHaveText(
    "انقطع الاتصال، وربما تغيّر رقمك السري. جرّب الرقم الجديد أولاً.",
  )
  await tapPin(page, newPin)
  await expect(title(page)).toHaveText("اختر رقماً سرياً جديداً")
})

withServer(
  "without internet, a phone that nobody used for a while is locked, and unlocks once it is back",
  async ({ page, context, server }) => {
    await page.clock.install()
    const number = await signUp(page)
    await openAndKeep(page, `${server.url}/me`)
    lockOnServer(number)
    await context.setOffline(true)
    await page.clock.setSystemTime(Date.now() + 60 * 60_000)

    await page.goto(`${server.url}/me`)

    await expect(title(page)).toHaveText(WITH_PIN)
    await expect(
      page.getByText("يمكنك فتح بايزو عندما يعود اتصالك بالإنترنت."),
    ).toBeVisible()
    // The phone never decides by itself, not even with the right PIN.
    await tapPin(page)
    await expect(alert(page)).toContainText("تعذّر الاتصال ببايزو الآن")
    await expect(title(page)).toHaveText(WITH_PIN)

    await context.setOffline(false)
    await tapPin(page)
    await expect(myNumber(page)).toBeVisible()
  },
)
