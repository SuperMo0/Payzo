import { Wordmark } from "@payzo/ui/logo"

export default { title: "Logo" }

/** docs/brand says how to use it, and has the files for other places than our apps. */
export const Logo = () => (
  <div className="flex flex-col items-start gap-8 p-6">
    <Wordmark className="h-12 text-brand" />
    <Wordmark className="h-8 text-ink" />
    <div className="rounded-lg bg-brand p-6">
      <Wordmark className="h-8 text-on-brand" />
    </div>
  </div>
)
