import { create } from "zustand"
import { persist } from "zustand/middleware"

/** How this person can add the app to their phone or computer. */
type Way =
  /** The browser has a question of its own, and may show it after a tap. */
  | "question"
  /** On an iPhone or iPad, the person does it in the browser's menu. We have a guide for that. */
  | "menu"
  /** On an iPhone or iPad, but inside another app, whose browser can't do it. */
  | "safari-first"

/** What Chrome, Edge and others send when they could add the app. TypeScript doesn't know it. */
type InstallQuestion = Event & { prompt: () => Promise<unknown> }

function wayOnApple(): Way | null {
  // An iPad says it is a Mac, but no Mac has a screen for several fingers.
  const isApple =
    /iPhone|iPad|iPod/.test(navigator.userAgent) ||
    (navigator.userAgent.includes("Macintosh") && navigator.maxTouchPoints > 1)
  if (!isApple) return null
  // The browser inside Telegram, for one, gives itself Safari's name. But Apple keeps this feature
  // for real browsers. Without HTTPS, which is only so while developing, nobody has it.
  const isRealBrowser = "serviceWorker" in navigator || !window.isSecureContext
  return isRealBrowser ? "menu" : "safari-first"
}

/** Nothing when this browser can't add the app. */
export const useInstall = create<{ way: Way | null }>()(() => ({
  way: wayOnApple(),
}))

/** Whether Home still offers it. Me always does. Remembered on this phone, and nowhere else. */
export const useOffer = create(
  persist<{ seen: boolean }>(() => ({ seen: false }), {
    name: "payzo.install-offer",
  }),
)

let question: InstallQuestion | undefined

// The browser sends this once, soon after the page has loaded.
window.addEventListener("beforeinstallprompt", (event) => {
  event.preventDefault() // no banner of its own: the app offers it at a calm moment
  question = event as InstallQuestion
  useInstall.setState({ way: "question" })
})
window.addEventListener("appinstalled", () => {
  question = undefined
  useInstall.setState({ way: null })
})

/** Takes the offer away from Home for good. */
export function hideOffer() {
  try {
    useOffer.setState({ seen: true })
  } catch {
    // It is hidden, but the phone has no room to remember that: it is back when the app opens again.
  }
}

/** Asks the browser's question. Call it from a tap: the browser insists. */
export async function askQuestion() {
  const asking = question
  question = undefined // it can be asked only once
  try {
    await asking?.prompt()
  } finally {
    useInstall.setState({ way: null })
  }
}
