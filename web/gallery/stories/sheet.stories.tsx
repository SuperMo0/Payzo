import { Button } from "@payzo/ui/button"
import { Avatar, List, ListRow } from "@payzo/ui/list"
import { Sheet } from "@payzo/ui/sheet"
import { Landmark } from "lucide-react"
import { useState } from "react"
import { useWords } from "./words.ts"

export default { title: "Sheet" }

export const Open = () => {
  const [open, setOpen] = useState(true)
  const words = useWords({
    ar: {
      button: "اختر الحساب",
      title: "من أي حساب تدفع؟",
      description: "يخرج المبلغ من هذا الحساب مباشرةً.",
      first: "الحساب الجاري",
      second: "حساب التوفير",
      bank: "بنك تجريبي",
    },
    en: {
      button: "Choose the account",
      title: "Which account do you pay from?",
      description: "The money leaves this account directly.",
      first: "Current account",
      second: "Savings account",
      bank: "A test bank",
    },
  })
  const choose = (
    <button
      type="button"
      onClick={() => {
        setOpen(false)
      }}
    />
  )
  return (
    <div className="p-6">
      <Sheet
        open={open}
        onOpenChange={setOpen}
        trigger={<Button wide>{words.button}</Button>}
        title={words.title}
        description={words.description}
      >
        <List>
          <ListRow
            render={choose}
            start={<Avatar icon={Landmark} />}
            title={words.first}
            detail={words.bank}
            end={<bdi dir="ltr">•• 4821</bdi>}
          />
          <ListRow
            render={choose}
            start={<Avatar icon={Landmark} />}
            title={words.second}
            detail={words.bank}
            end={<bdi dir="ltr">•• 1093</bdi>}
          />
        </List>
      </Sheet>
    </div>
  )
}
