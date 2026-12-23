import { useTranslation } from "react-i18next"
import { type Preferences, useLook } from "./look.ts"

/*
 * How Payzo writes days and times. All of them are in Damascus time, as the banks' days and the limits are, also on a
 * phone that is set to another one. The names of the months are those that people in Syria use.
 */
const ZONE = "Asia/Damascus"
export const LANGUAGES = { ar: "ar-SY", en: "en-GB" }
export const DIGITS = { western: "latn", arabic: "arab" }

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

const isTime = (at: Date) => !Number.isNaN(at.getTime())

const DAY = new Intl.DateTimeFormat("en-CA", { timeZone: ZONE })
/** The day in Damascus, such as "2026-12-20". The same for two times on one day. Nothing for something that is no time. */
export const dayOf = (at: string | Date) => {
  const date = new Date(at)
  return isTime(date) ? DAY.format(date) : ""
}

const A_DAY = 86_400_000 // Damascus doesn't change its clocks any more

const told = new Set<string>()

/**
 * Writes the times that the API sends, in the person's language and digits. For something that is no time it writes nothing: a page
 * that says where the money is must not break because of it.
 * @param onError Hears of each such thing once. An app sends it to telemetry.
 */
export function useDates(onError: (error: Error) => void) {
  const look = useLook()
  const { t } = useTranslation("ui")

  const writeOnly = (at: string, form: keyof typeof FORMS) => {
    const date = new Date(at)
    if (isTime(date)) return write(date, form, look)
    if (!told.has(at)) {
      told.add(at)
      onError(new RangeError("The API sent something that is no time"))
    }
    return ""
  }
  const time = (at: string) => writeOnly(at, "time")
  const day = (at: string) => {
    const now = Date.now()
    const it = dayOf(at)
    if (it === dayOf(new Date(now))) return t("today")
    if (it === dayOf(new Date(now - A_DAY))) return t("yesterday")
    const isThisYear = it.slice(0, 4) === dayOf(new Date(now)).slice(0, 4)
    return writeOnly(at, isThisYear ? "day" : "dayOfYear")
  }
  return {
    time,
    /** "Today", "Yesterday" or "Sunday 20 December". */
    day,
    /** Such as "Today 10:31". */
    when: (at: string) => `${day(at)} ${time(at)}`.trim(),
    /** For something that is read on another day, such as a receipt: "20 December 2026, 10:31". */
    date: (at: string) => {
      const comma = look.language === "ar" ? "،" : ","
      const day = writeOnly(at, "dayOfYear")
      return day && `${day}${comma} ${time(at)}`
    },
    isToday: (at: string) => dayOf(at) === dayOf(new Date()),
  }
}
