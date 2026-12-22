import { Card } from "@payzo/ui/card"
import { Choice } from "@payzo/ui/choice"
import { useState } from "react"
import { useWords } from "./words.ts"

export default { title: "Choice" }

export const Choices = () => {
  const [when, setWhen] = useState<"all" | "in" | "out">("all")
  const words = useWords({
    ar: { label: "أظهر", all: "الكل", in: "الواردة", out: "الصادرة" },
    en: { label: "Show", all: "All", in: "Money in", out: "Money out" },
  })
  return (
    <div className="p-3">
      <Card>
        <Choice
          label={words.label}
          value={when}
          onValueChange={setWhen}
          options={(["all", "in", "out"] as const).map((value) => ({
            value,
            label: words[value],
          }))}
        />
      </Card>
    </div>
  )
}
