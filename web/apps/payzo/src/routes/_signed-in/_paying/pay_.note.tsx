import { createFileRoute } from "@tanstack/react-router"
import { NoteScreen } from "@/features/payments/note-screen"

export const Route = createFileRoute("/_signed-in/_paying/pay_/note")({
  component: NoteScreen,
})
