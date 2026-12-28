import { expect, type Page } from "@playwright/test"
import {
  expectAccessible,
  expectFits,
  expectOneSignal,
  LOOKS,
} from "../accessibility.ts"
import {
  codeOf,
  drawCode,
  drawCodes,
  NO_CODE,
  OTHER_SERVICE,
  playCamera,
} from "../codes.ts"
import {
  lockOnServer,
  noArrivals,
  refuse,
  signUp,
  tapPin,
  waitUntilLocked,
} from "../customer.ts"
import {
  button,
  endsWith,
  pinIsWanted,
  somebodyElse,
  tapKeys,
  test,
  title,
  withBank,
} from "../paying.ts"
import { LONG_NAME, withAccounts } from "../payments.ts"
import { test as withServer } from "../release-server.ts"

// Scanning a code: whom it leads to, every other code, and the camera, which is on only while somebody aims it. The camera is played by the
// test. camera-film.spec.ts has Chromium's own.

const SCAN = "**/api/v1/recipients/scan"
/** Codes of two people, as Payzo writes them. The server doesn't know them. */
const LAMA = {
  name: "لمى حداد",
  code: "000201010211266200327efcdaee36324305b71a3990ab0278200122ABEiM0RVZneImaq7zN3u_w5204000053037605802SY5905Payzo6002SY63042B6A",
}
const AIM = "وجّه الكاميرا إلى رمز بايزو."
const NOT_OURS = "هذا ليس رمز بايزو. جرّب رمزاً آخر."
const fromPicture = (page: Page) => page.getByLabel("من صورة")
const byPhone = (page: Page) => page.getByRole("link", { name: "برقم الهاتف" })
const again = (page: Page) => button(page, "امسح رمزاً آخر")
const says = (page: Page, words: string | RegExp) =>
  expect(page.getByRole("status").filter({ hasText: words })).toBeVisible()

/** Counts what the app asks the server about, and answers with a name. */
async function withPeople(page: Page) {
  const asked: string[] = []
  await page.route(SCAN, (route) => {
    asked.push((route.request().postDataJSON() as { code: string }).code)
    return route.fulfill({ json: { name: LAMA.name } })
  })
  return asked
}

/** Somebody with a bank account has opened Scan, and the camera is on. */
async function openScan(page: Page) {
  await signUp(page)
  await withAccounts(page)
  await noArrivals(page)
  const camera = await playCamera(page)
  const asked = await withPeople(page)
  await page.goto("/scan")
  await says(page, AIM)
  return { camera, asked }
}

const picture = (buffer: Buffer, name = "code.png") => ({
  name,
  mimeType: "image/png",
  buffer,
})

test("a person scans somebody's code, sees their full name, and pays them", async ({
  page,
  browser,
}) => {
  test.slow() // two people, and a bank for each
  const other = await somebodyElse(browser)
  const theirs = await codeOf(other.page)
  const camera = await playCamera(page)
  await withBank(page)

  await page.getByRole("link", { name: "مسح" }).tap()
  await expect(title(page)).toHaveText("مسح الرمز")
  await says(page, AIM)
  const [wanted] = await camera.asked()
  expect(wanted).toMatchObject({
    audio: false, // nobody has to let us hear them
    video: { facingMode: { ideal: "environment" } },
  })
  await camera.sees(drawCode(theirs))

  // Before anything else the full name, and nothing is chosen yet.
  await says(page, other.name)
  await expect(page.getByText("هل هذا من تقصده؟")).toBeVisible()
  await expect.poll(() => camera.isOn()).toBe(false)
  await button(page, "متابعة").tap()
  await expect(title(page)).toHaveText(`إلى${other.name}`)
  await tapKeys(page, "1250")
  await button(page, "متابعة").tap()
  await pinIsWanted(page)
  await expect(title(page)).toHaveText(`إلى${other.name}`)
  await tapPin(page)
  await endsWith(page, "وصلت!")

  await other.page.goto("/")
  await expect(other.page.locator("[data-slot=amount]").first()).toHaveText(
    "251,250 ل.س",
  )
  // Whom somebody has scanned stands in no address.
  expect(page.url()).not.toContain(theirs.slice(0, 12))
})

