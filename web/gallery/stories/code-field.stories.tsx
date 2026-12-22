import { Card } from "@payzo/ui/card"
import { CodeField } from "@payzo/ui/code-field"
import { useState } from "react"
import { useWords } from "./words.ts"

export default { title: "Code field" }

const useExample = () =>
  useWords({
    ar: {
      label: "الرمز",
      hint: "ستة أرقام أرسلناها إلى هاتفك",
      wrong: "الرمز غير صحيح. حاول مرة أخرى.",
      last: "آخر رمز وصل",
      none: "لا شيء",
      times: "عدد المرات",
    },
    en: {
      label: "Code",
      hint: "Six digits we sent to your phone",
      wrong: "That code isn’t right. Try again.",
      last: "The last code that arrived",
      none: "none",
      times: "Times",
    },
  })

/** Hands the code over when the sixth digit is there. Try pasting a whole message. */
export const Code = () => {
  const words = useExample()
  const [code, setCode] = useState("")
  const [arrived, setArrived] = useState<string[]>([])
  return (
    <Card className="m-3 flex flex-col gap-4">
      <CodeField
        label={words.label}
        hint={words.hint}
        value={code}
        onValueChange={setCode}
        onComplete={(code) => {
          setArrived((earlier) => [...earlier, code])
        }}
      />
      <p>
        {words.last}: {arrived.at(-1) ?? words.none}
      </p>
      <p>
        {words.times}: {arrived.length}
      </p>
    </Card>
  )
}

export const WithError = () => {
  const words = useExample()
  const [code, setCode] = useState("481517")
  return (
    <Card className="m-3">
      <CodeField
        label={words.label}
        error={words.wrong}
        value={code}
        onValueChange={setCode}
        onComplete={setCode}
      />
    </Card>
  )
}
