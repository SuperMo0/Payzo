import { createFileRoute } from "@tanstack/react-router"
import { SignInLayout } from "@/features/sign-in/sign-in-layout"

export const Route = createFileRoute("/_visitor/sign-in")({
  component: SignInLayout,
})
