import { useDocumentVisibility } from "@mantine/hooks"
import { useEffect } from "react"

/**
 * Keeps the screen on for as long as this is there, so that it doesn't get dark while somebody else aims their camera at it. The browser
 * ends that by itself when the app isn't in front any more, so it is asked for again.
 */
export function useAwake() {
  const isInFront = useDocumentVisibility() === "visible"
  useEffect(() => {
    // Not in every browser, although the types say so.
    const { wakeLock } = navigator as Partial<Navigator>
    if (!isInFront || !wakeLock) return
    const lock = wakeLock.request("screen").catch(() => undefined) // a phone that saves its battery says no
    return () => {
      void lock.then((lock) => lock?.release()).catch(() => undefined)
    }
  }, [isInFront])
}
