import { Card } from "@payzo/ui/card"
import { Switch } from "@payzo/ui/switch"
import { useState } from "react"
import { useWords } from "./words.ts"

export default { title: "Switch" }

export const Switches = () => {
  const [isOn, setOn] = useState({ here: false, receipts: true })
  const words = useWords({
    ar: {
      here: "إشعارات بايزو",
      hereDetail: "يخبرك بايزو فور وصول المال، حتى وهو مغلق.",
      receipts: "إرسال الإيصالات",
    },
    en: {
      here: "Notifications from Payzo",
      hereDetail: "Payzo tells you when money arrives, even while it’s closed.",
      receipts: "Send receipts",
    },
  })
  return (
    <div className="p-3">
      <Card className="flex flex-col gap-4">
        <Switch
          label={words.here}
          detail={words.hereDetail}
          checked={isOn.here}
          onCheckedChange={(here) => {
            setOn((before) => ({ ...before, here }))
          }}
        />
        <Switch
          label={words.receipts}
          checked={isOn.receipts}
          onCheckedChange={(receipts) => {
            setOn((before) => ({ ...before, receipts }))
          }}
        />
      </Card>
    </div>
  )
}

/** The phone asks the person, and until they answer nothing has changed. Another tap does nothing. */
export const Busy = () => {
  const [taps, setTaps] = useState(0)
  const words = useWords({
    ar: { here: "إشعارات بايزو", taps: "عدد المرات" },
    en: { here: "Notifications from Payzo", taps: "Times" },
  })
  return (
    <div className="p-3">
      <Card>
        <Switch
          busy
          label={words.here}
          detail={`${words.taps}: ${taps}`}
          checked={false}
          onCheckedChange={() => {
            setTaps(taps + 1)
          }}
        />
      </Card>
    </div>
  )
}
