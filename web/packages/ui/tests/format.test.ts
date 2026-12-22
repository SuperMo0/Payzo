import { describe, expect, test } from "vitest"
import {
  amountText,
  formatAmount,
  formatPhone,
  nextTyped,
  typedAmount,
  typedText,
} from "../src/lib/format.ts"

const arabic = { language: "ar", digits: "western" } as const
const arabicIndic = { language: "ar", digits: "arabic" } as const
const english = { language: "en", digits: "western" } as const

describe("an amount, given in hundredths of a lira", () => {
  test.each([
    [0, "0"],
    [100, "1"],
    [99_900, "999"],
    [125_000, "1,250"],
    [5_000_000, "50,000"],
    [30_000_000_00, "30,000,000"],
  ])("%i has no fraction when there is none: %s", (amount, expected) => {
    expect(formatAmount(amount, english).number).toBe(expected)
  })

  test.each([
    [5, "0.05"],
    [50, "0.50"],
    [125_050, "1,250.50"],
    [123_456_789, "1,234,567.89"],
    [9_007_199_254_740_991, "90,071,992,547,409.91"],
  ])("%i always shows two places of its fraction: %s", (amount, expected) => {
    expect(formatAmount(amount, english).number).toBe(expected)
  })

  test("uses the digits the person chose, in either language", () => {
    expect(formatAmount(123_456_789, arabic).number).toBe("1,234,567.89")
    expect(formatAmount(123_456_789, arabicIndic).number).toBe("١٬٢٣٤٬٥٦٧٫٨٩")
    expect(
      formatAmount(125_000, { language: "en", digits: "arabic" }).number,
    ).toBe("١٬٢٥٠")
  })

  // Three to ten of something takes the plural in Arabic: ٣ ليرات, but ١١ ليرة.
  test.each([
    [0, "ليرة"],
    [100, "ليرة"],
    [200, "ليرة"],
    [300, "ليرات"],
    [1_000, "ليرات"],
    [1_100, "ليرة"],
    [10_000, "ليرة"],
    [10_500, "ليرات"],
    [550, "ليرة"],
    [125_000, "ليرة"],
  ])("%i is counted the Arabic way: %s", (amount, expected) => {
    expect(formatAmount(amount, arabic).unit).toBe(expected)
  })

  test("is always lira in English", () => {
    expect(formatAmount(100, english).unit).toBe("lira")
    expect(formatAmount(125_000, english).unit).toBe("lira")
  })

  test("can say which way the money went", () => {
    expect(formatAmount(125_000, english, "out").number).toBe("−1,250")
    expect(formatAmount(125_000, arabicIndic, "in").number).toBe("+١٬٢٥٠")
  })

  test("keeps its number left to right inside a sentence", () => {
    expect(amountText(125_000, arabic, "out")).toBe("\u2066−1,250\u2069 ليرة")
    expect(amountText(125_000, english)).toBe("\u20661,250\u2069 lira")
  })

  test.each([12.5, -100, Number.NaN, 2 ** 53])(
    "is refused when it is %d, because the API never sends that",
    (amount) => {
      expect(() => formatAmount(amount, english)).toThrow(RangeError)
    },
  )
})

describe("a phone number", () => {
  test("is grouped the way Syrian mobile numbers are read", () => {
    expect(formatPhone("+963944123456", english)).toBe(
      "\u2066+963\u00a0944\u00a0123\u00a0456\u2069",
    )
  })

  test("uses the digits the person chose", () => {
    expect(formatPhone("+963944123456", arabicIndic)).toBe(
      "\u2066+٩٦٣\u00a0٩٤٤\u00a0١٢٣\u00a0٤٥٦\u2069",
    )
  })

  test("from anywhere else is left as it is", () => {
    expect(formatPhone("+4915112345678", english)).toBe(
      "\u2066+4915112345678\u2069",
    )
  })
})

describe("typing an amount", () => {
  /** Presses keys one after another, starting from nothing. */
  const press = (...keys: string[]) => keys.reduce(nextTyped, "")

  test.each([
    [["1", "2", "5", "0"], "1250"],
    [["0", "5"], "5"],
    [["0", "0"], "0"],
    [[".", "5"], "0.5"],
    [["1", ".", ".", "5"], "1.5"],
    [["1", ".", "2", "3", "4"], "1.23"],
    [["1", "2", "delete"], "1"],
    [["1", "delete", "delete"], ""],
    [["1", ".", "delete"], "1"],
    [Array.from("1234567890"), "123456789"],
    [Array.from("123456789.5"), "123456789.5"],
  ])("%j gives %s", (keys, expected) => {
    expect(press(...keys)).toBe(expected)
  })

  test.each([
    ["", 0],
    ["0", 0],
    ["0.", 0],
    ["1250", 125_000],
    ["1250.", 125_000],
    ["1250.5", 125_050],
    ["0.05", 5],
    ["1.1", 110],
    ["4.35", 435], // 4.35 * 100 is 434.99999999999994
    ["123456789.99", 12_345_678_999],
  ])("%s is %i hundredths of a lira", (typed, expected) => {
    expect(typedAmount(typed)).toBe(expected)
  })

  test("shows exactly what was typed so far, grouped", () => {
    expect(typedText("", english)).toBe("0")
    expect(typedText("1250", english)).toBe("1,250")
    expect(typedText("1250.", english)).toBe("1,250.")
    expect(typedText("1250.5", english)).toBe("1,250.5")
    expect(typedText("1250.50", arabicIndic)).toBe("١٬٢٥٠٫٥٠")
  })
})
