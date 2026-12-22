import { Badge } from "@payzo/ui/badge"
import { useWords } from "./words.ts"

export default { title: "Badge" }

export const Badges = () => {
  const words = useWords({
    ar: {
      neutral: "أموال تجريبية",
      success: "وصلت",
      warning: "نتحقق مع البنوك",
      danger: "لم تُرسل",
    },
    en: {
      neutral: "Test money",
      success: "Received",
      warning: "Checking with the banks",
      danger: "Not sent",
    },
  })
  return (
    <div className="flex flex-wrap gap-3 p-6">
      <Badge>{words.neutral}</Badge>
      <Badge tone="success">{words.success}</Badge>
      <Badge tone="warning">{words.warning}</Badge>
      <Badge tone="danger">{words.danger}</Badge>
    </div>
  )
}
