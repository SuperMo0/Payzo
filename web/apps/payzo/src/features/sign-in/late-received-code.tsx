import { type ComponentProps, lazy, Suspense } from "react"

const ReceivedCode = lazy(() =>
  import("./received-code").then(({ ReceivedCode }) => ({
    default: ReceivedCode,
  })),
)

/** `ReceivedCode`, whose code loads by itself, because few people ever need it. */
export const LateReceivedCode = (
  props: ComponentProps<typeof ReceivedCode>,
) => (
  <Suspense>
    <ReceivedCode {...props} />
  </Suspense>
)
