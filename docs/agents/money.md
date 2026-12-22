# Money rules

Payzo moves money between bank accounts and never holds any. The spec is issue #24; these are the rules to keep in view while coding. Each one needs a test.

## Amounts

- Lira only: the currency is always `SYP`, in new lira. An amount is a whole number of the smallest unit, one hundredth of a lira, and never a decimal. Every money record also carries the currency code. Use `bigint` in PostgreSQL, `long` in C# and an integer in the API. This replaces the advice to use `numeric` in the `supabase-postgres-best-practices` skill.
- Fees round once, in one documented place.
- Balances are read live from the bank, shown and forgotten: they are never stored, cached or logged.

## The ledger

- Every payment is one double entry whose lines add up to zero.
- Entries are only ever added. The server's database role has no `UPDATE` or `DELETE` on them, and a mistake is corrected with a new entry.
- The database checks these rules too, with grants, constraints and foreign keys.

## Paying

- The payment, its ledger entry, its event (in the outbox) and its audit record are saved in one database transaction, or not at all.
- Calls to a bank happen outside that transaction.
- The payment intent is the protection against paying twice: approving it again returns the first result. The app sends no separate key.
- An approval counts only for exactly that intent, unchanged: the same account, recipient, amount and fee. It works once, within 2 minutes.
- Every instruction to a bank carries Payzo's own reference, so sending it twice moves money once.
- A payment ends as **completed**, **refused** or **returned**. Without a clear answer from the bank it is **checking**: keep asking, then open a staff case. Only the bank's answer decides the result.
- While a payment is checking, the app blocks a second one of the same amount to the same person.
- Bank messages can arrive twice, late or out of order, and the result stays the same.

## Control

- Limits are checked inside the transaction that saves the payment, so payments approved at the same moment can't pass them together.
- Limits and fees are settings. Changing them needs a second member of staff, and nobody approves their own request.
- Every payment decision and staff action goes into the audit log, where each record is chained to the one before.
- Every night each bank's statement is compared with the ledger, and each difference becomes a staff case.

## Words

Write "your bank balance", never words that suggest Payzo holds the money.
