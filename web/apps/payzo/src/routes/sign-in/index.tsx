import { createFileRoute } from "@tanstack/react-router"
import { PhoneScreen } from "@/features/sign-in/phone-screen"

export const Route = createFileRoute("/sign-in/")({ component: PhoneScreen })
