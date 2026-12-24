import type { ComponentProps, ReactNode } from "react"
import { usePageTitle } from "./page-title"
import { TopRow } from "./top-row"

type Back = ComponentProps<typeof TopRow>["back"]

/** A screen with its name in the row at the top. */
export function Screen({
  title,
  back,
  children,
}: {
  title: string
  back?: Back
  children: ReactNode
}) {
  usePageTitle(title)
  return (
    <>
      <TopRow back={back}>
        <h1 className="px-1 text-lg">{title}</h1>
      </TopRow>
      {children}
    </>
  )
}

/** A screen that asks one thing, or says one: its name is the largest line on it. */
export function Question({
  title,
  back,
  text,
  children,
}: {
  title: string
  back?: Back
  /** Goes on below the name. */
  text?: ReactNode
  children: ReactNode
}) {
  usePageTitle(title)
  return (
    <>
      <TopRow back={back} />
      <div className="mb-4 px-2">
        <h1 className="text-2xl">{title}</h1>
        <div className="mt-2 text-muted">{text}</div>
      </div>
      {children}
    </>
  )
}
