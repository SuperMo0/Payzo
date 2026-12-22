import type { Preferences } from "./preferences.ts"

/*
 * How Payzo writes amounts and phone numbers. Nothing else in the apps formats them.
 *
 * An amount is a whole number of hundredths of a lira, as the API sends it. It is only ever cut
 * into pieces of text here, never added or multiplied, so nothing can be lost to rounding.
 */

type Style = Pick<Preferences, "language" | "digits">

/** Whether the money came in or went out, seen by the person who is looking. */
export type Flow = "in" | "out"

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

/** The opposite, for what people type: an Arabic, Persian or Kurdish keyboard has its own digits. */
export const toWesternDigits = (text: string) =>
  text.replace(/[٠-٩۰-۹]/g, (digit) => String(digit.charCodeAt(0) & 0xf))

/**
 * An amount as a number and the word that goes with it. Without a `flow` it can be below zero, such as the
 * balance of an overdrawn account.
 */
export function formatAmount(amount: number, style: Style, flow?: Flow) {
  const sign = flow ? SIGNS[flow] : amount < 0 ? "−" : ""
  const typed = typedFrom(flow ? amount : Math.abs(amount))
  return { number: sign + typedText(typed, style), unit: unit(typed, style) }
}

/** What stands beside a number on the screen. A screen reader would spell it out: `Amount` gives it the word. */
export const currencySign = ({ language }: Pick<Style, "language">) =>
  language === "ar" ? "ل.س" : "SYP"

/**
 * An amount as plain text, for sentences and labels. It has the word and not the sign, because it may be read
 * aloud. For an amount on its own, use `Amount`.
 */
export function amountText(amount: number, style: Style, flow?: Flow) {
  const { number, unit } = formatAmount(amount, style, flow)
  return `${leftToRight(number)} ${unit}`
}

/** "lira", or in Arabic the form that goes with the count. A fraction takes the singular. */
function unit(typed: string, { language }: Style) {
  if (language === "en") return "lira"
  return !typed.includes(".") && ARABIC_COUNT.select(Number(typed)) === "few"
    ? "ليرات"
    : "ليرة"
}

/**
 * A phone number in its international form, such as +963944123456, always on one line. The API hides
 * most of some numbers: +963••••••456.
 */
export function formatPhone(phone: string, style: Style) {
  const grouped = phone
    .replace(
      /^(\+963)([\d•]{3})([\d•]{3})(\d{3})$/,
      "$1\u00a0$2\u00a0$3\u00a0$4",
    )
    // Without these marks, Arabic digits on both sides of the dots would change places.
    .replace(/•.*•/, "\u200e$&\u200e")
  return leftToRight(inDigits(grouped, style))
}

/** An internet address such as payzo.example, for sentences. */
export const addressText = (address: string) => leftToRight(address)

/* After "بعد", where Arabic has its own forms for one, two, and three to ten. */
const MINUTES = { one: "دقيقة", two: "دقيقتين", few: "دقائق", many: "دقيقة" }
const HOURS = { one: "ساعة", two: "ساعتين", few: "ساعات", many: "ساعة" }

/** How long somebody has to wait, for "Try again in …". Rounded up to minutes, or to hours. */
export function waitText(seconds: number, style: Style) {
  const minutes = Math.ceil(seconds / 60)
  const inHours = minutes >= 60
  const count = inHours ? Math.ceil(minutes / 60) : minutes
  const number = leftToRight(inDigits(String(count), style))
  if (style.language === "en")
    return `${number} ${inHours ? "hour" : "minute"}${count === 1 ? "" : "s"}`

  const forms = inHours ? HOURS : MINUTES
  if (count === 1) return forms.one
  if (count === 2) return forms.two
  return `${number} ${ARABIC_COUNT.select(count) === "few" ? forms.few : forms.many}`
}

/** What is left of a short wait, such as 0:24. */
export const countdownText = (seconds: number, style: Style) =>
  leftToRight(
    inDigits(
      `${Math.floor(seconds / 60)}:${String(seconds % 60).padStart(2, "0")}`,
      style,
    ),
  )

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
  const [, lira = "", fraction = ""] =
    /^(?:(\d+)(?:\.(\d{0,2}))?)?$/.exec(typed) ?? []
  const amount = Number(lira + fraction.padEnd(2, "0"))
  if ((typed && !lira) || !Number.isSafeInteger(amount))
    throw new RangeError("Not an amount as `nextTyped` writes it")
  return amount
}

/** The opposite: 125050 as if somebody had typed it, "1250.50". */
export function typedFrom(amount: number) {
  if (!Number.isSafeInteger(amount) || amount < 0)
    throw new RangeError("An amount is a whole number of hundredths of a lira")
  const hundredths = String(amount).padStart(3, "0")
  const lira = hundredths.slice(0, -2)
  const fraction = hundredths.slice(-2)
  return fraction === "00" ? lira : `${lira}.${fraction}`
}

/** What was typed, as it is shown. */
export function typedText(typed: string, style: Style) {
  const [lira, fraction] = typed.split(".")
  const grouped = NUMBERS[style.digits].format(BigInt(lira || "0"))
  return fraction === undefined
    ? grouped
    : grouped + DECIMAL_POINT[style.digits] + inDigits(fraction, style)
}
