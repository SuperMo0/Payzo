import { isInstalled, isOnApplePhone } from "@/shared/installed"

/** Whether this browser can show notifications, or what has to come first. */
export function whatItCan(): "notify" | "nothing" | "install-first" {
  // An iPhone has them only in the app on the home screen, whatever its browser says about itself.
  if (isOnApplePhone() && !isInstalled()) return "install-first"
  const has =
    "serviceWorker" in navigator &&
    "PushManager" in window &&
    "Notification" in window
  return has ? "notify" : "nothing"
}
