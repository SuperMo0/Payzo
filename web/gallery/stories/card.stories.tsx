import { Amount } from "@payzo/ui/amount"
import { Button } from "@payzo/ui/button"
import { Card } from "@payzo/ui/card"
import { useWords } from "./words.ts"

export default { title: "Card" }

export const Cards = () => {
  const words = useWords({
    ar: {
      balance: "رصيد حسابك في البنك",
      bank: "بنك تجريبي · أموال تجريبية",
      title: "بايزو لا يحتفظ بأموالك",
      text: "أموالك تبقى في البنك، وتنتقل منه مباشرةً إلى الشخص الذي تدفع له.",
      more: "اعرف أكثر",
    },
    en: {
      balance: "Your bank balance",
      bank: "A test bank · test money",
      title: "Payzo never holds your money",
      text: "It stays in your bank, and goes straight from there to the person you pay.",
      more: "Learn more",
    },
  })
  return (
    <div className="flex flex-col gap-4 p-6">
      <Card variant="brand" className="flex flex-col gap-1">
        <span className="text-sm font-semibold">{words.balance}</span>
        <Amount amount={1_248_050} large />
        <span className="text-sm">{words.bank}</span>
      </Card>
      <Card className="flex flex-col items-start gap-2">
        <h2 className="text-lg">{words.title}</h2>
        <p className="text-muted">{words.text}</p>
        <Button variant="secondary" className="mt-2">
          {words.more}
        </Button>
      </Card>
    </div>
  )
}
