import type { ComponentProps } from "react"
import { cn } from "./lib/cn.ts"

/** A panel for what belongs together. */
export const Card = ({ className, ...props }: ComponentProps<"div">) => (
  <div
    data-slot="card"
    className={cn("rounded-panel panel p-5", className)}
    {...props}
  />
)
