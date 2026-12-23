import { inDigits, toWesternDigits } from "./format.ts"
import type { Preferences } from "./preferences.ts"

/* The phone number of somebody else, while it is being typed. Whether there is such a number, only the server says. */

/** How many digits a mobile number in Syria has, with the 0 at its start. */
const LENGTH = 10

/** What somebody typed or pasted, with or without the 0 or +963, as people write it in Syria: "0944123". */
export function typedPhone(text: string) {
  const digits = toWesternDigits(text)
    .replace(/\D/g, "")
    .replace(/^(00963|963(?=\d{9}))0?/, "0")
  return (/^[1-9]/.test(digits) ? `0${digits}` : digits).slice(0, LENGTH)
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