test("the way back from the amount leads to the camera, for another code", async ({
  page,
}) => {
  const { camera } = await openScan(page)
  await camera.sees(drawCode(LAMA.code))
  await button(page, "متابعة").tap()
  await expect(title(page)).toHaveText(`إلى${LAMA.name}`)
  await camera.sees()

  await page.locator("header").getByRole("link").tap()

  await expect(title(page)).toHaveText("مسح الرمز")
  await says(page, AIM)
  expect(await camera.isOn()).toBe(true)
  await expect(page.getByText(LAMA.name)).toHaveCount(0)
})

test("whoever makes a new code meanwhile isn't paid at the old one, and the payer hears what to do", async ({
  page,
}) => {
  const { camera } = await openScan(page)
  await camera.sees(drawCode(LAMA.code))
  await button(page, "متابعة").tap()
  await tapKeys(page, "100")
  const sent: unknown[] = []
  await page.route("**/api/v1/payment-intents", (route) => {
    sent.push(route.request().postDataJSON())
    return refuse(route, 404, "unknown-code")
  })
  await button(page, "متابعة").tap()

  await expect(page.getByRole("alert")).toHaveText(
    "صار لهذا الشخص رمز جديد. ارجع، ووجّه الكاميرا إلى الرمز الجديد.",
  )
  expect(sent).toMatchObject([
    { code: LAMA.code, phone: null, samePersonAs: null, amount: 10_000 },
  ])
})

test("a code of something else is refused in one sentence, never leaves the phone, and the camera goes on looking", async ({
  page,
}) => {
  const { camera, asked } = await openScan(page)
  const requests: string[] = []
  page.on("request", (request) =>
    requests.push(`${request.url()} ${request.postData() ?? ""}`),
  )

  const others = [
    "https://payzo.example/pay?to=me",
    "WIFI:T:WPA;S:Home;P:my-secret;;",
    OTHER_SERVICE,
    "javascript:alert(1)",
  ]
  await camera.sees(drawCode(others[0]!, 6))
  await says(page, NOT_OURS)
  await camera.sees()
  for (const other of others) {
    // As a picture, because that takes the sentence about the one before away first.
    await fromPicture(page).setInputFiles(picture(drawCode(other)))
    await says(page, NOT_OURS)
    expect(await camera.isOn()).toBe(true)
    await expect(page.getByRole("main")).not.toContainText(other.slice(0, 12))
  }
  await expect(page).toHaveURL("/scan")
  expect(asked).toEqual([])
  expect(requests.join()).not.toMatch(/my-secret|TRANSPORT|payzo\.example/)

  // And then the right one.
  await camera.sees(drawCode(LAMA.code))
  await says(page, LAMA.name)
  expect(asked).toEqual([LAMA.code])
})

test("three codes in one picture, two of them Payzo's, are one question about one person", async ({
  page,
}) => {
  const { asked } = await openScan(page)
  const second = LAMA.code.replace("ABEiM0RVZneImaq7zN3u_w", "_".repeat(22))

  await fromPicture(page).setInputFiles(
    picture(drawCodes("https://a.example", LAMA.code, second)),
  )

  await says(page, LAMA.name)
  await expect(button(page, "متابعة")).toBeVisible()
  expect(asked).toHaveLength(1)
})

for (const { problem, status, says: words } of [
  {
    problem: "damaged-code",
    status: 400,
    says: "هذا الرمز تالف، أو غيّره أحد",
  },
  { problem: "unknown-code", status: 404, says: "لا يعود هذا الرمز لأحد" },
  { problem: "own-code", status: 400, says: "هذا رمزك أنت" },
  {
    problem: "cannot-receive",
    status: 409,
    says: "لا يستطيع هذا الشخص استلام المال الآن",
  },
  { problem: "not-a-payzo-code", status: 400, says: "هذا ليس رمز بايزو" },
]) {
  test(`a code that the server refuses says why, and leads on: ${problem}`, async ({
    page,
  }) => {
    const { camera } = await openScan(page)
    await page.route(SCAN, (route) => refuse(route, status, problem))
    await camera.sees(drawCode(LAMA.code))

    await says(page, words)
    await expect.poll(() => camera.isOn()).toBe(false)
    await expect(button(page, "متابعة")).toHaveCount(0)
    await expect(byPhone(page)).toBeVisible()
    await expectOneSignal(page)

    await camera.sees()
    await again(page).tap()
    await says(page, AIM)
    expect(await camera.isOn()).toBe(true)
  })
}

