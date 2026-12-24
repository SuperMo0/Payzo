import { DIGITS, LANGUAGES } from "./dates.ts"
import type { Preferences } from "./look.ts"

/** Such as "2 minutes ago". */
export const minutesAgo = (
  at: string,
  { language, digits }: Pick<Preferences, "language" | "digits">,
) =>
  new Intl.RelativeTimeFormat(LANGUAGES[language], {
    numeric: "auto",
    numberingSystem: DIGITS[digits],
  } as Intl.RelativeTimeFormatOptions).format(
    -Math.max(0, Math.floor((Date.now() - Date.parse(at)) / 60_000)),
    "minute",
  )
