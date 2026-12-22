import type { ReactNode } from "react"
import { usePageTitle } from "./page-title"

/** A screen with its name at the top. */
export function Screen({
  title,
  children,
}: {
  title: string
  children: ReactNode
}) {
  usePageTitle(title)
  return (
    <>
      <h1 className="text-xl">{title}</h1>
      {children}
    </>
  )
}
