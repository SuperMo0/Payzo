import { expect, type Page, test } from "@playwright/test"
import { openStory } from "./story.ts"

const tap = async (page: Page, digits: string) => {
  for (const digit of digits)
    await page.getByRole("button", { name: digit, exact: true }).tap()
}

test("a wrong PIN is refused, and can be tried again straight away", async ({
  page,
}) => {
  await openStory(page, "pin-pad--pin")

  await tap(page, "111111")
  await expect(page.getByRole("alert")).toHaveText(
    "الرقم السري غير صحيح. حاول مرة أخرى.",
  )
  await tap(page, "24689")
  await expect(page.getByRole("alert")).toBeHidden()
  await page.getByRole("button", { name: "حذف آخر رقم" }).tap()
  await tap(page, "01")

  await expect(page.getByText("الرقم السري صحيح")).toBeVisible()
})

test("a digit that was typed keeps the ring around its place", async ({
  page,
}) => {
  await openStory(page, "pin-pad--pin")
  await tap(page, "2")
  const ball = page.locator(".ball.scale-100")
  await expect(ball).toHaveCount(1)

  const picture = await ball.locator("..").screenshot()
  const atItsEdge = await page.evaluate(async (data) => {
    const image = new Image()
    image.src = `data:image/png;base64,${data}`
    await image.decode()
    const { width, height } = image
    const canvas = new OffscreenCanvas(width, height).getContext("2d")!
    canvas.drawImage(image, 0, 0)
    // One of our pixels from the side, halfway up. The ring is two wide.
    const x = Math.round(devicePixelRatio)
    return [...canvas.getImageData(x, height / 2, 1, 1).data.slice(0, 3)]
  }, picture.toString("base64"))

  const LINE_STRONG = [95, 108, 176]
  for (const [index, value] of LINE_STRONG.entries())
    expect(Math.abs(atItsEdge[index]! - value), String(atItsEdge)).toBeLessThan(
      16,
    )
})

test("what stands above the pad isn't part of it, but a PIN can be typed from there", async ({
  page,
}) => {
  await openStory(page, "pin-pad--beside-face-id")
  const faceId = page.getByRole("button", { name: "فتح القفل" })
  const pad = page.getByRole("group", { name: "أو اكتب رقمك السري" })

  await expect(page.getByRole("heading", { level: 1 })).toBeVisible()
  await expect(pad.getByRole("heading", { level: 1 })).toHaveCount(0)
  await expect(pad.getByRole("button")).toHaveCount(11) // only its keys

  await faceId.focus()
  await page.keyboard.type("24")
  await expect(pad.getByRole("status")).toHaveText("أدخلت 2 من 6")
})

test("a PIN can be typed on a keyboard", async ({ page }) => {
  await openStory(page, "pin-pad--pin")
  await page.keyboard.press("Tab")
  await page.keyboard.type("246801")

  await expect(page.getByText("الرقم السري صحيح")).toBeVisible()
})

/** Counts the PINs the pad hands over. The story says so in the console. */
function countSent(page: Page) {
  const sent = { times: 0 }
  page.on("console", (message) => {
    if (message.text() === "The PIN was sent") sent.times++
  })
  return sent
}

test("a key that is held down doesn't try one PIN after another", async ({
  page,
}) => {
  const sent = countSent(page)
  await openStory(page, "pin-pad--pin")
  const status = page.getByRole("status")

  await page.keyboard.press("Tab")
  for (let time = 0; time < 20; time++) await page.keyboard.down("1")
  await page.keyboard.up("1")
  await expect(status).toHaveText("أدخلت 1 من 6")
  // Enter taps the key that has the focus, again and again for as long as it is held.
  for (let time = 0; time < 20; time++) await page.keyboard.down("Enter")
  await page.keyboard.up("Enter")
  await expect(status).toHaveText("أدخلت 2 من 6")
  expect(sent.times).toBe(0)
})

test("after the right PIN, the pad stays full until the next screen", async ({
  page,
}) => {
  const sent = countSent(page)
  await page.clock.install()
  await openStory(page, "pin-pad--pin")
  await page.keyboard.press("Tab")
  const pad = page.getByRole("group")
  // From here on, time passes only when the test says so, however slow the computer is.
  await page.clock.pauseAt(Date.now() + 60_000)

  await page.keyboard.type("246801")
  // The answer takes 0.8 seconds, and the next screen as long again.
  for (let time = 0; time < 12; time++) {
    await expect(pad.getByRole("status")).toHaveText("جارٍ التحقق…")
    await page.keyboard.type("111111")
    await page.clock.runFor(100)
  }
  await page.clock.runFor(400)

  await expect(page.getByText("الرقم السري صحيح")).toBeVisible()
  expect(sent.times).toBe(1)
})

