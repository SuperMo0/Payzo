import { createFileRoute } from "@tanstack/react-router"
import {
  FinishingLink,
  LinkRefused,
} from "@/features/banks/link-refused-screen"
import { finish } from "@/features/banks/finish-link"
import { UnlockFirst } from "@/features/lock/unlock-first"
import { SessionError } from "@/shared/session-screens"

/** Where a bank sends people back. It is outside the customer's screens, because they may be signed in elsewhere. */
export const Route = createFileRoute("/bank-link/$connection")({
  loader: ({ context }) => finish(context.queryClient),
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
