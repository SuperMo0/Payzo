import { Button } from "@payzo/ui/button"
import { CodeField } from "@payzo/ui/code-field"
import { Form } from "@payzo/ui/form"
import { useId, useState } from "react"
import { useTranslation } from "react-i18next"

/**
 * For somebody whose number can get no more codes, because others asked for them or guessed at them. Those messages
 * came to this person, and whoever knows a code from one of them gets another. `onSend` answers what is wrong with
 * the code, if anything is.
 */
export function ReceivedCode({
  onSend,
}: {
  onSend: (code: string) => Promise<string | undefined>
}) {
  const { t } = useTranslation()
  const titleId = useId()
  const textId = useId()
  const [code, setCode] = useState("")
  const [sending, setSending] = useState(false)
  const [wrong, setWrong] = useState<{ code?: string }>({})

  const send = async (code: string) => {
    if (code.length < 6) {
      setWrong({ code: t("signIn.code.incomplete") })
      return
    }
    setSending(true)
    const problem = await onSend(code)
    if (problem) {
      setCode("")
      setWrong({ code: problem })
    }
    setSending(false)
  }

  return (
    <section className="mt-5 rounded-panel panel p-5 text-start">
      <h2 id={titleId} className="text-lg">
        {t("signIn.received.title")}
      </h2>
      <p id={textId} className="mt-1 text-sm text-muted">
        {t("signIn.received.text")}
      </p>
      <Form
        className="mt-4"
        aria-labelledby={titleId}
        errors={wrong}
        onFormSubmit={() => void send(code)}
      >
        <CodeField
          aria-describedby={textId}
          label={t("signIn.received.label")}
          error={wrong.code}
          readOnly={sending}
          value={code}
          onValueChange={(code) => {
            setCode(code)
            setWrong({})
          }}
          onComplete={(code) => void send(code)}
        />
        <Button type="submit" variant="secondary" wide busy={sending}>
          {t("signIn.received.send")}
        </Button>
      </Form>
    </section>
  )
}
