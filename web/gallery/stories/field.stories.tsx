import { Button } from "@payzo/ui/button"
import { Field } from "@payzo/ui/field"
import { toWesternDigits } from "@payzo/ui/lib/format"
import { type SyntheticEvent, useState } from "react"
import * as z from "zod"
import { useWords } from "./words.ts"

export default { title: "Form field" }

const Phone = z
  .string()
  .transform((typed) => toWesternDigits(typed).replaceAll(" ", ""))
  .pipe(z.string().regex(/^09\d{8}$/))

/** Press the button to see the schema's error. */
export const Fields = () => {
  const [wrong, setWrong] = useState(false)
  const words = useWords({
    ar: {
      phone: "رقم الهاتف",
      phoneHint: "رقم سوري يبدأ بـ 09",
      phoneError: "اكتب رقماً سورياً من عشر خانات يبدأ بـ 09.",
      note: "ملاحظة",
      noteHint: "يراها الطرفان",
      noteExample: "مثلاً: غداء الجمعة",
      done: "متابعة",
    },
    en: {
      phone: "Phone number",
      phoneHint: "A Syrian number that starts with 09",
      phoneError: "Enter a Syrian number of ten digits that starts with 09.",
      note: "Note",
      noteHint: "You both see it",
      noteExample: "For example: Friday lunch",
      done: "Continue",
    },
  })

  const check = (event: SyntheticEvent<HTMLFormElement>) => {
    event.preventDefault()
    const typed = new FormData(event.currentTarget).get("phone")
    const { success } = Phone.safeParse(typed)
    setWrong(!success)
    if (!success)
      event.currentTarget.querySelector<HTMLElement>("[name=phone]")?.focus()
  }
  return (
    <form noValidate className="flex flex-col gap-4 p-6" onSubmit={check}>
      <Field
        label={words.phone}
        name="phone"
        type="tel"
        autoComplete="tel"
        leftToRight
        defaultValue="0944 123"
        hint={words.phoneHint}
        error={wrong ? words.phoneError : undefined}
        onChange={() => {
          setWrong(false)
        }}
      />
      <Field
        label={words.note}
        name="note"
        autoComplete="off"
        placeholder={words.noteExample}
        hint={words.noteHint}
      />
      <Button wide type="submit">
        {words.done}
      </Button>
    </form>
  )
}

export const WithError = () => {
  const words = useWords({
    ar: {
      name: "اسمك على بايزو",
      error: "هذا الاسم مأخوذ. جرّب اسماً آخر.",
    },
    en: {
      name: "Your Payzo name",
      error: "This name is taken. Try another one.",
    },
  })
  return (
    <div className="p-6">
      <Field
        label={words.name}
        leftToRight
        defaultValue="sara"
        error={words.error}
      />
    </div>
  )
}
