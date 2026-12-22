import { create } from "zustand"

/** How this person can add the app to their phone or computer. */
type Way =
  /** The browser has a question of its own, and may show it after a tap. */
  | "question"
  /** On an iPhone or iPad, the person does it in the browser's menu. We have a guide for that. */
  | "menu"
  /** On an iPhone or iPad, but inside another app, whose browser can't do it. */
  | "safari-first"

type Install = {
  /** Nothing when the app is open as an app already, or when this browser can't add it. */
  way: Way | null
  /** Whether Home still offers it. Me always does. */
  offered: boolean
}

/** What Chrome, Edge and others send when they could add the app. TypeScript doesn't know it. */
type InstallQuestion = Event & { prompt: () => Promise<unknown> }

/** Remembers on this phone, and nowhere else, that somebody has seen the offer. */
const KEY = "payzo.install-offer"

const isInstalled = () =>
  window.matchMedia("(display-mode: standalone)").matches ||
  (navigator as { standalone?: boolean }).standalone === true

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

function wasSeen() {
  try {
    return localStorage.getItem(KEY) === "seen"
  } catch {
    return false // the browser doesn't let sites store anything
  }
}

function rememberSeen() {
  try {
    localStorage.setItem(KEY, "seen")
  } catch {
    // Then the offer comes back the next time the app opens.
  }
}

export const useInstall = create<Install>()(() => ({
  way: isInstalled() ? null : wayOnApple(),
  offered: !wasSeen(),
}))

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
  rememberSeen()
  useInstall.setState({ offered: false })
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
