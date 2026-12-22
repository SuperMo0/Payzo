import { createFileRoute } from "@tanstack/react-router"
import { FinishingLink } from "@/features/banks/finishing-link"
import { LinkRefused } from "@/features/banks/link-refused-screen"
import { UnlockFirst } from "@/features/lock/unlock-first"
import { SessionError } from "@/shared/session-screens"

/** Where a bank sends people back. It is outside the customer's screens, because they may be signed in elsewhere. */
export const Route = createFileRoute("/bank-link/$connection")({
  // Not with the first screen, where only the routes are: nearly nobody comes from a bank.
  loader: async ({ context }) => {
    const { finish } = await import("@/features/banks/finish-link")
    return finish(context.queryClient)
  },
  component: Finished,
  pendingComponent: Finishing,
  pendingMs: 0,
  pendingMinMs: 0,
  errorComponent: SessionError,
})

/** Somebody can need more than five minutes at the bank. Then the app is locked when they come back. */
function Finishing() {
  return (
    <UnlockFirst>
      <FinishingLink />
    </UnlockFirst>
  )
}

function Finished() {
  return <LinkRefused why={Route.useLoaderData()} />
}