test("when a PIN can't be checked, the pad says why, and the error is recorded", async ({
  page,
}) => {
  const recorded: string[] = []
  page.on("console", (message) => {
    if (message.type() === "error") recorded.push(message.text())
  })
  const unnoticed: Error[] = []
  page.on("pageerror", (error) => unnoticed.push(error))
  await openStory(page, "pin-pad--offline")

  await tap(page, "246801")

  await expect(page.getByRole("alert")).toHaveText(
    "تعذّر الاتصال ببايزو الآن. تأكد من اتصالك بالإنترنت، ثم حاول مرة أخرى.",
  )
  await expect(page.getByRole("status")).toBeEmpty()
  expect(recorded.join()).toContain("No answer")
  expect(unnoticed).toEqual([])
  await tap(page, "2")
  await expect(page.getByRole("status")).toHaveText("أدخلت 1 من 6")
})

test("a screen reader hears how many digits there are, never which", async ({
  page,
}) => {
  await openStory(page, "pin-pad--pin")

  await tap(page, "739")
  await expect(page.getByRole("status")).toHaveText("أدخلت 3 من 6")
  await expect(page.locator("input")).toHaveCount(0)
  // Whatever was typed, the page is exactly the same.
  const after739 = await page.locator("body").innerHTML()
  for (let digit = 0; digit < 3; digit++) await page.keyboard.press("Backspace")
  await expect(page.getByRole("status")).toBeEmpty()
  await page.keyboard.type("558")
  await expect(page.getByRole("status")).toHaveText("أدخلت 3 من 6")
  expect(await page.locator("body").innerHTML()).toBe(after739)
})

test("a PIN chosen in two rounds can be typed without looking for the keys again", async ({
  page,
}) => {
  await openStory(page, "pin-pad--chosen-twice")
  await expect(page.getByRole("heading", { level: 1 })).toHaveText(
    "اختر رقماً سرياً",
  )

  await page.keyboard.type("246801")
  await expect(page.getByRole("heading", { level: 1 })).toHaveText(
    "أعد كتابة الرقم السري",
  )
  await page.keyboard.type("246802")

  // Back at the first round, which says why until something is typed.
  await expect(page.getByRole("heading", { level: 1 })).toHaveText(
    "اختر رقماً سرياً",
  )
  await expect(page.getByRole("alert")).toHaveText("الرقمان مختلفان.")
  await page.keyboard.type("2")
  await expect(page.getByRole("alert")).toBeHidden()
})

test("while something else answers, the pad stays full, and says what it waits for", async ({
  page,
}) => {
  await openStory(page, "pin-pad--for-a-payment")
  const pad = page.getByRole("group", { name: "اكتب رقمك السري" })
  await expect(pad).toBeFocused()
  await expect(pad.getByRole("heading", { level: 1 })).toHaveText(
    "إلى سارة حداد",
  )

  const said: string[] = []
  page.on("console", (message) => said.push(message.text()))
  const corner = pad.getByRole("button", { name: "ادفع ببصمة الوجه" })

  await tap(page, "111111")
  await expect(pad.getByRole("alert")).toHaveText(
    "الرقم السري غير صحيح. بقيت لك 4 محاولات.",
  )
  await corner.tap()
  await expect.poll(() => said).toEqual(["The phone is asked"])
  await tap(page, "246801")
  await expect(pad.getByRole("status")).toHaveText("نسأل البنك…")
  await expect(page.locator(".ball.scale-100")).toHaveCount(6)
  await expect(page.locator(".ball.motion-safe\\:animate-hop")).toHaveCount(6)
  await page.waitForTimeout(1_000) // longer than the answer takes
  await page.keyboard.type("1")
  await corner.tap({ force: true }) // no key does anything any more
  expect(said).toEqual(["The phone is asked"])
  await expect(pad.getByRole("status")).toHaveText("نسأل البنك…")
  await expect(page.locator(".ball.scale-100")).toHaveCount(6)
})
