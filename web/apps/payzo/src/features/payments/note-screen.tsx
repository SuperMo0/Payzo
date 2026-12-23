import { Button } from "@payzo/ui/button"
import { Card } from "@payzo/ui/card"
import { inDigits } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { Navigate, useNavigate } from "@tanstack/react-router"
import { useId, useState } from "react"
import { useTranslation } from "react-i18next"
import { Screen } from "@/shared/screen"
import { amountOf, type Draft, usePaying } from "./paying"
import "./pay-words"

/** As many as the server takes. */
const MOST = 80

/**
 * One line, without signs that nobody sees: the server refuses those, because some turn the text beside them around. A pasted
 * text can have them.
 */
const plain = (text: string) =>
  text
    .replace(/[\u202A-\u202E\u2066-\u2069]/g, "")
    .replace(/[\p{Cc}\u2028\u2029]+/gu, " ")

export function NoteScreen() {
  const { draft } = usePaying()
  return draft ? <Note draft={draft} /> : <Navigate to="/pay" replace />
}

function Note({ draft }: { draft: Draft }) {
  const { t } = useTranslation()
  const look = useLook()
  const navigate = useNavigate()
  const { setDraft } = usePaying()
  const [note, setNote] = useState(draft.note)
  const id = useId()
  const save = () => {
    setDraft({ ...draft, note: note.trim() })
    void navigate({ ...amountOf(draft), replace: true })
  }
  return (
    <Screen title={t("pay.note.title")} back={amountOf(draft)}>
      <form
        className="flex flex-col gap-3"
        onSubmit={(event) => {
          event.preventDefault()
          save()
        }}
      >
        <Card>
          <label htmlFor={id} className="mb-3 block font-bold">
            {t("pay.note.question", { person: draft.person.name })}
          </label>
          <textarea
            id={id}
            name="note"
            data-autofocus
            rows={2}
            maxLength={MOST}
            dir="auto"
            enterKeyHint="done"
            autoComplete="off"
            aria-describedby={`${id}-about`}
            placeholder={t("pay.note.example")}
            className="block field-sizing-content min-h-20 w-full resize-none rounded-field border border-line-strong bg-control px-4 py-3 text-base placeholder:text-muted focus-visible:border-ink focus-visible:outline-offset-0"
            value={note}
            onChange={(event) => {
              setNote(plain(event.currentTarget.value))
            }}
            onKeyDown={(event) => {
              // It is one line, however long it looks. While letters are being put together, Enter belongs to the keyboard.
              if (event.key !== "Enter" || event.nativeEvent.isComposing) return
              event.preventDefault()
              save()
            }}
          />
          <p
            id={`${id}-about`}
            className="mt-2 flex flex-wrap justify-between gap-x-3 px-1 text-sm text-muted"
          >
            <span>{t("pay.note.bothh" as "pay.note.both")}</span>
            <span>
              {t("pay.note.used", {
                used: inDigits(String(note.length), look),
                most: inDigits(String(MOST), look),
              })}
            </span>
          </p>
        </Card>
        <Button type="submit" wide>
          {t("pay.note.save")}
        </Button>
      </form>
    </Screen>
  )
}
