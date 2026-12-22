import { IconButton } from "@payzo/ui/button"
import { Card } from "@payzo/ui/card"
import { useFocusOnContentAfter } from "@payzo/ui/lib/focus"
import { X } from "lucide-react"
import { type ReactNode, useRef } from "react"
import appIcon from "@/icons/app-icon.svg"

/** Offers something that can wait. It comes last on a screen, so it moves nothing when it appears. */
export function OfferCard({
  title,
  text,
  hide,
  onHide,
  children,
}: {
  title: string
  text?: string
  /** What the cross does, in words. */
  hide: string
  onHide: () => void
  /** The button. */
  children: ReactNode
}) {
  const card = useRef<HTMLDivElement>(null)
  useFocusOnContentAfter(card)

  return (
    <Card ref={card} className="mt-4">
      <div className="flex items-start gap-4">
        <img src={appIcon} alt="" className="size-12 shrink-0" />
        <div className="min-w-0 flex-1">
          <h2 className="text-base">{title}</h2>
          {text ? <p className="mt-1 text-sm text-muted">{text}</p> : null}
        </div>
        <IconButton
          icon={X}
          label={hide}
          className="-me-3 -mt-3 bg-transparent"
          onClick={onHide}
        />
      </div>
      <div className="mt-4">{children}</div>
    </Card>
  )
}
