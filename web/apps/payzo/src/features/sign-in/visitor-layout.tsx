import { Outlet, useMatch } from "@tanstack/react-router"
import { Stage } from "./first-screen/stage"

/** Around everything for somebody who isn't signed in. The picture stays, and only what is around it changes. */
export function VisitorLayout() {
  const onFirstScreen = useMatch({
    from: "/_visitor/welcome",
    shouldThrow: false,
    select: () => true,
  })
  return (
    <>
      <Stage isOpen={onFirstScreen ?? false} />
      <Outlet />
    </>
  )
}
