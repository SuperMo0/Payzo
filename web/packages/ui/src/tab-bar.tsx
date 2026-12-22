import { mergeProps } from "@base-ui/react/merge-props"
import { useRender } from "@base-ui/react/use-render"
import type { LucideIcon } from "lucide-react"
import type { ReactNode } from "react"

/** The app's main places, at the bottom of the screen. Goes after `<main>` in the page. */
export const TabBar = ({
  label,
  children,
}: {
  label: string
  children: ReactNode
}) => (
  <nav
    aria-label={label}
    className="rounded-t-bar border border-transparent bg-structure pb-[env(safe-area-inset-bottom)]"
  >
    <ul className="mx-auto grid max-w-md auto-cols-fr grid-flow-col px-1">
      {children}
    </ul>
  </nav>
)

type TabProps = useRender.ComponentProps<"a"> & {
  icon: LucideIcon
  /** The place people come for most: an orange ball. */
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
          "flex min-h-18.5 flex-col items-center justify-end gap-1 rounded-button pb-3 text-center text-tab text-on-structure-quiet -outline-offset-4 outline-on-structure aria-[current=page]:font-bold aria-[current=page]:text-on-structure",
        children: (
          <>
            {main ? (
              <span className="flex size-10 items-center justify-center ball text-on-brand">
                <Icon aria-hidden />
              </span>
            ) : (
              <Icon aria-hidden />
            )}
            {children}
          </>
        ),
      },
      props,
    ),
  })
  return <li>{link}</li>
}
