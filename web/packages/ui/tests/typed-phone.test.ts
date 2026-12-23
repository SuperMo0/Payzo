import { describe, expect, test } from "vitest"
import { digitsIn, readPhone, typedPhoneText } from "../src/lib/typed-phone.ts"

/** What it is after each key, as on our own keys and on a real keyboard. */
const keyByKey = (typed: string) =>
  Array.from(typed, (_, i) => readPhone(typed.slice(0, i + 1)))

describe("the phone number of somebody else", () => {
  test.each([
    ["0944123456", "0944123456"],
    ["944123456", "0944123456"],
    ["+963944123456", "0944123456"],
    ["+963 944 123 456", "0944123456"],
    ["+9630944123456", "0944123456"],
    ["(+963) 944 123 456", "0944123456"],
    ["00963 944-123-456", "0944123456"],
    ["963944123456", "0944123456"],
    ["963963944123", "0963944123"],
    ["0963944123", "0963944123"],
    ["٠٩٤٤ ١٢٣ ٤٥٦", "0944123456"],
    ["۰۹۴۴۱۲۳۴۵۶", "0944123456"],
    ["\u2066+963 944 123 456\u2069", "0944123456"],
    ["رقمي 0944123456.", "0944123456"],
  ])("%s is one number, however it is written", (text, whole) => {
    expect(readPhone(digitsIn(text))).toEqual({ whole, missing: 0 })
  })

  // Seven numbers, also some that could be taken for the country's code, in every way in which people begin.
  const NUMBERS = [
    ...["944123456", "933000000", "963944123", "963123456"],
    ...["996396396", "909639630", "999999999"],
  ]
  test.each(["0", "", "963", "00963", "+963", "9630", "009630", "+9630"])(
    'typed after "%s", a number is whole with its last digit and at no moment before',
    (beginning) => {
      for (const number of NUMBERS) {
        // Without anything before it, this is the country's code. Whoever means 0963 types the 0.
        const isCode = beginning === "" && number.startsWith("963")
        const steps = keyByKey(beginning + number)

        const wholes = steps.map(({ whole }) => whole)
        expect(wholes.slice(0, -1)).toEqual(
          Array(steps.length - 1).fill(undefined),
        )
        expect(wholes.at(-1)).toBe(isCode ? undefined : `0${number}`)

        // One more, and it is nobody's number any more.
        if (!isCode)
          expect(readPhone(`${beginning}${number}7`)).toEqual({ missing: -1 })
      }
    },
  )

  test("the country's code and six digits is a number that isn't finished", () => {
    for (const typed of ["963944123", "+963944123", "00963944123"])
      expect(readPhone(typed)).toEqual({ missing: 3 })
  })

  // Cut to ten digits, some of these would be somebody else's number in Syria.
  test.each([
    "+961 70 123 456",
    "+962 7 9012 3456",
    "0096170123456",
    "+98 944 123 4567",
    "0098 944 123 4567",
    "+1 202 555 0123",
    "+90 5",
  ])("%s is from another country, and with no key is it from here", (text) => {
    const steps = keyByKey(digitsIn(text))
    expect(steps.at(-1)!.fault).toBe("foreign")
    expect(steps.map(({ whole }) => whole).filter(Boolean)).toEqual([])
  })

  test("without its plus, one from another country is too long, and never cut", () => {
    const steps = keyByKey("96170123456")
    expect(steps.at(-1)).toEqual({ missing: -2 })
    // Nine digits can be all of a number. Nobody knows that more will come.
    expect(steps.map(({ whole }) => whole).filter(Boolean)).toEqual([
      "0961701234",
    ])
  })

  test.each(["0944123456 / 0933123456", "0944123456 +963933123456"])(
    "two numbers in one text are none: %s",
    (text) => {
      expect(readPhone(digitsIn(text)).whole).toBeUndefined()
    },
  )

  test("says what is wrong, and how much is missing", () => {
    expect(readPhone("")).toEqual({ missing: 9 })
    expect(readPhone("0")).toEqual({ missing: 9 })
    expect(readPhone("0944")).toEqual({ missing: 6 })
    expect(readPhone("944")).toEqual({ missing: 6 })
    expect(readPhone("+963")).toEqual({ missing: 9 })
    expect(readPhone("08")).toMatchObject({ fault: "start" })
    expect(readPhone("8")).toMatchObject({ fault: "start" })
    expect(readPhone("963123")).toMatchObject({ fault: "start" })
  })

  test.each([
    ["", "western", "•••• ••• •••"],
    ["0", "western", "0••• ••• •••"],
    ["09441", "western", "0944 1•• •••"],
    ["0944123456", "western", "0944 123 456"],
    ["0944123456", "arabic", "٠٩٤٤ ١٢٣ ٤٥٦"],
    ["09441234567", "western", "0944 123 456 7"],
    ["944123", "western", "944 123 •••"],
    ["96", "western", "96• ••• •••"],
    ["963944", "western", "963 944 ••• •••"],
    ["00", "western", "00••• ••• ••• •••"],
    ["00963944123", "western", "00963 944 123 •••"],
    ["+", "western", "+••• ••• ••• •••"],
    ["+963944123456", "western", "+963 944 123 456"],
    ["+9630944123456", "western", "+963 0944 123 456"],
    ["+963944123456", "arabic", "+٩٦٣ ٩٤٤ ١٢٣ ٤٥٦"],
    ["+96170123456", "western", "+961 701 234 56"],
  ] as const)(
    "%s in %s digits is shown as it was typed, in groups",
    (typed, digits, text) => {
      // Other spaces would let the groups change places in Arabic digits.
      expect(typedPhoneText(typed, { digits })).toBe(
        text.replaceAll(" ", "\u00a0"),
      )
    },
  )
})
