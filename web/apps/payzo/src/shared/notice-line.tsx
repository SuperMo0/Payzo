import type { ReactNode } from "react"

/** A message above the tabs. It lies over the end of a long screen, so it stands out from all of it. */
export const NoticeLine = ({ children }: { children: ReactNode }) => (
  <div className="px-3 pb-2">
    <div className="mx-auto flex max-w-md flex-wrap items-center gap-x-3 rounded-button border border-transparent bg-strong px-4 py-3 text-sm text-on-strong">
      {children}
    </div>
  </div>
)
