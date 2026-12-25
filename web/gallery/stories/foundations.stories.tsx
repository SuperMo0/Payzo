import { ArrowDown, Check } from "lucide-react"
import { useWords } from "./words.ts"

export default { title: "Foundations" }

const COLOURS = {
  screen: [
    "bg-paper",
    "bg-glow",
    "bg-surface",
    "bg-raised",
    "bg-surface-strong",
    "bg-line-strong",
    "bg-muted",
    "bg-ink",
    "bg-strong",
    "bg-structure",
  ],
  brand: [
    "bg-brand",
    "bg-brand-strong",
    "bg-brand-text",
    "bg-brand-soft",
    "bg-receipt",
  ],
  status: [
    "bg-success",
    "bg-success-soft",
    "bg-warning",
    "bg-warning-soft",
    "bg-danger",
    "bg-danger-soft",
    "bg-danger-strong",
  ],
}

export const Colours = () => {
  const words = useWords({
    ar: { screen: "الشاشة", brand: "العلامة", status: "الحالة" },
    en: { screen: "Screen", brand: "Brand", status: "Status" },
  })
  return (
    <div className="flex flex-col gap-6 p-6">
      {(["screen", "brand", "status"] as const).map((group) => (
        <section key={group}>
          <h2 className="mb-3 text-lg">{words[group]}</h2>
          <ul className="grid grid-cols-3 gap-3">
            {COLOURS[group].map((colour) => (
              <li key={colour} dir="ltr" className="text-xs">
                <span
                  className={`block h-12 rounded-inner border border-line-strong ${colour}`}
                />
                {colour.replace("bg-", "")}
              </li>
            ))}
          </ul>
        </section>
      ))}
    </div>
  )
}

const SIZES = [
  ["34", "text-2xl"],
  ["28", "text-xl"],
  ["20", "text-lg"],
  ["17.5", "text-md"],
  ["16", "text-base"],
  ["14", "text-sm"],
  ["12", "text-xs"],
] as const

export const Type = () => {
  const words = useWords({
    ar: {
      sample: "بسيط وواضح",
      text: "ترسل المال من حسابك في البنك مباشرةً، ويصل إلى الطرف الآخر خلال ثوانٍ.",
    },
    en: {
      sample: "Calm, clear",
      text: "You send money straight from your bank account, and it arrives in seconds.",
    },
  })
  return (
    <div className="flex flex-col gap-3 p-6">
      {SIZES.map(([pixels, size]) => (
        <div key={size} className="flex items-baseline gap-4">
          <span className="w-8 shrink-0 text-xs text-muted">{pixels}</span>
          <span className={`font-bold ${size}`}>{words.sample}</span>
        </div>
      ))}
      <p className="mt-4">{words.text}</p>
      <p className="font-bold">{words.text}</p>
      <p className="text-sm text-muted">{words.text}</p>
    </div>
  )
}

const CORNERS = [
  ["sheet", "rounded-t-sheet"],
  ["panel", "rounded-panel"],
  ["bar", "rounded-t-bar"],
  ["field", "rounded-field"],
  ["button", "rounded-button"],
  ["inner", "rounded-inner"],
  ["tile", "aspect-square rounded-tile"],
] as const

export const Shape = () => {
  const words = useWords({
    ar: {
      corners: "الزوايا",
      balls: "كل ما هو دائري له معنى",
      message: "الظل للرسالة في الأعلى فقط",
      spacing: "المسافات",
    },
    en: {
      corners: "Corners",
      balls: "What is round means something",
      message: "Only the message at the top has a shadow",
      spacing: "Spacing",
    },
  })
  return (
    <div className="flex flex-col gap-8 p-6">
      <section>
        <h2 className="mb-3 text-lg">{words.corners}</h2>
        <div dir="ltr" className="grid grid-cols-2 gap-3 text-center text-sm">
          {CORNERS.map(([name, corners]) => (
            <span
              key={name}
              className={`flex min-h-19 items-center justify-center bg-surface ${corners}`}
            >
              {name}
            </span>
          ))}
        </div>
      </section>
      <section>
        <h2 className="mb-3 text-lg">{words.balls}</h2>
        <span className="block size-15 ball" />
      </section>
      <p className="rounded-bar bg-strong p-5 font-bold text-on-strong shadow-floating">
        {words.message}
      </p>
      <section>
        <h2 className="mb-3 text-lg">{words.spacing}</h2>
        <div
          dir="ltr"
          className="flex flex-wrap items-end gap-3 text-center text-xs"
        >
          {[
            "size-1",
            "size-2",
            "size-3",
            "size-4",
            "size-5",
            "size-6",
            "size-8",
            "size-12",
          ].map((size) => (
            <span key={size} className="flex flex-col items-center gap-1">
              <span className={`bg-ink ${size}`} />
              {Number(size.slice(5)) * 4}
            </span>
          ))}
        </div>
      </section>
    </div>
  )
}

/** The one shape of the brand, for money that has arrived: after sending in orange, and for whoever got it in light blue. */
export const Seat = () => {
  const words = useWords({
    ar: { sent: "وصلت!", got: "وصلتك من" },
    en: { sent: "It’s there!", got: "You got it from" },
  })
  return (
    <div className="flex flex-col gap-12 px-6 py-12 text-center text-lg font-bold">
      <section className="relative px-3 pt-12 pb-6 text-on-brand">
        <span
          aria-hidden
          className="absolute inset-0 rounded-panel border border-transparent bg-brand seat"
        />
        <span
          aria-hidden
          className="seated flex items-center justify-center ball-night"
        >
          <Check className="size-1/2" strokeWidth={3} />
        </span>
        <h2 className="relative">{words.sent}</h2>
      </section>
      <section className="relative px-3 pt-12 pb-6">
        <span
          aria-hidden
          className="absolute inset-0 rounded-panel border border-transparent bg-surface seat"
        />
        <span
          aria-hidden
          className="seated flex items-center justify-center ball text-on-brand"
        >
          <ArrowDown className="size-1/2" strokeWidth={3} />
        </span>
        <h2 className="relative">{words.got}</h2>
      </section>
    </div>
  )
}
