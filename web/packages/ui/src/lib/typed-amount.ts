/* An amount while it is being typed: text such as "1250.5". Only screens with keys for an amount need this. */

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
