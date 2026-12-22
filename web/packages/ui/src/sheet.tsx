import { Drawer } from "@base-ui/react/drawer"
import { X } from "lucide-react"
import type { ReactElement, ReactNode } from "react"
import { useTranslation } from "react-i18next"
import { IconButton } from "./button.tsx"

type SheetProps = {
  /** The button that opens it. Leave it out to open the sheet with `open`. */
  trigger?: ReactElement
  open?: boolean
  onOpenChange?: (open: boolean) => void
  title: string
  description?: ReactNode
  children: ReactNode
}

/**
 * A panel that comes up from the bottom, within reach of a thumb, for a short task or a choice. It
 * closes with a swipe down, a tap outside, Escape or its button. A question that needs an answer
 * is a `ConfirmDialog`. It goes on for a bit below the screen, for whoever pulls it up.
 */
export function Sheet({
  trigger,
  title,
  description,
  children,
  ...state
}: SheetProps) {
  const { t } = useTranslation("ui")
  return (
    <Drawer.Root {...state}>
      {trigger ? <Drawer.Trigger render={trigger} /> : null}
      <Drawer.Portal>
        <Drawer.Backdrop className="fixed inset-0 min-h-dvh bg-scrim opacity-[calc(1-var(--drawer-swipe-progress))] transition-opacity duration-smooth data-ending-style:opacity-0 data-starting-style:opacity-0 data-swiping:duration-0" />
        <Drawer.Viewport className="fixed inset-0 flex items-end justify-center">
          <Drawer.Popup className="-mb-12 max-h-[calc(85dvh+--spacing(12))] w-full max-w-md translate-y-(--drawer-swipe-movement-y) overflow-y-auto overscroll-contain rounded-t-sheet panel px-5 pt-3 pb-[calc(--spacing(18)+env(safe-area-inset-bottom))] transition-[translate] duration-smooth outline-none data-ending-style:translate-y-full data-starting-style:translate-y-full data-swiping:duration-0 data-swiping:select-none">
            <div
              aria-hidden
              className="mx-auto mb-3 h-1 w-8 rounded-full bg-line-strong"
            />
            <Drawer.Content>
              <div className="flex items-center justify-between gap-3">
                <Drawer.Title className="text-lg">{title}</Drawer.Title>
                <Drawer.Close
                  render={
                    <IconButton
                      icon={X}
                      label={t("close")}
                      className="bg-control"
                    />
                  }
                />
              </div>
              {description ? (
                <Drawer.Description className="mt-1 text-muted">
                  {description}
                </Drawer.Description>
              ) : null}
              <div className="mt-4">{children}</div>
            </Drawer.Content>
          </Drawer.Popup>
        </Drawer.Viewport>
      </Drawer.Portal>
    </Drawer.Root>
  )
}
