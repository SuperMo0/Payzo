import { Amount, PhoneNumber } from "@payzo/ui/amount"
import { amountText, formatPhone } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { useWords } from "./words.ts"

export default { title: "Amounts and phone numbers" }

export const Large = () => (
  <div className="flex flex-col items-start gap-4 p-6">
    <Amount amount={1_248_050} large />
    <Amount amount={300} large />
    <Amount amount={48_250_00} large />
    <Amount amount={250_000_00} large />
    <Amount amount={500_000_00} flow="out" large />
    <Amount amount={12_345_678_99} flow="in" large />
    <Amount amount={99_999_999_999} large />
    <Amount amount={-125_050} large />
  </div>
)

export const InsideText = () => {
  const look = useLook()
  const amount = amountText(125_050, look)
  const phone = formatPhone("+963944123456", look)
  const words = useWords({
    ar: {
      sentence: `أرسلت ${amount} إلى ${phone} قبل قليل.`,
      list: `وصلك ${amountText(500, look)}، ثم ${amountText(1_100, look)}، ثم ${amountText(20_000, look, "out")}.`,
      overdrawn: `رصيدك ${amountText(-125_050, look)}.`,
      call: "اتصل على",
      paid: "دفعت إلى Jasmine Bakery",
      when: "قبل قليل.",
    },
    en: {
      sentence: `You sent ${amount} to ${phone} a moment ago.`,
      list: `You got ${amountText(500, look)}, then ${amountText(1_100, look)}, then ${amountText(20_000, look, "out")}.`,
      overdrawn: `Your balance is ${amountText(-125_050, look)}.`,
      call: "Call",
      paid: "You paid مخبز الياسمين",
      when: "a moment ago.",
    },
  })
  return (
    <div className="flex flex-col gap-4 p-6">
      <p>{words.sentence}</p>
      <p>{words.list}</p>
      <p>{words.overdrawn}</p>
      <p>
        {words.call} <PhoneNumber phone="+963944123456" />
      </p>
      <p>
        {words.paid} <Amount amount={125_050} flow="out" /> {words.when}
      </p>
    </div>
  )
}

/** The API hides most of a number that others could see. A screen reader hears only how it ends. */
export const HiddenNumber = () => (
  <p className="p-6 text-typed font-bold">
    <PhoneNumber phone="+963••••••456" />
  </p>
)