test("my own code and a damaged one, as the real server says it", async ({
  page,
}) => {
  const camera = await playCamera(page)
  await withBank(page)
  const mine = await codeOf(page)
  await page.getByRole("link", { name: "مسح" }).tap()
  await says(page, AIM)

  await camera.sees(drawCode(mine))
  await says(page, "هذا رمزك أنت")

  const last = mine.endsWith("0") ? "1" : "0"
  await camera.sees(drawCode(mine.slice(0, -1) + last))
  await again(page).tap()
  await says(page, "هذا الرمز تالف، أو غيّره أحد")
})

test("whoever has scanned too many codes today hears when they can go on, and can still pay by phone number", async ({
  page,
}) => {
  const { camera } = await openScan(page)
  await page.route(SCAN, (route) =>
    refuse(route, 429, "too-many-qr-codes", 2 * 3600),
  )
  await camera.sees(drawCode(LAMA.code))

  await says(page, "مسحت رموزاً كثيرة اليوم")
  await says(page, "ساعتين")
  await byPhone(page).tap()
  await expect(page).toHaveURL("/pay/phone")
})

test("a question that gets no answer can be asked again about the same code", async ({
  page,
}) => {
  const { camera } = await openScan(page)
  await page.route(SCAN, (route) => route.abort())
  await camera.sees(drawCode(LAMA.code))
  await expect(button(page, "حاول مرة أخرى")).toBeVisible()

  await page.unroute(SCAN)
  await withPeople(page)
  await button(page, "حاول مرة أخرى").tap()

  await says(page, LAMA.name)
})

test("people send each other their code in a chat: a picture from the phone does as well", async ({
  page,
}) => {
  const { asked, camera } = await openScan(page)
  const uploads: string[] = []
  page.on("request", (request) => {
    if (request.method() !== "GET") uploads.push(request.url())
  })

  await fromPicture(page).setInputFiles(picture(Buffer.from("no picture")))
  await says(page, "تعذّر فتح هذه الصورة. اختر صورة أخرى.")
  await fromPicture(page).setInputFiles(picture(NO_CODE))
  await says(page, "لا نجد رمزاً في هذه الصورة.")
  await fromPicture(page).setInputFiles(picture(drawCode("https://a.example")))
  await says(page, NOT_OURS)
  expect(uploads).toEqual([])

  await fromPicture(page).setInputFiles(picture(drawCode(LAMA.code)))
  await says(page, LAMA.name)
  expect(asked).toEqual([LAMA.code])
  await expect.poll(() => camera.isOn()).toBe(false)
})

/** Notes how large each picture is that the reader gets. If it is deaf, none reaches it, so it never answers. */
const watchReader = (page: Page, { isDeaf = false } = {}) =>
  page.addInitScript((isDeaf) => {
    const sides: number[] = []
    Object.assign(window, { sides })
    // eslint-disable-next-line @typescript-eslint/unbound-method -- it is called with its worker below
    const { postMessage } = Worker.prototype
    Worker.prototype.postMessage = function (...sent: unknown[]) {
      const { width, height } = sent[0] as ImageBitmap
      sides.push(width, height)
      if (!isDeaf) Reflect.apply(postMessage, this, sent)
    }
  }, isDeaf)
const sidesOf = (page: Page) =>
  page.evaluate(() => (window as unknown as { sides: number[] }).sides)

test("a photograph with 28 million pixels is made smaller, and read", async ({
  page,
}) => {
  await watchReader(page)
  await openScan(page)

  await fromPicture(page).setInputFiles(picture(drawCode(LAMA.code, 100)))

  await says(page, LAMA.name)
  expect(Math.max(...(await sidesOf(page)))).toBe(3_000)
})

