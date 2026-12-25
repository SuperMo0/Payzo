import { seenOffer } from "@/shared/seen-offer"

/** Whether Home still offers to turn notifications on. */
export const [useSeen, hideOffer] = seenOffer("payzo.notifications-offer")
