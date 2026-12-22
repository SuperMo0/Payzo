import { getBotCheck } from "@/shared/api/generated/sign-in"
import { refusalOf } from "@/shared/api/problem-of"

/** This phone can't solve the sum, or couldn't load what solves it. */
export class BotCheckError extends Error {
  constructor(cause?: unknown) {
    super("The bot check has no solution", { cause })
    this.name = "BotCheckError"
  }
}

/** The solution for the next code, which may still be on its way. Each one is good for one code. */
let next: Promise<string> | undefined

/**
 * Before the server sends a code, the phone has to solve a sum. It takes a cheap phone a second or two, and nobody
 * sees it. Call this when somebody starts to type, so that it is solved when they are done.
 */
export function prepareBotCheck() {
  if (next) return
  const solving = solve()
  next = solving
  // If it fails while nobody waits for it, it is nobody's problem, and the next one may work.
  solving.catch(() => {
    if (next === solving) next = undefined
  })
}

/** Asks for a code with the solution, which `prepareBotCheck` may have ready. */
export async function askWithBotCheck<T>(
  ask: (botCheck: string) => Promise<T>,
) {
  try {
    return await ask(await take())
  } catch (error) {
    // It was solved long ago, so the server wants another one.
    if (refusalOf(error) !== "bot-check-failed") throw error
    return await ask(await take())
  }
}

function take() {
  prepareBotCheck()
  const solution = next!
  next = undefined
  return solution
}

async function solve() {
  const solver = import("./bot-check-solver")
  solver.catch(() => undefined) // that is handled below, after the question
  // If this fails, the person hears of the connection or of our server, and nothing about their phone.
  const question = await getBotCheck()
  const { solution } = await solver.catch(blamePhone)
  return solution(question).catch(blamePhone)
}

function blamePhone(error: unknown): never {
  throw new BotCheckError(error)
}
