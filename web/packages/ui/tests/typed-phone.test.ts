import { describe, expect, test } from "vitest"
import {
  missingDigits,
  typedPhone,
  typedPhoneText,
} from "../src/lib/typed-phone.ts"

describe("the phone number of somebody else", () => {
  test.each([
    ["0944123456", "0944123456"],
    ["944123456", "0944123456"],
    ["+963944123456", "0944123456"],
    ["+963 944 123 456", "0944123456"],
    ["+9630944123456", "0944123456"],
    ["00963 944-123-456", "0944123456"],
    ["963944123456", "0944123456"],
    ["٠٩٤٤ ١٢٣ ٤٥٦", "0944123456"],
    ["۰۹۴۴۱۲۳۴۵۶", "0944123456"],
    ["\u2066+963 944 123 456\u2069", "0944123456"],
    ["رقمي 0944123456.", "0944123456"],
  ])("%s is one number, however it is written", (text, phone) => {
    expect(typedPhone(text)).toBe(phone)
  })

  test("grows with each key", () => {
    let phone = ""
    const seen: string[] = []
    for (const key of "0944123456") {
      phone = typedPhone(phone + key)!
      seen.push(phone)
    }
    expect(seen.slice(0, 3)).toEqual(["0", "09", "094"])
    expect(phone).toBe("0944123456")
    expect(typedPhone(`${phone}7`)).toBeUndefined()
  })

  // Cut to ten digits, each of the first four would be somebody else's number in Syria.
  test.each([
    "+961 70 123 456",
    "+962 7 9012 3456",
    "0096170123456",
    "96170123456",
    "+1 202 555 0123",
    "+90 5",
    "0944123456 / 0933123456",
  ])("%s is no number from here, and never cut to one", (text) => {
    expect(typedPhone(text)).toBeUndefined()
  })

  test("says how much is missing", () => {
    expect(missingDigits("")).toBe(10)
    expect(missingDigits("0944")).toBe(6)
    expect(missingDigits("0944123456")).toBe(0)
  })

  test.each([
    ["", "western", "•••• ••• •••"],
    ["09441", "western", "0944 1•• •••"],
    ["0944123456", "western", "0944 123 456"],
    ["0944123456", "arabic", "٠٩٤٤ ١٢٣ ٤٥٦"],
  ] as const)("%s in %s digits is shown in groups", (phone, digits, text) => {
    expect(typedPhoneText(phone, { digits })).toBe(text)
  })
})
