import { useWords } from "./words.ts"

export default { title: "Foundations" }

const COLOURS = {
  screen: [
    "bg-paper",
    "bg-surface",
    "bg-surface-strong",
    "bg-raised",
    "bg-line-strong",
    "bg-muted",
    "bg-ink",
  ],
  brand: ["bg-brand", "bg-brand-strong", "bg-brand-text", "bg-brand-soft"],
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
                  className={`block h-12 rounded-sm shadow-raised ${colour}`}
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
  ["40", "text-figure"],
  ["32", "text-2xl"],
  ["24", "text-xl"],
  ["20", "text-lg"],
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
          <span className="w-6 shrink-0 text-xs text-muted">{pixels}</span>
          <span className={`font-heading font-semibold ${size}`}>
            {words.sample}
          </span>
        </div>
      ))}
      <p className="mt-4">{words.text}</p>
      <p className="font-semibold">{words.text}</p>
      <p className="text-sm text-muted">{words.text}</p>
    </div>
  )
}

export const Shape = () => {
  const words = useWords({
    ar: { corners: "الزوايا", shadows: "الظلال", spacing: "المسافات" },
    en: { corners: "Corners", shadows: "Shadows", spacing: "Spacing" },
  })
  return (
    <div className="flex flex-col gap-8 p-6">
      <section>
        <h2 className="mb-3 text-lg">{words.corners}</h2>
        <div dir="ltr" className="grid grid-cols-4 gap-3 text-center text-sm">
          <span className="rounded-sm bg-surface-strong py-6">8</span>
          <span className="rounded-md bg-surface-strong py-6">12</span>
          <span className="rounded-lg bg-surface-strong py-6">20</span>
          <span className="rounded-full bg-surface-strong py-6">∞</span>
        </div>
      </section>
      <section>
        <h2 className="mb-3 text-lg">{words.shadows}</h2>
        <div dir="ltr" className="grid grid-cols-2 gap-6 text-center text-sm">
          <span className="rounded-md bg-paper py-6 shadow-raised">raised</span>
          <span className="rounded-md bg-paper py-6 shadow-floating">
            floating
          </span>
        </div>
      </section>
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
            "size-6",
            "size-8",
            "size-12",
          ].map((size) => (
            <span key={size} className="flex flex-col items-center gap-1">
              <span className={`bg-brand ${size}`} />
              {Number(size.slice(5)) * 4}
            </span>
          ))}
        </div>
      </section>
    </div>
  )
}
