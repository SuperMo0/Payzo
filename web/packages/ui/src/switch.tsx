import { Switch as SwitchPrimitive } from "@base-ui/react/switch"
import { Check, LoaderCircle } from "lucide-react"
import { type ReactNode, useId } from "react"

type SwitchProps = {
  label: ReactNode
  /** Goes on below the label, such as what it is good for. */
  detail?: ReactNode
  checked: boolean
  onCheckedChange: (checked: boolean) => void
  /** Somebody still has to say yes to it. The switch turns, and ignores another tap without losing the focus. */
  busy?: boolean
}

/** Something that is on or off, and changes at once. Its whole line can be tapped. */
export function Switch({
  label,
  detail,
  checked,
  onCheckedChange,
  busy = false,
}: SwitchProps) {
  const id = useId()
  return (
    <label className="flex min-h-11 items-center gap-4 rounded-inner outline-offset-2 outline-ink has-focus-visible:outline-2">
      <span className="min-w-0 flex-1">
        <span id={id} className="block font-bold">
          {label}
        </span>
        {detail ? (
          <span
            id={`${id}-detail`}
            className="block text-sm text-pretty text-muted"
          >
            {detail}
          </span>
        ) : null}
      </span>
      <SwitchPrimitive.Root
        data-slot="switch"
        aria-labelledby={id}
        aria-describedby={detail ? `${id}-detail` : undefined}
        aria-busy={busy || undefined}
        checked={checked}
        readOnly={busy}
        onCheckedChange={onCheckedChange}
        className="flex h-8 w-13 shrink-0 cursor-pointer items-center rounded-full border border-line-strong bg-control px-1 transition-colors outline-none data-checked:border-strong data-checked:bg-strong"
      >
        {/* The sign says it too: which side is on isn't clear to everybody, and it changes with the language. */}
        <SwitchPrimitive.Thumb className="flex size-5.5 items-center justify-center rounded-full border border-transparent bg-line-strong text-surface transition-[translate,background-color] data-checked:bg-on-strong data-checked:text-strong data-checked:ltr:translate-x-5 data-checked:rtl:-translate-x-5">
          {busy ? (
            <LoaderCircle
              aria-hidden
              className="size-4 motion-safe:animate-spin"
            />
          ) : checked ? (
            <Check aria-hidden className="size-4" />
          ) : null}
        </SwitchPrimitive.Thumb>
      </SwitchPrimitive.Root>
    </label>
  )
}
