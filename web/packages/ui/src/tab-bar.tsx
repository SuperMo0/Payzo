import { mergeProps } from "@base-ui/react/merge-props"
import { useRender } from "@base-ui/react/use-render"
import { cn } from "cn"
import type { LucideIcon } from "lucide-react"
import type { ReactNode } from "react"

/** The app's main places, at the bottom of the screen. Goes after `<main>` in the page. */
export function TabBar({
  label,
  children,
}: {
  label: string
  children: ReactNode
}) {
  return (
    <nav
      aria-label={label}
      className="sticky bottom-0 border-t border-line bg-paper pb-[env(safe-area-inset-bottom)]"
    >
      <ul className="mx-auto grid max-w-md auto-cols-fr grid-flow-col px-1">
        {children}
      </ul>
    </nav>
  )
}

type TabProps = useRender.ComponentProps<"a"> & {
  icon: LucideIcon
  /** The place people come for most. */
  main?: boolean
}

/** One place. Give it the router's link: `render={<Link to="/pay" />}`. */
export function Tab({
  icon: Icon,
  main = false,
  render,
  children,
  ...props
}: TabProps) {
  const link = useRender({
    render,
    defaultTagName: "a",
    props: mergeProps<"a">(
      {
        className:
          "group flex min-h-16 flex-col items-center justify-center rounded-md text-muted -outline-offset-2 aria-[current=page]:text-brand-text",
        children: (
          <>
            <span
              className={cn(
                "flex h-8 w-full max-w-14 items-center justify-center rounded-full transition-colors",
                main
                  ? "bg-brand text-on-brand"
                  : "group-aria-[current=page]:bg-brand-soft",
              )}
            >
              <Icon
                aria-hidden
                className="size-5 group-aria-[current=page]:stroke-3"
              />
            </span>
            <span className="text-center font-heading text-tab font-semibold">
              {children}
            </span>
          </>
        ),
      },
      props,
    ),
  })
  return <li>{link}</li>
}
