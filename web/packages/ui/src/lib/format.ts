import type { Preferences } from "./preferences.ts"

/*
 * How Payzo writes amounts and phone numbers. Nothing else in the apps formats them.
 *
 * An amount is a whole number of hundredths of a lira, as the API sends it. It is only ever cut
 * into pieces of text here, never added or multiplied, so nothing can be lost to rounding.
 */

type Style = Pick<Preferences, "language" | "digits">

/** Whether the money came in or went out, seen by the person who is looking. */
export type Direction = "in" | "out"

const SIGNS = { in: "+", out: "−" }

// Named here, not taken from the phone, so that every phone writes the same amount the same way.
const NUMBERS = {
  western: new Intl.NumberFormat("en"),
  arabic: new Intl.NumberFormat("ar-EG", { numberingSystem: "arab" }),
}
const DECIMAL_POINT = { western: ".", arabic: "٫" }
const ARABIC_COUNT = new Intl.PluralRules("ar")

/** Keeps a number left to right inside Arabic text, using invisible characters. */
const leftToRight = (text: string) => `\u2066${text}\u2069`

/** Writes 0 to 9 with the digits the person chose. */
export const inDigits = (text: string, { digits }: Pick<Style, "digits">) =>
  digits === "arabic"
    ? text.replace(/\d/g, (digit) => "٠١٢٣٤٥٦٧٨٩"[Number(digit)]!)
    : text

/** An amount in two parts, because the word is often shown smaller than the number. */
export function formatAmount(
  amount: number,
  style: Style,
  direction?: Direction,
) {
  if (!Number.isSafeInteger(amount) || amount < 0)
    throw new RangeError("An amount is a whole number of hundredths of a lira")

  const hundredths = String(amount).padStart(3, "0")
  const lira = hundredths.slice(0, -2)
  const fraction = hundredths.slice(-2)
  return {
    number:
      (direction ? SIGNS[direction] : "") +
      typedText(fraction === "00" ? lira : `${lira}.${fraction}`, style),
    unit: unit(fraction === "00" ? Number(lira) : undefined, style),
  }
}

/** An amount as plain text, for sentences and labels. On a screen, prefer `Amount`. */
export function amountText(
  amount: number,
  style: Style,
  direction?: Direction,
) {
  const { number, unit } = formatAmount(amount, style, direction)
  return `${leftToRight(number)} ${unit}`
}

/** "lira", or in Arabic the form that goes with the count. `lira` is undefined for a fraction. */
function unit(lira: number | undefined, { language }: Style) {
  if (language === "en") return "lira"
  return lira !== undefined && ARABIC_COUNT.select(lira) === "few"
    ? "ليرات"
    : "ليرة"
}

/** A phone number in its international form, such as +963944123456, always on one line. */
export function formatPhone(phone: string, style: Style) {
  const grouped = phone.replace(
    /^(\+963)(\d{3})(\d{3})(\d{3})$/,
    "$1\u00a0$2\u00a0$3\u00a0$4",
  )
  return leftToRight(inDigits(grouped, style))
}

/* An amount being typed is kept as text such as "1250.5" until the person is done. */

/** Enough for 999,999,999 lira. The real limits are checked by the server. */
const MOST_DIGITS = 9

/** The text after pressing one more key: a digit, "." or "delete". */
export function nextTyped(typed: string, key: string) {
  if (key === "delete") return typed.slice(0, -1)
  const [lira = "", fraction] = typed.split(".")
  if (key === ".") return fraction === undefined ? `${lira || "0"}.` : typed
  if (fraction !== undefined) return fraction.length < 2 ? typed + key : typed
  if (lira === "0") return key
  return lira.length < MOST_DIGITS ? typed + key : typed
}

/** What was typed, as the API wants it: a whole number of hundredths of a lira. */
export function typedAmount(typed: string) {
  const [lira = "", fraction = ""] = typed.split(".")
  return Number(lira + fraction.padEnd(2, "0"))
}

/** What was typed, as it is shown. */
export function typedText(typed: string, style: Style) {
  const [lira, fraction] = typed.split(".")
  const grouped = NUMBERS[style.digits].format(BigInt(lira || "0"))
  return fraction === undefined
    ? grouped
    : grouped + DECIMAL_POINT[style.digits] + inDigits(fraction, style)
}
