import { useMediaQuery } from "@mantine/hooks"

/** Whether this is the app on the home screen, and not a page in a browser. */
export function useInstalled() {
  const standalone = useMediaQuery("(display-mode: minimal-ui)", false, {
    getInitialValueInEffect: false, // right from the start, so nothing flickers
  })
  return standalone
}
