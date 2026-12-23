import { expect, type Locator, test } from "@playwright/test"
import { openStory } from "./story.ts"

/** The characters of a text in the order a person sees them, from left to right. */
const asSeen = (text: Locator) =>
  text.evaluate((element) => {
    const characters: { character: string; left: number }[] = []
    const walker = document.createTreeWalker(element, NodeFilter.SHOW_TEXT)
    for (let node = walker.nextNode(); node; node = walker.nextNode()) {
      const text = node.textContent!
      for (let index = 0; index < text.length; index++) {
        const character = text[index]!
        const range = document.createRange()
        range.setStart(node, index)
        range.setEnd(node, index + 1)
        const { width, left } = range.getBoundingClientRect()
        if (width && character.trim()) characters.push({ character, left })
      }
    }
    return characters
      .sort((one, other) => one.left - other.left)
      .map(({ character }) => character)
      .join("")
  })

test("digits look the same beside Arabic letters as on their own", async ({
  page,
}) => {
  await openStory(page, "amounts-and-phone-numbers--inside-text")
  const pictures = []
  for (const text of ["0123456789", "0123456789 ليرة"]) {
    const clip = await page.evaluate((text) => {
      document.body.innerHTML = '<p dir="ltr"></p>'
      const line = document.querySelector("p")!
      line.textContent = text
      const digits = document.createRange()
      digits.setStart(line.firstChild!, 0)
      digits.setEnd(line.firstChild!, 10)
      const { x, y, width, height } = digits.getBoundingClientRect()
      return { x, y, width: Math.floor(width), height }
    }, text)
    pictures.push(await page.screenshot({ clip }))
  }
  expect(pictures[1]!.equals(pictures[0]!)).toBe(true)
})

test("inside Arabic text, amounts and phone numbers still read from left to right", async ({
  page,
}) => {
  await openStory(page, "list--payments")

  const rent = page.getByRole("button", { name: "إيجار المحل" })
  expect(await asSeen(rent.locator("bdi"))).toBe("−450,000")

  await openStory(page, "amounts-and-phone-numbers--inside-text")
  expect(await asSeen(page.getByText("اتصل على"))).toMatch(/^\+963944123456/)
  // In a sentence too: the sign, then the number, and the word after it, to its left.
  expect(await asSeen(page.getByText("وصلك"))).toMatch(
    /^\.\p{Script=Arabic}+−200/u,
  )
  // An overdrawn account.
  expect(await asSeen(page.getByText("رصيدك"))).toMatch(
    /^\.\p{Script=Arabic}+−1,250\.50\p{Script=Arabic}+$/u,
  )
  await openStory(page, "amounts-and-phone-numbers--inside-text", {
    digits: "arabic",
  })
  expect(await asSeen(page.getByText("رصيدك"))).toContain("−١٬٢٥٠٫٥٠")
  expect(await asSeen(page.getByText("اتصل على"))).toMatch(/^\+٩٦٣٩٤٤١٢٣٤٥٦/)
})

for (const [language, digits, seen] of [
  ["ar", "western", "س.ل−1,250.50"],
  ["ar", "arabic", "س.ل−١٬٢٥٠٫٥٠"],
  ["en", "western", "−1,250.50SYP"],
  ["en", "arabic", "−١٬٢٥٠٫٥٠SYP"],
] as const)
  test(`between words in the other language, the sign stays behind its number: ${language}, ${digits} digits`, async ({
    page,
  }) => {
    await openStory(page, "amounts-and-phone-numbers--inside-text", {
      language,
      digits,
    })
    expect(await asSeen(page.locator("[data-slot=amount]"))).toBe(seen)
  })

for (const [language, sign, word] of [
  ["ar", "ل.س", "ليرة"],
  ["en", "SYP", "lira"],
] as const)
  test(`the sign beside a number is ${sign}, and a screen reader hears "${word}"`, async ({
    page,
  }) => {
    await openStory(page, "list--payments", { language })
    const rent = page.getByRole("button", { name: `−450,000 ${word}` })
    await expect(rent).toContainText(`−450,000 ${sign}`)
    await expect(page.getByRole("button", { name: sign })).toHaveCount(0)

    // Also while somebody types.
    await openStory(page, "amount-keypad--filled", { language })
    const typed = page.getByRole("status")
    await expect(typed).toHaveText(`1,250.50 ${sign}`)
    await expect(typed).toMatchAriaSnapshot(`- status: 1,250.50 ${word}`)
  })

test("with the largest text on a narrow phone, the sign stays on the line of its number, and there is room for it", async ({
  page,
}) => {
  for (const story of ["large", "inside-text"])
    for (const language of ["ar", "en"] as const) {
      await openStory(page, `amounts-and-phone-numbers--${story}`, { language })
      await page.setViewportSize({ width: 320, height: 640 })
      const apart = await page
        .locator("[data-slot=amount]")
        .evaluateAll((amounts) => {
          document.documentElement.style.fontSize = "200%"
          const place = (node: Node) => {
            const range = document.createRange()
            range.selectNodeContents(node)
            return range.getBoundingClientRect()
          }
          return amounts
            .filter((amount) => {
              const number = amount.querySelector("bdi")!
              const sign = document.createTreeWalker(amount, 4) // text only
              while (sign.nextNode());
              return (
                place(sign.currentNode).top > place(number).bottom ||
                amount.scrollWidth > amount.clientWidth
              )
            })
            .map((amount) => amount.textContent)
        })
      expect(apart, `${story}, ${language}`).toEqual([])
    }
})

for (const [digits, seen, heard] of [
  ["western", "+963••••••456", "رقم ينتهي بـ 456"],
  ["arabic", "+٩٦٣••••••٤٥٦", "رقم ينتهي بـ ٤٥٦"],
] as const) {
  test(`a number that is mostly hidden reads from left to right, and is short to hear: ${digits}`, async ({
    page,
  }) => {
    await openStory(page, "amounts-and-phone-numbers--hidden-number", {
      digits,
    })

    const number = page.getByRole("img", { name: heard })
    expect(await asSeen(number)).toBe(seen)
  })
}
