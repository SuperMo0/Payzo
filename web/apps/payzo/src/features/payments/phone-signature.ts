import { useQuery } from "@tanstack/react-query"
import { useEffect, useEffectEvent, useRef, useState } from "react"
import { getPaymentOptions } from "@/shared/api/generated/payments"
import { refusalOf } from "@/shared/api/problem-of"
import { setHasPasskey, useLock } from "@/shared/api/session"

/**
 * As long as a payment can be approved after it was prepared (`Intent.cs`). What the phone has to sign was asked for after that. So once in a while, after a
 * reload or a second try, the phone is still asked although the time is over. Then the server says so, and nothing is paid.
 */
const LASTS_MS = 2 * 60_000

/**
 * Lets the phone sign a payment after Face ID or a fingerprint. An iPhone lets a page ask for that only right after a tap. So
 * what the phone has to sign is there before it, and so is the code that asks.
 * @param isOver Nobody has to approve it any more.
 */
export function usePhoneSignature(intentId: string, isOver: boolean) {
  const hasPasskey = useLock(({ hasPasskey }) => hasPasskey)
  /** A question that was signed is of no use any more, whatever the server says about it. */
  const [round, setRound] = useState(0)
  const [isAsking, setAsking] = useState(false)
  // All of them read here: TanStack Query draws this again only for what is read while it is drawn, and a tap has to find the newest.
  const { data, error, isStale, refetch } = useQuery({
    queryKey: ["payment-question", intentId, round],
    queryFn: async () => {
      const [phone, { options }] = await Promise.all([
        import("@/shared/proof/passkeys"),
        getPaymentOptions({ intentId }).catch((error: unknown) => {
          // Somebody has turned it off since, in another window. The PIN is still there, and says so.
          if (refusalOf(error) === "no-passkey") setHasPasskey(false)
          throw error
        }),
      ])
      return {
        sign: () => phone.signWithPasskey(options),
        close: phone.closeQuestion,
      }
    },
    enabled: hasPasskey && !isOver,
    staleTime: LASTS_MS, // until then nothing asks again by itself: that would end this one
    gcTime: 0,
    retry: false, // the next tap does it
  })

  /** Changes when nobody wants the phone's answer any more. */
  const turn = useRef(0)
  const close = () => {
    turn.current++
    setAsking(false)
  }
  const leave = useEffectEvent(close)
  useEffect(
    () => () => {
      leave()
    },
    [],
  )

  return {
    isOn: hasPasskey,
    wasTurnedOff: refusalOf(error) === "no-passkey",
    isAsking,
    /** Whoever leaves, or takes the PIN, doesn't approve anything on the phone any more. */
    close,
    /**
     * Asks the phone, and hands over what it has signed. If the question is there, nothing is awaited before the phone is asked. If it is
     * too old, the server is asked first, and mostly nobody looks at their phone in vain.
     * @param onSigned Gets the signature, or nothing if the person has closed the phone's question.
     */
    ask: async (onSigned: (passkey?: object) => Promise<unknown>) => {
      const mine = ++turn.current
      setAsking(true)
      try {
        const { sign } =
          data && !isStale
            ? data
            : (await refetch({ throwOnError: true })).data!
        if (turn.current !== mine) return // they have left while the question was still on its way
        await Promise.resolve()
        const passkey = await sign()
        if (turn.current !== mine) return
        await onSigned(passkey)
        if (passkey) setRound((round) => round + 1)
      } catch (error) {
        if (turn.current === mine) throw error
      } finally {
        if (turn.current === mine) setAsking(false)
      }
    },
  }
}
