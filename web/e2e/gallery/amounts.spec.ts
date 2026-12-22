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

test("inside Arabic text, amounts and phone numbers still read from left to right", async ({
  page,
}) => {
  await openStory(page, "list--payments")

  const rent = page.getByRole("button", { name: "أجار المحل" })
  expect(await asSeen(rent.locator("bdi"))).toBe("−450,000")

  await openStory(page, "amounts-and-phone-numbers--inside-text")
  expect(await asSeen(page.getByText("اتصل على"))).toMatch(/^\+963944123456/)
  // In a sentence too: the sign, then the number, and the word after it, to its left.
  expect(await asSeen(page.getByText("وصلك"))).toMatch(
    /^\.\p{Script=Arabic}+−200/u,
  )
})
