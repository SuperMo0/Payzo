import { Outlet, useRouter } from "@tanstack/react-router"
import { useEffect } from "react"
import { untilSettled } from "@/shared/movement"

const SCREENS = [
  "/sign-in/code",
  "/sign-in/age",
  "/sign-in/too-young",
  "/sign-in/new-pin",
  "/sign-in/pin",
  "/", // Home, which comes after the last step
] as const

/** Around every step. It fetches the code of them all, and of Home, so a weak connection stops nobody halfway. */
export function SignInLayout() {
  const router = useRouter()
  useEffect(() => {
    const load = () => {
      for (const path of SCREENS)
        // If it doesn't arrive, the screen itself asks for it again.
        router.loadRouteChunk(router.routesByPath[path])?.catch(() => undefined)
    }
    // A slow phone is busy enough while the first screen shrinks into the bar.
    const moving = untilSettled()
    if (moving) void moving.then(load)
    else load()
  }, [router])
  return <Outlet />
}
