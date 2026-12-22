import { cn } from "./lib/cn.ts"
import type { ComponentProps } from "react"

/** A panel for what belongs together. */
export const Card = ({ className, ...props }: ComponentProps<"div">) => (
  <div
    data-slot="card"
    className={cn("rounded-panel panel p-5", className)}
    {...props}
  />
)
