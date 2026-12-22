/*
 * When somebody approves something, the server gives the app a secret for the request that does it. It
 * stays in the memory of this page: a thief with a copy of the cookie doesn't have it.
 */

/** For a request that needs an approval. The server's half is in `ApprovalsInAdvance.cs`. */
export const withApproval = (approval: string | undefined) => ({
  headers: approval ? { "Payzo-Approval": approval } : undefined,
})

let fromSignUp: string | undefined

/** Whoever has just signed up can turn Face ID on without approving it again. */
export function keepSignUpApproval(approval: string) {
  fromSignUp = approval
}

/** Works once, like the approval itself. */
export function takeSignUpApproval() {
  const approval = fromSignUp
  fromSignUp = undefined
  return approval
}