test("a reader that stops answering is said, and so is a picture that it can do nothing with", async ({
  page,
}) => {
  await page.clock.install()
  await watchReader(page, { isDeaf: true })
  const { camera } = await openScan(page)

  await page.clock.fastForward(20_000)
  await expect(
    page.getByRole("heading", { name: "لم يعمل قارئ الرموز" }),
  ).toBeVisible()
  expect(await camera.isOn()).toBe(false)

  const { length } = await sidesOf(page)
  await fromPicture(page).setInputFiles(picture(drawCode(LAMA.code)))
  await expect
    .poll(async () => (await sidesOf(page)).length)
    .toBeGreaterThan(length)
  await page.clock.fastForward(20_000)
  await says(page, "تعذّر فتح هذه الصورة. اختر صورة أخرى.")
})

test("somebody with a keyboard sees that they are on the picture button, and opens it", async ({
  page,
}) => {
  await openScan(page)
  await page.getByRole("main").focus()
  await page.keyboard.press("Tab")

  await expect(fromPicture(page)).toBeFocused()
  await expect(
    page.locator("label").filter({ has: fromPicture(page) }),
  ).toHaveCSS("outline-style", "solid")
  const choosing = page.waitForEvent("filechooser")
  await page.keyboard.press("Enter")
  await (await choosing).setFiles(picture(drawCode(LAMA.code)))
  await says(page, LAMA.name)
  // The button is gone, and the keyboard goes on from the content.
  await expect(page.getByRole("main")).toBeFocused()
})

for (const { error, title: heading } of [
  { error: "NotAllowedError", title: "لا يستطيع بايزو استخدام الكاميرا" },
  { error: "NotFoundError", title: "الكاميرا غير متاحة" },
  { error: "NotReadableError", title: "الكاميرا غير متاحة" }, // another app has it
  { error: "NotSupportedError", title: "الكاميرا غير متاحة" }, // a browser that knows none
]) {
  test(`without a camera the page says why, and has other ways: ${error}`, async ({
    page,
  }) => {
    await signUp(page)
    await withAccounts(page)
    await noArrivals(page)
    const camera = await playCamera(page, { refuses: error })
    const asked = await withPeople(page)
    await page.goto("/scan")

    await expect(page.getByRole("heading", { name: heading })).toBeVisible()
    await expect(byPhone(page)).toBeVisible()
    await expectOneSignal(page)

    // It is still so, and then it isn't any more.
    await button(page, "حاول مرة أخرى").tap()
    await expect.poll(async () => (await camera.asked()).length).toBe(2)
    await expect(page.getByRole("heading", { name: heading })).toBeVisible()
    await camera.refuse(undefined)
    await button(page, "حاول مرة أخرى").tap()
    await says(page, AIM)

    // A picture works without any of that, and also here somebody hears what is wrong with it.
    await camera.refuse(error)
    await page.reload()
    await expect(page.getByRole("heading", { name: heading })).toBeVisible()
    await fromPicture(page).setInputFiles(picture(NO_CODE))
    await says(page, "لا نجد رمزاً في هذه الصورة.")
    await expect(page.getByRole("heading", { name: heading })).toBeVisible()
    await fromPicture(page).setInputFiles(picture(drawCode(LAMA.code)))
    await says(page, LAMA.name)
    expect(asked).toEqual([LAMA.code])
  })
}

test("how to allow the camera is said in the words of the phone", async ({
  page,
}) => {
  await signUp(page)
  await withAccounts(page)
  await playCamera(page, { refuses: "NotAllowedError" })
  await page.goto("/scan")
  await says(page, /في كروم.*«الأذونات»، واسمح بالكاميرا/)

  // The installed app has no menu of the browser.
  await page.addInitScript(() => {
    Object.defineProperty(navigator, "standalone", { value: true })
  })
  await page.reload()
  await says(page, /افتح كروم.*اضغط على عنوان بايزو، واسمح بها/)

  // An iPhone asks again after a tap, in the browser and in the installed app.
  await page.addInitScript(() => {
    Object.defineProperty(navigator, "userAgent", {
      value: "Mozilla/5.0 (iPhone; CPU iPhone OS 18_5 like Mac OS X)",
    })
  })
  await page.reload()
  await says(page, /اضغط «حاول مرة أخرى».*اختر «السماح»/)
})

