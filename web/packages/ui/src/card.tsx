import { cn } from "cn"
import type { ComponentProps } from "react"

const VARIANTS = {
  plain: "panel text-ink",
  /** For the one thing on a screen that matters most. */
  brand: "border border-transparent bg-brand text-on-brand",
}

type CardProps = ComponentProps<"div"> & { variant?: keyof typeof VARIANTS }

export function Card({ variant = "plain", className, ...props }: CardProps) {
  return (
    <div
      data-slot="card"
      className={cn("rounded-lg p-6", VARIANTS[variant], className)}
      {...props}
    />
  )
}
