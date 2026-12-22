import { cn } from "cn"
import type { ComponentProps } from "react"

const LOOKS = {
  plain: "panel text-ink",
  /** For the one thing on a screen that matters most. */
  brand: "border border-transparent bg-brand text-on-brand",
}

type CardProps = ComponentProps<"div"> & { look?: keyof typeof LOOKS }

export function Card({ look = "plain", className, ...props }: CardProps) {
  return (
    <div
      data-slot="card"
      className={cn("rounded-lg p-4", LOOKS[look], className)}
      {...props}
    />
  )
}
