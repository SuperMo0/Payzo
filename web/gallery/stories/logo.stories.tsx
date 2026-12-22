import { Wordmark } from "@payzo/ui/logo"
import { LogoObject } from "@payzo/ui/logo-object"

export default { title: "Logo" }

/** docs/brand says how to use it, and has the files for other places than our apps. */
export const Logo = () => (
  <div className="flex flex-col items-start gap-8 p-6">
    <Wordmark className="h-12" />
    <Wordmark className="h-8" />
    <div className="rounded-panel bg-structure p-6 text-on-structure">
      <Wordmark className="h-8" />
    </div>
  </div>
)

/** Nothing else is in 3D. */
export const InThreeDimensions = () => (
  <div className="py-6">
    <LogoObject className="h-logo" />
  </div>
)
