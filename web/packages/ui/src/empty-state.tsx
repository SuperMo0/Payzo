import type { LucideIcon } from "lucide-react"
import { Notice, type NoticeProps } from "./notice.tsx"

/**
 * Takes the place of content that isn't there yet. Its text says what this place is for, and what
 * the person can do now.
 */
export const EmptyState = (props: NoticeProps & { icon: LucideIcon }) => (
  <Notice tone="calm" {...props} />
)
