import { Amount, PhoneNumber } from "@payzo/ui/amount"
import { Badge } from "@payzo/ui/badge"
import { Card } from "@payzo/ui/card"
import { List, ListRow, Tile } from "@payzo/ui/list"
import {
  ArrowDownLeft,
  ArrowUpRight,
  Bell,
  Landmark,
  Store,
} from "lucide-react"
import { useWords } from "./words.ts"

export default { title: "List" }

export const Payments = () => {
  const words = useWords({
    ar: {
      today: "اليوم",
      sara: "سارة حداد",
      khaled: "خالد مردم بك",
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
      sara: "Sara Haddad",
      khaled: "Khaled Mardam Bey",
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
    <div className="p-3">
      <Card className="p-2">
        <h2 className="px-3 pt-3 text-base text-muted">{words.today}</h2>
        <List>
          <ListRow
            render={<button type="button" />}
            start={<Tile icon={ArrowDownLeft} />}
            title={words.sara}
            detail={words.lunch}
            end={<Amount amount={125_000} flow="in" />}
            endDetail={words.received}
          />
          <ListRow
            render={<button type="button" />}
            start={<Tile icon={Store} />}
            title={words.bakery}
            end={<Amount amount={750} flow="out" />}
            endDetail={words.sent}
          />
          <ListRow
            render={<button type="button" />}
            start={<Tile icon={ArrowUpRight} />}
            title={words.khaled}
            detail={words.rent}
            end={<Amount amount={450_000_00} flow="out" />}
            endDetail={<Badge tone="warning">{words.checking}</Badge>}
          />
          <ListRow
            render={<button type="button" />}
            start={<Tile icon={ArrowDownLeft} />}
            title={words.khaled}
            detail={<PhoneNumber phone="+963944123456" />}
            end={<Amount amount={5_000_00} flow="in" />}
            endDetail={<Badge>{words.returned}</Badge>}
          />
        </List>
      </Card>
    </div>
  )
}

/** What isn't finished stands out. A note goes on below the amount, and ends where there is no room any more. */
export const Unfinished = () => {
  const words = useWords({
    ar: {
      sara: "سارة حداد",
      khaled: "خالد مردم بك",
      checking: "نسأل البنك",
      today: "اليوم 10:31",
      note: "إيجار المحل لشهر كانون الأول، مع ما بقي من الشهر الذي قبله",
    },
    en: {
      sara: "Sara Haddad",
      khaled: "Khaled Mardam Bey",
      checking: "payment.state.checking",
      today: "Today 10:31",
      note: "Shop rent for December, with what was left from the month before",
    },
  })
  return (
    <div className="p-3">
      <Card className="p-2">
        <List>
          <ListRow
            standsOut
            wideDetail
            render={<button type="button" />}
            start={<Tile icon={ArrowUpRight} />}
            title={words.sara}
            detail={<b className="font-bold text-ink">{words.checking}</b>}
            end={<Amount wraps amount={125_000} />}
          />
          <ListRow
            wideDetail
            render={<button type="button" />}
            start={<Tile icon={ArrowUpRight} />}
            title={words.khaled}
            detail={
              <span className="@container flex flex-wrap gap-x-2">
                <span>{words.today}</span>
                <span className="hidden min-w-0 flex-1 truncate @min-[15em]:block">
                  {words.note}
                </span>
              </span>
            }
            end={<Amount wraps amount={450_000_75} flow="out" />}
          />
        </List>
      </Card>
    </div>
  )
}

/** People have no picture and no letter: their full name is what somebody looks for. */
export const PeopleAndSettings = () => {
  const words = useWords({
    ar: {
      sara: "سارة حداد",
      khaled: "خالد مردم بك",
      bank: "حسابي في البنك",
      test: "بنك تجريبي",
      notifications: "التنبيهات",
      on: "مفعّلة",
    },
    en: {
      sara: "Sara Haddad",
      khaled: "Khaled Mardam Bey",
      bank: "My bank account",
      test: "A test bank",
      notifications: "Notifications",
      on: "On",
    },
  })
  return (
    <div className="flex flex-col gap-3 p-3">
      <Card className="p-2">
        <List>
          <ListRow
            render={<button type="button" />}
            title={words.sara}
            detail={<PhoneNumber phone="+963944123456" />}
          />
          <ListRow
            render={<button type="button" />}
            title={words.khaled}
            detail={<bdi dir="ltr">khaled@payzo</bdi>}
          />
        </List>
      </Card>
      <List className="flex flex-col gap-2">
        <ListRow
          onItsOwn
          render={<button type="button" />}
          start={<Tile icon={Landmark} />}
          title={words.bank}
          detail={words.test}
          arrow
          below={<Amount amount={250_000_00} large />}
        />
        <ListRow
          onItsOwn
          render={<button type="button" />}
          start={<Tile icon={Bell} />}
          title={words.notifications}
          end={<span className="font-medium text-muted">{words.on}</span>}
          arrow
        />
      </List>
    </div>
  )
}