test("whoever allows it in the phone's settings and comes back finds the camera on", async ({
  page,
}) => {
  await signUp(page)
  await withAccounts(page)
  await noArrivals(page)
  const camera = await playCamera(page, { refuses: "NotAllowedError" })
  await page.goto("/scan")
  await says(page, "لا يستطيع بايزو استخدام الكاميرا")

  await look(page, "away")
  await camera.refuse(undefined)
  await look(page, "back")

  await says(page, AIM)
  expect(await camera.isOn()).toBe(true)
})

/** Somebody looks at another app, or comes back. */
const look = (page: Page, where: "away" | "back") =>
  page.evaluate(
    (state) => {
      Object.defineProperty(document, "visibilityState", {
        value: state,
        configurable: true,
      })
      document.dispatchEvent(new Event("visibilitychange", { bubbles: true }))
    },
    where === "away" ? "hidden" : "visible",
  )

test("the camera is off as soon as nobody aims it: in another app, on another page, and when something takes it away", async ({
  page,
}) => {
  const { camera } = await openScan(page)
  expect(await camera.isOn()).toBe(true)

  await look(page, "away")
  await expect.poll(() => camera.isOn()).toBe(false)
  await look(page, "back")
  await says(page, AIM)
  expect(await camera.isOn()).toBe(true)

  await camera.end()
  await says(page, "الكاميرا غير متاحة")
  expect(await camera.isOn()).toBe(false)
  await button(page, "حاول مرة أخرى").tap()
  await says(page, AIM)
  expect(await camera.isOn()).toBe(true)

  for (const { leave, path } of [
    { leave: page.getByRole("link", { name: "الحركات" }), path: "/activity" },
    { leave: byPhone(page), path: "/pay/phone" },
  ]) {
    await page.goto("/scan")
    await says(page, AIM)
    expect(await camera.isOn()).toBe(true)
    await leave.tap()
    await expect(page).toHaveURL(path)
    await expect.poll(() => camera.isOn()).toBe(false)
  }
})

test("a camera that is taken away in the moment between a picture and its reading is said too", async ({
  page,
}) => {
  const { camera } = await openScan(page)
  await page.evaluate(() => {
    const take = window.createImageBitmap.bind(window)
    window.createImageBitmap = async (from: ImageBitmapSource) => {
      const picture = await take(from)
      ;(window as unknown as { camera: { end: () => void } }).camera.end()
      return picture
    }
  })

  await says(page, "الكاميرا غير متاحة")
  expect(await camera.isOn()).toBe(false)
})

test("a camera that comes only after somebody has left goes off again at once", async ({
  page,
}) => {
  await signUp(page)
  await withAccounts(page)
  await noArrivals(page)
  const camera = await playCamera(page, { waits: true })
  await page.goto("/scan")
  await expect.poll(async () => (await camera.asked()).length).toBe(1)

  await page.getByRole("link", { name: "ملفي" }).tap()
  await expect(title(page)).toHaveText("ملفي")
  await camera.answer()

  await expect
    .poll(() =>
      page.evaluate(
        () =>
          (window as unknown as { camera: { tracks: unknown[] } }).camera.tracks
            .length,
      ),
    )
    .toBe(1)
  await expect.poll(() => camera.isOn()).toBe(false)
})

test("while the app is locked the camera is off, and after the PIN nobody is chosen", async ({
  page,
}) => {
  await page.clock.install()
  const { camera } = await openScan(page)

  await waitUntilLocked(page)
  await expect(title(page)).toHaveText("اكتب رقمك السري لفتح بايزو")
  await expect.poll(() => camera.isOn()).toBe(false)

  await tapPin(page)
  await says(page, AIM)
  await camera.sees(drawCode(LAMA.code))
  await says(page, LAMA.name)
  await waitUntilLocked(page)
  await expect(title(page)).toHaveText("اكتب رقمك السري لفتح بايزو")
  await camera.sees()
  await tapPin(page)

  await says(page, AIM)
  await expect(page.getByText(LAMA.name)).toHaveCount(0)
})

