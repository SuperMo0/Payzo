import { inDigits, toWesternDigits } from "./format.ts"
import type { Preferences } from "./preferences.ts"

/*
 * The phone number of somebody else, while it is being typed. Every digit is kept as it was typed or pasted, and all of them decide
 * whether this is a number: a part of one can be the number of a stranger. Whether anybody has it, only the server says.
 *
 * Google's library for phone numbers (libphonenumber-js) can't decide it: for that, "963944123", where three digits are missing, is
 * 0963 944 123. And its smallest build is 9.5 kB, against less than 1 for this. The server uses it, for what only it can know: which
 * numbers there are.
 */

/** Of Syria. Digits that begin with it are never a number without its 0. Whoever means 0963… types the 0. */
const CODE = "963"
/** How many digits a mobile number in Syria has, without the 0 at its start. */
const LENGTH = 9

/** What counts of a text: its digits, and a plus. */
export const digitsIn = (text: string) =>
  toWesternDigits(text).replace(/[^\d+]/g, "")

type ReadPhone = {
  /** All of the number, always written the same way: "0944123456". Missing until it is there, and when it is too long. */
  whole?: string
  /** How many digits are missing. Below zero, there are too many. */
  missing: number
  /** It is from another country, or doesn't begin as a mobile number does. No more digits can make it one. */
  fault?: "foreign" | "start"
}

/** Reads what `digitsIn` has left, in every way in which people write a number in Syria: 0944…, 944…, 963944…, 00963944…, +963944… */
export function readPhone(typed: string): ReadPhone {
  const parts = /^(\+|00)?(\d*)$/.exec(typed)
  const [, abroad, digits = ""] = parts ?? []
  const hasCode = digits.startsWith(CODE) && (!!abroad || digits.length > 11)
  // With a plus in the middle it is more than one number, or none.
  if (!parts || (abroad && !hasCode && !CODE.startsWith(digits)))
    return { missing: 0, fault: "foreign" }
  const local = hasCode ? digits.slice(CODE.length) : abroad ? "" : digits
  const number = local.replace(/^0/, "")
  const missing = LENGTH - number.length
  if (/^[^9]/.test(number)) return { missing, fault: "start" }
  return missing === 0 ? { whole: `0${number}`, missing } : { missing }
}

/**
 * What was typed, in groups, and a dot for each place that is still empty: "0944 123 •••" or "+963 944 123 •••". The spaces don't
 * break, and keep the groups in their order also in Arabic digits.
 */
export function typedPhoneText(
  typed: string,
  style: Pick<Preferences, "digits">,
) {
  const [, code = "", local = ""] = /^(\+\d{0,3}|00\d{0,3}|963)?(.*)$/.exec(
    typed,
  )!
  const isForeign = readPhone(typed).fault === "foreign"
  const first = local.startsWith("0") || !typed ? 4 : 3
  const all = local.padEnd(isForeign ? 0 : first + 6, "•")
  const groups = [
    isForeign ? code : code.padEnd(PLACES[code[0]!] ?? 0, "•"),
    all.slice(0, first),
    all.slice(first, first + 3),
    all.slice(first + 3, first + 6),
    all.slice(first + 6), // too many
  ]
  return inDigits(groups.filter(Boolean).join("\u00a0"), style)
}

/** How long the country's code is, by its first letter. */
const PLACES: Record<string, number> = { "+": 4, "0": 5 }
