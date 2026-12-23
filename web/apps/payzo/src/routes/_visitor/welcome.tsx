import { createFileRoute } from "@tanstack/react-router"
import { FirstScreen } from "@/features/sign-in/first-screen/first-screen"

export const Route = createFileRoute("/_visitor/welcome")({
  component: FirstScreen,
})
