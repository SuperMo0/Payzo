import type {
  ArrivalResponse,
  ArrivalsResponse,
  MoneyBackResponse,
} from "@/shared/api/generated/model"

/**
 * Something that the app tells somebody about their money: a payment that came, is on its way or came back, or a part of one that went
 * back after it had arrived.
 */
export type News = Omit<MoneyBackResponse, "id" | "currency"> & {
  /** That of the notification about it (`PushContent.cs`). So the app and the phone know of each other what they say. */
  tag: string
  isPart: boolean
  kind: ReturnType<typeof kindOfArrival | typeof kindOfPart>
}

/** What an answer of the server has, the newest first. */
export const newsIn = ({ arrivals, back }: ArrivalsResponse | OlderResponse) =>
  [
    ...arrivals.map((one): News => ({
      ...one,
      tag: `payment-${one.id}`,
      payment: one.id,
      paymentAmount: one.amount,
      isPart: false,
      kind: kindOfArrival(one),
    })),
    ...(back ?? []).map((one): News => ({
      ...one,
      tag: `back-${one.id}`,
      isPart: true,
      kind: kindOfPart(one),
    })),
  ].sort((a, b) => changeOf(b) - changeOf(a))

/** While a release goes out, a server from before it can still answer. It knows nothing of what goes back. */
type OlderResponse = Omit<ArrivalsResponse, "back"> & { back?: undefined }

/**
 * What happened to it, with the names that `kindOf` in `features/payments` has for the same. "وصلتك" is only for money that is there: the
 * server says `completed`.
 */
function kindOfArrival({ state, direction }: ArrivalResponse) {
  switch (state) {
    case "completed":
      return "received"
    case "settled":
      return "coming"
    default:
      return direction === "out" ? "returned" : "lost"
  }
}

/** All of it can be one part. To whoever sent it, that is the same as if it had come back before it arrived. */
function kindOfPart({ direction, amount, paymentAmount }: MoneyBackResponse) {
  const isAll = amount === paymentAmount
  if (direction === "out") return isAll ? "returned" : "partBack"
  return isAll ? "allLeft" : "partLeft"
}

/** When it last changed. The server says it of everything, so these times can be compared with each other, but not with the phone's clock. */
export const changeOf = ({ changedAt }: { changedAt: string }) =>
  Date.parse(changedAt)

/**
 * Whether nobody has to hear of this one any more, because there is something newer about it. Each part stays news beside the others. But
 * once a part has gone back, "you got it" isn't the whole truth.
 */
export const isReplaced = (one: News, by: News[]) =>
  by.some(
    ({ tag, payment, isPart }) =>
      tag === one.tag || (isPart && !one.isPart && payment === one.payment),
  )
