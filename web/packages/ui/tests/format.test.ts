import { describe, expect, test } from "vitest"
import {
  amountText,
  countdownText,
  formatAmount,
  formatPhone,
  toWesternDigits,
  typedFrom,
  typedText,
  waitText,
} from "../src/lib/format.ts"
import { nextTyped, typedAmount } from "../src/lib/typed-amount.ts"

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

  // A bank account can be overdrawn.
  test("below zero has a minus sign before it, in either kind of digits", () => {
    expect(formatAmount(-125_050, english).number).toBe("−1,250.50")
    expect(formatAmount(-300, arabicIndic)).toEqual({
      number: "−٣",
      unit: "ليرات",
    })
    expect(amountText(-5, arabic)).toBe("\u2066−0.05\u2069 ليرة")
  })

  test("that came in or went out can't be below zero", () => {
    expect(() => formatAmount(-100, english, "out")).toThrow(RangeError)
  })

  test.each([12.5, Number.NaN, 2 ** 53, -(2 ** 53)])(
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

  test.each([
    "1.005",
    "1e5",
    "1,250",
    "-5",
    " 5",
    ".",
    ".5",
    "1.2.3",
    "١٢",
    "12 lira",
    "99999999999999999",
  ])("%j isn't an amount somebody typed here, and is refused", (typed) => {
    expect(() => typedAmount(typed)).toThrow(RangeError)
  })

  test.each([
    [0, "0"],
    [5, "0.05"],
    [50, "0.50"],
    [125_000, "1250"],
    [125_050, "1250.50"],
    [9_007_199_254_740_991, "90071992547409.91"],
  ])("%i hundredths of a lira can be typed as %s", (amount, expected) => {
    expect(typedFrom(amount)).toBe(expected)
    expect(typedAmount(expected)).toBe(amount)
  })

  test.each([-100, 12.5, Number.NaN])("%d can't be typed", (amount) => {
    expect(() => typedFrom(amount)).toThrow(RangeError)
  })

  test("shows exactly what was typed so far, grouped", () => {
    expect(typedText("", english)).toBe("0")
    expect(typedText("1250", english)).toBe("1,250")
    expect(typedText("1250.", english)).toBe("1,250.")
    expect(typedText("1250.5", english)).toBe("1,250.5")
    expect(typedText("1250.50", arabicIndic)).toBe("١٬٢٥٠٫٥٠")
  })
})

test("digits typed on an Arabic, Persian or Kurdish keyboard become Western ones", () => {
  expect(toWesternDigits("٠٩٤٤ ١٢٣ ٤٥٦")).toBe("0944 123 456")
  expect(toWesternDigits("۰۹۴۴ ۱۲۳ ۴۵۶")).toBe("0944 123 456")
  expect(toWesternDigits("+963 944 123 456")).toBe("+963 944 123 456")
  expect(toWesternDigits("٦٧٨ سارة")).toBe("678 سارة")
})

test("a phone number that is partly hidden is grouped like any other", () => {
  expect(formatPhone("+963••••••456", english)).toBe(
    "\u2066+963\u00a0\u200e•••\u00a0•••\u200e\u00a0456\u2069",
  )
  expect(formatPhone("+963••••••456", arabicIndic)).toBe(
    "\u2066+٩٦٣\u00a0\u200e•••\u00a0•••\u200e\u00a0٤٥٦\u2069",
  )
})

describe("a wait, given in seconds", () => {
  // Rounded up, so that nobody comes back too early.
  test.each([
    [1, "دقيقة", "1 minute"],
    [60, "دقيقة", "1 minute"],
    [61, "دقيقتين", "2 minutes"],
    [180, "\u20663\u2069 دقائق", "3 minutes"],
    [600, "\u206610\u2069 دقائق", "10 minutes"],
    [900, "\u206615\u2069 دقيقة", "15 minutes"],
    [3_540, "\u206659\u2069 دقيقة", "59 minutes"],
    [3_541, "ساعة", "1 hour"],
    [3_601, "ساعتين", "2 hours"],
    [4 * 3_600, "\u20664\u2069 ساعات", "4 hours"],
    [24 * 3_600, "\u206624\u2069 ساعة", "24 hours"],
  ])("%i is counted the way people say it: %s, %s", (seconds, ar, en) => {
    expect(waitText(seconds, arabic)).toBe(ar)
    expect(waitText(seconds, english).replace(/[\u2066\u2069]/g, "")).toBe(en)
  })

  test("uses the digits the person chose", () => {
    expect(waitText(900, arabicIndic)).toBe("\u2066١٥\u2069 دقيقة")
  })
})

test("a countdown shows minutes and seconds, in the digits the person chose", () => {
  expect(countdownText(30, english)).toBe("\u20660:30\u2069")
  expect(countdownText(5, arabicIndic)).toBe("\u2066٠:٠٥\u2069")
  expect(countdownText(75, arabic)).toBe("\u20661:15\u2069")
})
