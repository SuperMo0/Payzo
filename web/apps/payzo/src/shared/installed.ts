import { useMediaQuery } from "@mantine/hooks"

/** Whether this is the app on the home screen, and not a page in a browser. */
export function useInstalled() {
  const standalone = useMediaQuery("(display-mode: standalone)", false, {
    getInitialValueInEffect: false, // right from the start, so nothing flickers
  })
  // An iPhone has a word of its own for it.
  return (
    standalone || (navigator as { standalone?: boolean }).standalone === true
  )
}
