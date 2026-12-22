import { solveChallenge } from "altcha-lib"
import { deriveKey } from "altcha-lib/algorithms/web/pbkdf2"
import type { Challenge } from "altcha-lib/types"
import type { BotCheckQuestion } from "@/shared/api/generated/model"

/** Nobody waits longer than this for a sum that takes a cheap phone two seconds. */
const TIMEOUT_MS = 30_000

/**
 * Solves the sum with ALTCHA's library. The browser itself calculates (Web Crypto), away from the page, so typing
 * stays smooth without a worker of our own.
 */
export async function solution({ parameters, signature }: BotCheckQuestion) {
  const challenge = { parameters, signature } as Challenge
  const solution = await solveChallenge({
    challenge,
    deriveKey,
    timeout: TIMEOUT_MS,
  })
  if (!solution) throw new Error("It took too long")
  return btoa(JSON.stringify({ challenge, solution }))
}
