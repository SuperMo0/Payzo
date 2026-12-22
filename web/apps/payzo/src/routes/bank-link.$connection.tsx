import { createFileRoute } from "@tanstack/react-router"
import {
  FinishingLink,
  LinkRefused,
} from "@/features/banks/link-refused-screen"
import { finish } from "@/features/banks/finish-link"
import { SessionError } from "@/shared/session-screens"

/** Where a bank sends people back. It is outside the customer's screens, because they may be signed in elsewhere. */
export const Route = createFileRoute("/bank-link/$connection")({
  loader: ({ context }) => finish(context.queryClient),
  component: Finished,
  pendingComponent: FinishingLink,
  pendingMs: 0,
  pendingMinMs: 0,
  errorComponent: SessionError,
})

function Finished() {
  return <LinkRefused why={Route.useLoaderData()} />
}
