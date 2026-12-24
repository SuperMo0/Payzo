import type { Place } from "./movement"
import type { Page } from "./outcome-page"

/** Where the money is on the picture. In between, it is on its way to the other one. */
export const PLACES: Record<Page, Place> = {
  completed: "theirs",
  received: "mine",
  refused: "mine",
  returned: "mine",
  settled: "going",
  late: "going",
  coming: "coming",
  lost: "theirs",
  sending: "nowhere",
  checking: "nowhere",
  asking: "nowhere",
  offline: "nowhere",
  noAnswer: "nowhere",
  stopped: "nowhere",
}
