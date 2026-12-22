import { changeLook, type Preferences, useLook } from "@payzo/ui/lib/look"
import { startTransition, useOptimistic, useState } from "react"

/** The app's language, and a way to change it whose words may take a moment to arrive, or never do. */
export function useLanguage() {
  const { language } = useLook()
  // The tap shows at once. If the new language's words don't arrive, it goes back to the old one.
  const [shownLanguage, showLanguage] = useOptimistic(language)
  const [failed, setFailed] = useState(false)

  const changeLanguage = (language: Preferences["language"]) => {
    startTransition(async () => {
      showLanguage(language)
      try {
        await changeLook({ language })
        setFailed(false)
      } catch {
        setFailed(true)
      }
    })
  }
  return { shownLanguage, changeLanguage, failed }
}
