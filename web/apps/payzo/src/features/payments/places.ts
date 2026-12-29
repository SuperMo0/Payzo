import type { Place } from "./movement"
import type { Page } from "./outcome-page"

/** Where the money is on the picture. In between, it is on its way to the other one. */
export const PLACES: Record<Page, Place> = {
  completed: "theirs",
  refused: "mine",
  returned: "mine",
  partBack: "mine",
  settled: "going",
  late: "going",
  coming: "coming",
  lost: "theirs",
  // It has left my account, and only the other bank knows whether it is there.
  partLeft: "theirs",
  allLeft: "going",
  sending: "nowhere",
  checking: "nowhere",
  asking: "nowhere",
  offline: "nowhere",
  noAnswer: "nowhere",
  stopped: "nowhere",
}

/** It went over to the other one, and came back to me. */
export const hasComeBack = (page: Page) =>
  page === "returned" || page === "partBack"
