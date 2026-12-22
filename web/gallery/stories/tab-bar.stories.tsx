import { Tab, TabBar } from "@payzo/ui/tab-bar"
import { CircleUser, House, ScanLine } from "lucide-react"
import { useWords } from "./words.ts"

export default { title: "Tab bar" }

export const Tabs = () => {
  const words = useWords({
    ar: { label: "التنقل", home: "الرئيسية", scan: "مسح الرمز", me: "ملفي" },
    en: { label: "Main", home: "Home", scan: "Scan", me: "Me" },
  })
  return (
    <div className="flex min-h-dvh flex-col justify-end">
      <TabBar label={words.label}>
        <Tab href="#home" icon={House} aria-current="page">
          {words.home}
        </Tab>
        <Tab href="#scan" icon={ScanLine} main>
          {words.scan}
        </Tab>
        <Tab href="#me" icon={CircleUser}>
          {words.me}
        </Tab>
      </TabBar>
    </div>
  )
}
