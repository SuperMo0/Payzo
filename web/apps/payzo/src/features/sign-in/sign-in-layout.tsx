import { Outlet, useRouter } from "@tanstack/react-router"
import { useEffect } from "react"

const SCREENS = [
  "/sign-in/code",
  "/sign-in/age",
  "/sign-in/too-young",
  "/sign-in/new-pin",
  "/sign-in/pin",
] as const

/** Around every step. It fetches the code of them all, so a weak connection stops nobody halfway. */
export function SignInLayout() {
  const router = useRouter()
  useEffect(() => {
    for (const path of SCREENS)
      // If it doesn't arrive, the screen itself asks for it again.
      router.loadRouteChunk(router.routesByPath[path])?.catch(() => undefined)
    import("./bot-check-solver").catch(() => undefined)
    import("./received-code").catch(() => undefined)
  }, [router])
  return <Outlet />
}