test("the server's lock takes the place of the question whose code it is", async ({
  page,
}) => {
  const camera = await playCamera(page)
  const number = await signUp(page)
  await withAccounts(page)
  await noArrivals(page)
  await page.goto("/scan")
  await says(page, AIM)
  lockOnServer(number)

  await camera.sees(drawCode(LAMA.code))

  await expect(title(page)).toHaveText("اكتب رقمك السري لفتح بايزو")
  await expect.poll(() => camera.isOn()).toBe(false)
})

test("no other page asks for the camera", async ({ page }) => {
  await signUp(page)
  await withAccounts(page)
  const camera = await playCamera(page)
  for (const path of [
    "/",
    "/pay",
    "/pay/phone",
    "/receive",
    "/activity",
    "/me",
  ]) {
    await page.goto(path)
    await expect(title(page)).toBeVisible()
    expect(await camera.asked(), path).toEqual([])
  }
})

test("without a bank, Scan leads to linking one, and leaves the camera alone", async ({
  page,
}) => {
  await signUp(page)
  const camera = await playCamera(page)
  await page.goto("/scan")

  await expect(page.getByText("اربط حسابك أولاً")).toBeVisible()
  expect(await camera.asked()).toEqual([])
})

withServer(
  "without a connection Scan says so in place of the camera, and goes on when it is back",
  async ({ page, server }) => {
    await withAccounts(page)
    await noArrivals(page)
    const camera = await playCamera(page)
    await page.goto(server.url)
    await expect(title(page)).toBeVisible()
    await page.getByRole("link", { name: "مسح" }).tap()
    await says(page, AIM)

    server.reachable = false
    await page.evaluate(() => window.dispatchEvent(new Event("offline")))

    await expect(page.getByText("يمكنك المسح حين يعود الاتصال")).toBeVisible()
    await expect.poll(() => camera.isOn()).toBe(false)

    server.reachable = true
    await page.evaluate(() => window.dispatchEvent(new Event("online")))
    await says(page, AIM)
    expect(await camera.isOn()).toBe(true)
  },
)

test("the reader comes from our own address and only with Scan, and the app itself may still run no WebAssembly", async ({
  page,
  baseURL,
}) => {
  const { origin } = new URL(baseURL!)
  await signUp(page)
  await withAccounts(page)
  const camera = await playCamera(page)
  await withPeople(page)
  const asked: string[] = []
  page.on("request", (request) => asked.push(request.url()))
  const refused: string[] = []
  page.on("console", (message) => {
    if (message.type() === "error") refused.push(message.text())
  })
  // The worker's own requests show only here.
  const [policy] = await Promise.all([
    page
      .waitForResponse(/\/assets\/qr-reader-/)
      .then((answer) => answer.headerValue("content-security-policy")),
    page
      .context()
      .waitForEvent("response", (answer) => answer.url().endsWith(".wasm")),
    page.goto("/scan"),
  ])
  await says(page, AIM)
  await camera.sees(drawCode(LAMA.code))
  await says(page, LAMA.name)

  expect(policy).toBe(
    "default-src 'none'; script-src 'wasm-unsafe-eval'; connect-src 'self'",
  )
  expect(asked.filter((url) => !url.startsWith(origin))).toEqual([])
  expect(refused).toEqual([])
  const page_ = await page.request.get("/")
  expect(page_.headers()["content-security-policy"]).not.toContain("wasm")
  await expect(
    page.evaluate(() =>
      WebAssembly.compile(new Uint8Array([0, 97, 115, 109, 1, 0, 0, 0])),
    ),
  ).rejects.toThrow(/Content Security Policy|unsafe-eval/)
})

