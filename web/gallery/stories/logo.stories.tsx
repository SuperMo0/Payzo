import { Mark, Wordmark } from "@payzo/ui/logo"

export default { title: "Logo" }

/** docs/brand says how to use it, and shows the files for other places than the app. */
export const Logo = () => (
  <div className="flex flex-col gap-8 p-6">
    <div className="flex items-center gap-6 text-brand">
      <Wordmark className="h-12" />
      <Mark className="h-12" />
    </div>
    <div className="flex items-center gap-6 text-ink">
      <Wordmark className="h-8" />
      <Mark className="h-8" />
    </div>
    <div className="flex items-center gap-6 self-start rounded-lg bg-brand p-6 text-on-brand">
      <Wordmark className="h-8" />
      <Mark className="h-8" />
    </div>
    <div className="flex items-end gap-4 text-brand">
      <Mark className="h-4" />
      <Mark className="h-6" />
      <Mark className="h-8" />
      <Mark className="h-12" />
    </div>
  </div>
)
