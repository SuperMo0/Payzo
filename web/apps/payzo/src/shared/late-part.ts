import { useMutation } from "@tanstack/react-query"
import { useState } from "react"
import { recordError } from "./telemetry/record-error"

/**
 * A part of a screen whose code is a file of its own and comes once somebody wants it, such as a sheet. If the file doesn't arrive,
 * the screen stays as it is, with everything that was typed there, and says so. `React.lazy` would throw instead, and an error page
 * would take the place of the whole screen.
 */
export function useLatePart<T>(
  load: () => Promise<T>,
  { onFail }: { onFail?: () => void } = {},
) {
  const [isOpen, setOpen] = useState(false)
  const file = useMutation({
    mutationFn: load,
    onSuccess: () => {
      setOpen(true)
    },
    onError: (error) => {
      recordError(error)
      onFail?.()
    },
  })
  return {
    /** What the file has, while the part is open. */
    part: isOpen ? file.data : undefined,
    /** Asks for the file again if it didn't arrive before. */
    open: () => {
      file.mutate()
    },
    close: () => {
      setOpen(false)
    },
    isComing: file.isPending,
    hasFailed: file.isError,
  }
}
