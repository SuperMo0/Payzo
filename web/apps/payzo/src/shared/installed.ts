import { useMediaQuery } from "@mantine/hooks"

const STANDALONE = "(display-mode: standalone)"
/** An iPhone has a word of its own for it. */
const isStandalone = () =>
  (navigator as { standalone?: boolean }).standalone === true

/** Whether this is the app on the home screen, and not a page in a browser. */
export const isInstalled = () =>
  window.matchMedia(STANDALONE).matches || isStandalone()

export function useInstalled() {
  const standalone = useMediaQuery(STANDALONE, false, {
    getInitialValueInEffect: false, // right from the start, so nothing flickers
  })
  return standalone || isStandalone()
}
