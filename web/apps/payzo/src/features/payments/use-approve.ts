import { inDigits } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { useQueryClient } from "@tanstack/react-query"
import { useTranslation } from "react-i18next"
import * as z from "zod/mini"
import { getGetMeQueryOptions } from "@/shared/api/generated/me"
import type { IntentResponse, Proof } from "@/shared/api/generated/model"
import { getGetPaymentIntentQueryKey } from "@/shared/api/generated/payment-intents"
import { pay } from "@/shared/api/generated/payments"
import { refusalOf } from "@/shared/api/problem-of"
import { ServerError } from "@/shared/api/send"
import { useLock } from "@/shared/api/session"
import { useErrorWords } from "@/shared/error-words"
import { isMissingFile } from "@/shared/releases/missing-file"
import { recordError } from "@/shared/telemetry/record-error"
import { fallOut } from "./movement"
import { type Approval, type BackBecause, usePaying, withKey } from "./paying"
import "./pay-words"

/** What the server says about a wrong PIN besides. */
const WrongPin = z.object({ triesLeft: z.int() })

/**
 * Sends the approval, and writes down what became of it where every screen reads it. The one that has sent it may be gone by then,
 * so nothing here looks at how that one was.
 */
export function useApprove(intent: IntentResponse) {
  const { t } = useTranslation()
  const look = useLook()
  const wordsFor = useErrorWords()
  const queryClient = useQueryClient()
  const hasPasskey = useLock(({ hasPasskey }) => hasPasskey)
  const { approval, setDraft, setApproval, setAgain } = usePaying()
  const { id } = intent
  const queryKey = getGetPaymentIntentQueryKey(id)

  const note = (is: Approval["is"], says?: string) => {
    setApproval({ intent: id, is, says })
    return says
  }
  /**
   * Nothing came of this try. But one from before the tap can still arrive late, and then the page goes on saying that. It never says that nothing was paid:
   * another window can have done it.
   */
  const noteFailed = () =>
    approval?.intent === id && approval.is === "notArrived"
      ? note("notArrived")
      : note("refused", t("pay.approve.failed"))
  /** It can't be approved any more. Whoever has typed something for it goes back to that, and reads why. */
  const isOver = (backBecause: BackBecause, says?: string) => {
    setDraft((draft) => draft && { ...draft, backBecause })
    return note("over", says)
  }

  /** For what is only wrong with the PIN. */
  const aboutThePin = (error: unknown) =>
    [wordsFor(error), hasPasskey ? t("proof.passkeyInstead") : ""]
      .join(" ")
      .trim()

  /**
   * What to say about a refusal. Says nothing if something else comes.
   * @param wasSent Whether the approval had left the phone. Until then, this one can't have paid anything.
   */
  const explain = async (error: unknown, wasSent: boolean) => {
    const refusal = refusalOf(error)
    // Only a refusal that has a name says that nothing was sent. After an error of ours, whatever it is called, an answer that
    // got lost, or one that makes no sense, the payment can be there. So the page says that nobody knows, and asks.
    const isOurs = error instanceof ServerError && error.status >= 500
    if (!refusal || refusal === "request-running" || isOurs) {
      if (wasSent) {
        recordError(error)
        return note("unanswered")
      }
      if (!isMissingFile(error)) return note("refused", wordsFor(error))
      recordError(error)
      return noteFailed()
    }
    switch (refusal) {
      case "intent-over":
        return isOver("tookTooLong")
      case "recipient-changed":
        return isOver("changed")
      case "same-payment-since":
        return isOver("paidSince")
      // They have removed the account since this was prepared, for example on another phone.
      case "unknown-account":
        return isOver("accountGone", t("pay.approve.accountGone"))
      // Payzo has stopped payments at one of the two banks since then, or the recipient has no account any more.
      case "bank-without-payments":
        return isOver("bankStopped", t("pay.amount.bankStopped"))
      case "not-on-payzo":
        return isOver("cantReceive", t("pay.amount.cantReceive"))
      case "same-payment-underway":
        // Another window was faster, so the question comes now. If it doesn't, these words say the same.
        setAgain("")
        await queryClient.refetchQueries({ queryKey })
        return note(
          "refused",
          `${t("pay.again.wait")}. ${t("pay.again.waitText")}`,
        )
      // Mostly it was only an old question: another window has asked since. So nobody reads that it wasn't their face. There is a new one by now.
      case "wrong-passkey":
      case "challenge-over":
        return noteFailed()
      case "wrong-pin":
      case "payments-locked":
      case "sign-in-again": {
        const triesLeft =
          error instanceof ServerError
            ? WrongPin.safeParse(error.answer.body).data?.triesLeft
            : undefined
        fallOut()
        if (triesLeft)
          return note(
            "refused",
            t("pay.approve.wrong", {
              count: triesLeft,
              number: inDigits(String(triesLeft), look),
            }),
          )
        // It was the last one. `PaymentsLocked` shows the way out, as soon as the server has said which lock it is.
        const me = await queryClient
          .query({ ...getGetMeQueryOptions(), staleTime: 0 })
          .catch(() => undefined)
        return note("refused", me?.paymentLock ? undefined : aboutThePin(error))
      }
      case "too-many-pins":
        return note("refused", aboutThePin(error))
      default:
        return note("refused", wordsFor(error))
    }
  }

  /** @param proof Nothing if the person has closed the phone's question. */
  const approve = async (proof?: Proof) => {
    if (!proof) return noteFailed()
    note("asking")
    try {
      // Its key is the id of the intent, which can become one payment and no more. So a retry has the same key, also after
      // a reload, and nothing about the payment has to be kept on the phone for that.
      const payment = await pay({ intentId: id, ...proof }, withKey(id))
      // What the server was asked before that is out of date, however late its answer comes.
      await queryClient.cancelQueries({ queryKey })
      const known = queryClient.setQueryData<IntentResponse>(
        queryKey,
        (intent) => intent && { ...intent, paymentId: payment.id },
      )
      // The app has forgotten all answers meanwhile, because somebody unlocked another tab. Then the server says it once more.
      if (!known) note("unanswered")
      return undefined
    } catch (error) {
      return await explain(error, true)
    }
  }
  return {
    approve,
    /** For what goes wrong before the phone has signed. */
    sayWhatFailed: (error: unknown) => explain(error, false),
  }
}