/** The browser's own reader, which Linux doesn't have. It gives back what it is told, so this only shows that the app asks it rightly. */
const playDetector = (
  page: Page,
  how: { formats: string[]; reads?: string; fails?: boolean },
) =>
  page.addInitScript(({ formats, reads, fails }) => {
    const detector = { asked: 0, pictures: [] as string[] }
    Object.assign(window, {
      detector,
      BarcodeDetector: class {
        static getSupportedFormats(): Promise<string[]> {
          return Promise.resolve(formats)
        }
        detect(picture: unknown) {
          detector.asked++
          detector.pictures.push(Object.prototype.toString.call(picture))
          if (fails)
            return Promise.reject(new DOMException("No", "UnknownError"))
          return Promise.resolve(reads ? [{ rawValue: reads }] : [])
        }
      },
    })
  }, how)

test("a browser that can read codes itself fetches no other reader", async ({
  page,
}) => {
  await playDetector(page, { formats: ["ean_13", "qr_code"], reads: LAMA.code })
  const asked: string[] = []
  page.on("request", (request) => asked.push(request.url()))
  await signUp(page)
  await withAccounts(page)
  await playCamera(page)
  await withPeople(page)
  await page.goto("/scan")

  await says(page, LAMA.name)
  expect(asked.filter((url) => url.includes("qr-reader"))).toEqual([])
  expect(
    await page.evaluate(
      () =>
        (window as unknown as { detector: { pictures: string[] } }).detector
          .pictures,
    ),
  ).toContain("[object ImageBitmap]")
})

for (const { why, how } of [
  { why: "knows no QR codes", how: { formats: ["ean_13"] } },
  { why: "fails", how: { formats: ["qr_code"], fails: true } },
]) {
  test(`when the browser's own reader ${why}, ours takes its place`, async ({
    page,
  }) => {
    await playDetector(page, how)
    const { camera } = await openScan(page)
    await camera.sees(drawCode(LAMA.code))

    await says(page, LAMA.name)
  })
}

test("a reader that doesn't arrive is said, and can be fetched again", async ({
  page,
}) => {
  await page.clock.install()
  await signUp(page)
  await withAccounts(page)
  await noArrivals(page)
  const camera = await playCamera(page)
  await page.route(/\/assets\/qr-reader-/, (route) => route.abort())
  await page.goto("/scan")

  await expect(
    page.getByRole("heading", { name: "لم يعمل قارئ الرموز" }),
  ).toBeVisible()
  expect(await camera.isOn()).toBe(false)

  // The next time nothing comes at all, not even an error.
  await page.unroute(/\/assets\/qr-reader-/)
  await page.route(/\/assets\/qr-reader-/, () => undefined)
  await button(page, "حاول مرة أخرى").tap()
  await says(page, "نستعد لقراءة الرمز")
  // The button is gone, and a keyboard goes on from the content.
  await expect(page.getByRole("main")).toBeFocused()
  await page.clock.fastForward(60_000)
  await expect(
    page.getByRole("heading", { name: "لم يعمل قارئ الرموز" }),
  ).toBeVisible()
  expect(await camera.isOn()).toBe(false)

  await page.unroute(/\/assets\/qr-reader-/)
  await button(page, "حاول مرة أخرى").tap()
  await says(page, AIM)
})

for (const { language, theme } of LOOKS) {
  test(`Scan is accessible and fits, with and without a camera, and with a long name: ${language}, ${theme}`, async ({
    page,
  }) => {
    await page.addInitScript((settings) => {
      localStorage.setItem("payzo.preferences", settings)
    }, JSON.stringify({ language, theme }))
    await signUp(page)
    await withAccounts(page)
    await noArrivals(page)
    const camera = await playCamera(page)
    await page.route(SCAN, (route) =>
      route.fulfill({ json: { name: LONG_NAME } }),
    )
    const check = async () => {
      await expectOneSignal(page)
      await expectAccessible(page)
      await expectFits(page)
    }
    await page.goto("/scan")
    await expect.poll(() => camera.isOn()).toBe(true)
    await check()

    await camera.sees(drawCode(LAMA.code))
    await expect(page.getByText(LONG_NAME)).toBeVisible()
    await check()

    await camera.refuse("NotAllowedError")
    await page.getByRole("button").last().tap() // another one
    await expect(page.getByRole("heading", { level: 2 })).toBeVisible()
    await check()
  })
}
