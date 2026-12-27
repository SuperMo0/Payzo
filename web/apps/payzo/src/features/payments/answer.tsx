import type { ReactNode } from "react"

/** What became of looking for somebody: their full name, which takes the most room there is, or why there is none. */
export const Answer = ({
  title,
  large = false,
  children,
}: {
  title: ReactNode
  large?: boolean
  children: ReactNode
}) => (
  <>
    <p className={`font-bold text-balance ${large ? "text-2xl" : "text-xl"}`}>
      {title}
    </p>
    <p className="mt-1 max-w-xs text-muted">{children}</p>
  </>
)
