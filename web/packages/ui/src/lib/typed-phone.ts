import { inDigits, toWesternDigits } from "./format.ts"
import type { Preferences } from "./preferences.ts"

/* The phone number of somebody else, while it is being typed. Whether there is such a number, only the server says. */

/** How many digits a mobile number in Syria has, with the 0 at its start. */
const LENGTH = 10

/**
 * What somebody typed or pasted, with or without the 0 or +963, as people write it in Syria: "0944123". Undefined if it can't be
 * a number from here, such as one of another country. Nothing is ever cut off: what is left could be somebody else's number.
 */
export function typedPhone(text: string) {
  const western = toWesternDigits(text)
  const digits = western.replace(/\D/g, "")
  if (western.includes("+") && !"963".startsWith(digits.slice(0, 3)))
    return undefined
  const local = digits.replace(/^(00963|963(?=\d{9}))0?/, "0")
  const phone = /^[1-9]/.test(local) ? `0${local}` : local
  return phone.length > LENGTH ? undefined : phone
}

export const missingDigits = (phone: string) => LENGTH - phone.length

/** The number in groups, and a dot for each place that is still empty: "0944 123 •••". */
export function typedPhoneText(
  phone: string,
  style: Pick<Preferences, "digits">,
) {
  const [, first, second, third] = /^(.{4})(.{3})(.{3})$/.exec(
    phone.padEnd(LENGTH, "•"),
  )!
  return inDigits(`${first} ${second} ${third}`, style)
}
