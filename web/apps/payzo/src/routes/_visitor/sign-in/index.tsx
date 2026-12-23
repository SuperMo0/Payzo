import { createFileRoute } from "@tanstack/react-router"
import { PhoneScreen } from "@/features/sign-in/phone-screen"

export const Route = createFileRoute("/_visitor/sign-in/")({
  component: PhoneScreen,
})
