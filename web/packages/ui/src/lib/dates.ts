import { useTranslation } from "react-i18next"
import { type Preferences, useLook } from "./look.ts"

/*
 * How Payzo writes days and times. All of them are in Damascus time, as the banks' days and the limits are, also on a
 * phone that is set to another one. The names of the months are those that people in Syria use.
 */
const ZONE = "Asia/Damascus"
const LANGUAGES = { ar: "ar-SY", en: "en-GB" }
const DIGITS = { western: "latn", arabic: "arab" }

const FORMS = {
  /** Such as "10:31". */
  time: { hour: "2-digit", minute: "2-digit", hourCycle: "h23" },
  /** Such as "Sunday 20 December". */
  day: { weekday: "long", day: "numeric", month: "long" },
  /** The same for another year. */
  dayOfYear: { day: "numeric", month: "long", year: "numeric" },
} satisfies Record<string, Intl.DateTimeFormatOptions>

/** Making one takes a while on a slow phone, and a list needs the same ones for every row. */
const made = new Map<string, Intl.DateTimeFormat>()

function write(
  at: Date,
  form: keyof typeof FORMS,
  { language, digits }: Pick<Preferences, "language" | "digits">,
) {
  const name = `${form} ${language} ${digits}`
  let format = made.get(name)
  if (!format) {
    format = new Intl.DateTimeFormat(LANGUAGES[language], {
      ...FORMS[form],
      timeZone: ZONE,
      numberingSystem: DIGITS[digits],
    })
    made.set(name, format)
  }
  return format.format(at)
}

const DAY = new Intl.DateTimeFormat("en-CA", { timeZone: ZONE })
/** The day in Damascus, such as "2026-12-20". The same for two times on one day. */
export const dayOf = (at: string | Date) => DAY.format(new Date(at))

const A_DAY = 86_400_000 // Damascus doesn't change its clocks any more

/** Writes the times that the API sends, in the person's language and digits. */
export function useDates() {
  const look = useLook()
  const { t } = useTranslation("ui")

  const time = (at: string) => write(new Date(at), "time", look)
  const day = (at: string) => {
    const now = Date.now()
    const it = dayOf(at)
    if (it === dayOf(new Date(now))) return t("today")
    if (it === dayOf(new Date(now - A_DAY))) return t("yesterday")
    const isThisYear = it.slice(0, 4) === dayOf(new Date(now)).slice(0, 4)
    return write(new Date(at), isThisYear ? "day" : "dayOfYear", look)
  }
  return {
    time,
    /** "Today", "Yesterday" or "Sunday 20 December". */
    day,
    /** Such as "Today 10:31". */
    when: (at: string) => `${day(at)} ${time(at)}`,
    /** For something that is read on another day, such as a receipt: "20 December 2026, 10:31". */
    date: (at: string) => {
      const comma = look.language === "ar" ? "،" : ","
      return `${write(new Date(at), "dayOfYear", look)}${comma} ${time(at)}`
    },
    isToday: (at: string) => dayOf(at) === dayOf(new Date()),
    /** Such as "2 minutes ago". */
    minutesAgo: (at: string) =>
      new Intl.RelativeTimeFormat(LANGUAGES[look.language], {
        numeric: "auto",
        numberingSystem: DIGITS[look.digits],
      } as Intl.RelativeTimeFormatOptions).format(
        -Math.max(0, Math.floor((Date.now() - Date.parse(at)) / 60_000)),
        "minute",
      ),
  }
}
