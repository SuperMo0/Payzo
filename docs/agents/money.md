# Money rules

Payzo moves money between bank accounts and never holds any. The spec is `docs/spec.md`, and ADR 0005 has every step of a payment and what the ledger writes. These are the rules to keep in view while coding. Each one needs a test.

## Amounts

- Lira only: the currency is always `SYP`, in new lira. An amount is a whole number of the smallest unit, one hundredth of a lira, and never a decimal. Every money record also carries the currency code. Use `bigint` in PostgreSQL, `long` in C# and an integer in the API. This replaces the advice to use `numeric` in the `supabase-postgres-best-practices` skill.
- Beside a number on the screen stands the sign: `ل.س` in Arabic, `SYP` in English. A screen reader would spell that out, so it hears the word: "1,500 ليرة". Sentences have the word too, such as "رصيدك في البنك 1,500 ليرة". `Amount` and `amountText` in `@payzo/ui` do both.
- Fees round once, in one function. ADR 0005 has the rule and an example.
- Balances are read live from the bank, shown and forgotten: they are never stored, cached or logged.

## The ledger

- Every step of a payment that changes the ledger adds one double entry, whose lines add up to zero.
- Entries are only ever added. The server's database role has no `UPDATE` or `DELETE` on them, and a mistake is corrected with a new entry.
- The database checks these rules too, with grants, constraints and foreign keys.

## Paying

- The payment, its ledger entry, its event (in the outbox) and its audit record are saved in one database transaction, or not at all.
- Calls to a bank happen outside that transaction.
- Two things protect against paying twice. The payment intent: approving it again returns the first result. And the `Idempotency-Key` header, required on every request that creates something or moves money:
  - The app makes one key, a UUID, for each thing a person does, and sends the same key with every retry.
  - The same request again gets the first result. The same key with other content is refused (422), a missing key too (400), and so is a retry while the first request is still running (409).
  - The key, a fingerprint of the request and the result are saved for that customer in PostgreSQL, in the same transaction as what the request did. They are kept for 24 hours.
- An approval counts only for exactly that intent, unchanged: the same account, recipient, amount and fee. It works once, within 2 minutes.
- Every instruction to a bank carries Payzo's own reference, so sending it twice moves money once. A bank where that isn't sure isn't used for payments (ADR 0008). It is sent only with a good seal and for a few minutes after the approval. After that, only ask (ADR 0005).
- A payment ends as **completed**, **refused** or **returned**. Without a clear answer from the bank it is **checking**: keep asking, then open a staff case. When the money left but nobody confirms that it arrived, it is **settled**, perhaps for good. That is never shown or counted as completed. Only the bank's answer to our question ends it, or two staff members who copy it from a document of the bank that says it is the end. Only they can set **stopped** (ADR 0005).
- While a payment is sending or checking, the app blocks a second one of the same amount to the same person, and the server refuses it. After **settled**, or when it arrived a moment ago, the app asks first. The server says which (`samePayment`). An answer counts only for what was asked: the server refuses an intent that was made before the first payment was approved (ADR 0005).
- A message from a bank never ends a payment and books nothing, it only makes Payzo ask. So messages can arrive twice, late or in any order, and the result stays the same. One thing stays of it: once a bank has named a payment, nobody believes that the payer's bank never had it, and the payment stays checking instead of refused (ADR 0005).
- Money that comes back after **completed** changes no ending. It is booked in two halves, each on the word of its own bank and once for each of its references, and a person reads only the half that is theirs. Whether it fits, only the ledger says (ADR 0005).

## Control

- Limits are checked inside the transaction that saves the payment, so payments approved at the same moment can't pass them together. A payment counts on the day on which it was approved, by the days of Damascus, unless it was refused or came back (ADR 0005).
- Limits and fees are settings. Changing them needs a second member of staff, and nobody approves their own request.
- Every payment decision and staff action goes into the audit log, where each record is chained to the one before.
- Every night each bank's report on our payments is compared with the ledger, and each difference becomes a staff case.

## Words

Write "your bank balance", never words that suggest Payzo holds the money.
