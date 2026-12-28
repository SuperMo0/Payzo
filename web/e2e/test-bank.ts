import { compose } from "./stack.ts"

// Tells the test bank to be difficult, so that a test sees in the real app what Payzo does then. Each control names one account or one
// payment, so tests that run side by side don't notice each other. src/TestBank/Controls/TestControls.cs says what each does.
//
//   const [account] = accountsAtBank(phone)
//   tellBank(account, { givesBack: { afterSeconds: 5 } })    the next payments from this account come back
//   tellBank(account, {})                                    and now everything is as usual again

/** How the bank behaves with the payments of one account. What isn't named is as usual. */
export type Wish = {
  /** An order from this account waits so long in the bank. One that waits for more than five minutes is never carried out. */
  waitsSeconds?: number
  /** What the bank answers to an order from this account, instead of paying. */
  refuses?: "notEnoughMoney" | "overLimit" | "unknownAccount"
  /** The other bank can't add the money. It leaves, and so many seconds later it is back. The reason is one of ISO's, such as AC04. */
  givesBack?: { afterSeconds?: number; reason?: string }
  /** The bank pays, and says nothing about it. */
  isSilent?: boolean
  /** With false, the bank never says that money arrived. Tell both accounts, and a payment stays "settled". */
  saysArrived?: boolean
  /** What goes wrong with the messages that the bank sends by itself about this account. */
  messages?: "twice" | "mixedUp" | "late" | "never"
}

export type BankAccount = { bank: string; number: string; told?: Wish | null }

/** The accounts that were opened with a phone number, such as +963944123456, the oldest first. */
export function accountsAtBank(phone: string): BankAccount[] {
  const found = control("accounts/search", { phone })
  return JSON.parse(found) as BankAccount[]
}

export function tellBank(account: BankAccount, wish: Wish) {
  control(`accounts/${account.bank}/${account.number}`, wish)
}

/** The recipient's bank sends money of a payment back now. */
export function sendBack(payment: string, lira: number, reason = "AC04") {
  const reference = payment.replaceAll("-", "")
  control(`payments/payzo/${reference}/returns`, { amount: lira, reason })
}

/** Only the bank's own network knows the controls by this name, so this asks from inside of it. */
function control(path: string, body: object) {
  return compose(
    ...["exec", "-T", "test-bank", "wget", "-qO-", "-T", "5"],
    "--header=Content-Type: application/json",
    `--post-data=${JSON.stringify(body)}`,
    `http://test-bank-gateway:8081/${path}`,
  )
}
