import { Amount, PhoneNumber } from "@payzo/ui/amount"
import { Avatar, List, ListRow } from "@payzo/ui/list"
import { Badge } from "@payzo/ui/badge"
import { Bell, Landmark, Store } from "lucide-react"
import { useWords } from "./words.ts"

export default { title: "List" }

export const Payments = () => {
  const words = useWords({
    ar: {
      today: "اليوم",
      sara: "سارة ح.",
      khaled: "خالد م.",
      bakery: "مخبز الياسمين",
      lunch: "غداء الجمعة",
      rent: "إيجار المحل لشهر كانون الأول",
      received: "وصلت",
      sent: "أُرسلت",
      checking: "قيد التحقق",
      returned: "أُعيدت إليك",
    },
    en: {
      today: "Today",
      sara: "Sara H.",
      khaled: "Khaled M.",
      bakery: "Jasmine Bakery",
      lunch: "Friday lunch",
      rent: "Shop rent for December",
      received: "Received",
      sent: "Sent",
      checking: "Checking",
      returned: "Returned to you",
    },
  })
  return (
    <div className="p-6">
      <h2 className="mb-2 text-lg">{words.today}</h2>
      <List>
        <ListRow
          render={<button type="button" />}
          start={<Avatar name={words.sara} />}
          title={words.sara}
          detail={words.lunch}
          end={<Amount amount={125_000} flow="in" />}
          endDetail={words.received}
        />
        <ListRow
          render={<button type="button" />}
          start={<Avatar icon={Store} />}
          title={words.bakery}
          end={<Amount amount={750} flow="out" />}
          endDetail={words.sent}
        />
        <ListRow
          render={<button type="button" />}
          start={<Avatar name={words.khaled} />}
          title={words.khaled}
          detail={words.rent}
          end={<Amount amount={450_000_00} flow="out" />}
          endDetail={<Badge tone="warning">{words.checking}</Badge>}
        />
        <ListRow
          render={<button type="button" />}
          start={<Avatar name={words.khaled} />}
          title={words.khaled}
          detail={<PhoneNumber phone="+963944123456" />}
          end={<Amount amount={5_000_00} flow="in" />}
          endDetail={<Badge>{words.returned}</Badge>}
        />
      </List>
    </div>
  )
}

export const PeopleAndSettings = () => {
  const words = useWords({
    ar: {
      sara: "سارة ح.",
      khaled: "خالد م.",
      bank: "حسابي في البنك",
      test: "بنك تجريبي",
      notifications: "التنبيهات",
      on: "مفعّلة",
    },
    en: {
      sara: "Sara H.",
      khaled: "Khaled M.",
      bank: "My bank account",
      test: "A test bank",
      notifications: "Notifications",
      on: "On",
    },
  })
  return (
    <div className="flex flex-col gap-6 p-6">
      <List>
        <ListRow
          render={<button type="button" />}
          start={<Avatar name={words.sara} />}
          title={words.sara}
          detail={<PhoneNumber phone="+963944123456" />}
        />
        <ListRow
          render={<button type="button" />}
          start={<Avatar name={words.khaled} />}
          title={words.khaled}
          detail={<bdi dir="ltr">khaled@payzo</bdi>}
        />
      </List>
      <List>
        <ListRow
          render={<button type="button" />}
          start={<Avatar icon={Landmark} />}
          title={words.bank}
          detail={words.test}
          arrow
          below={<Amount amount={250_000_00} large />}
        />
        <ListRow
          render={<button type="button" />}
          start={<Avatar icon={Bell} />}
          title={words.notifications}
          end={<span className="font-normal text-muted">{words.on}</span>}
          arrow
        />
      </List>
    </div>
  )
}
