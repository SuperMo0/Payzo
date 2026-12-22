import { getBotCheck } from "@/shared/api/generated/sign-in"
import { refusalOf } from "@/shared/api/problem-of"
import { UnreachableError } from "@/shared/api/send"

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
  next ??= solve()
  // Whoever needs it hears that it failed. Until then it is nobody's problem.
  next.catch(() => undefined)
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
  try {
    const [question, { solution }] = await Promise.all([
      getBotCheck(),
      import("./bot-check-solver"),
    ])
    return await solution(question)
  } catch (error) {
    // Without a connection, that is what the person has to hear.
    throw error instanceof UnreachableError ? error : new BotCheckError(error)
  }
}
