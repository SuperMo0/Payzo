# A payment moves in written steps, and the ledger adds an entry for each

Code and tests follow these tables. A step that isn't here doesn't exist.

## The states

| State | What it means | What the app shows |
|---|---|---|
| `sending` | Saved. The instruction is on its way to the bank | Sending |
| `checking` | No clear answer yet | Checking with the banks |
| `completed` | The money is in the other account | Sent |
| `refused` | No money left the account | Not sent, and why |
| `returned` | The money left, and all of it came back | Returned, and why |
| `stopped` | The money left, and not all of it arrived or came back. Only staff can set this | Stopped by a bank, how much came back, and whom to ask |

| From | To | When |
|---|---|---|
| approved intent | `sending` | The approval, the limits and the recipient check are all fine |
| `sending` | `checking` | No ending after 10 seconds (a setting) |
| `sending`, `checking` | `completed`, `refused` or `returned` | The bank's answer says so, as below |
| `checking` | any of the four endings | Two staff members copy it from the bank's document, as below |

**An ending is final.** Each step is a row that is only ever added, and the payment changes only if it is still in the state we expect. Whatever contradicts an ending changes nothing and opens a case.

**A check of the recipient,** such as a sanctions list, belongs where the intent is made, and its result is saved with it. Today nothing is there. Real money can't start without it (`docs/spec.md`).

## Sending, and asking

- **Payzo sends only in the first 5 minutes after the approval,** and always the same instruction with the same references. Each message runs out after 5 minutes, so after 10 minutes no bank starts on one any more (ADR 0004).
- **It asks until there is an ending:** every few seconds at first, then every minute, and every hour after the first day. After 15 minutes the payment is also a case. After `stopped` it asks on, until nothing is missing.
- **If a bank says after 15 minutes that it doesn't know the payment, it never had it.** That is `refused`, and the person reads: "Not sent. We couldn't reach your bank in time, and no money left your account." It doesn't count once this bank has answered about the payment or confirmed that it got it, or after 90 days, when it may have forgotten.

**The seal.** Somebody who can write to the database could plant a payment, and Payzo would send it. So once the server has checked the approval, it seals the payment: a keyed hash of its id, both account numbers, the amount and the time of the approval, with a key of its own from `Keys:Hashing` (ADR 0002). Without a good seal nothing is sent, and a case opens. An intent is sealed when it is made, so that what gets approved is what was shown.

## What the bank must have said

**A message never ends a payment. It only makes Payzo ask.** Messages come twice, late and in any order, and a bank may "refuse" a repeat although the first instruction went through. So only the bank's signed answer to our question counts (ADR 0004). It has the status now and the lines booked for this payment.

| Status | The payer's account | What we do |
|---|---|---|
| `ACCC` | One line out, of exactly the amount | `completed` |
| `RJCT`, `CANC` | No line | `refused` |
| `RJCT`, `CANC` | One line out, of exactly the amount, and all of it back | `returned` |
| `RJCT` with `AM05`, `DUPL` or `DU01` to `DU05` | | `checking`: this is about a repeat |
| `ACSC` | | `checking`: settled between the banks, which doesn't say that the other person has it |
| Any other status, or other lines | | `checking`. A case at once for `BLCK`, a code we don't know, or lines that don't fit |

A bank that uses these codes differently is translated inside its connection.

## When the bank's answer can't end it

Money gets stuck: blocked at the other bank, settled but never confirmed, returned only in part, or forgotten. Then a finance specialist copies the ending from a document of the bank, and a second person approves it. The record names the document. **The document itself has to say that this is the end.** A line that is missing today doesn't, and a phone call isn't a document. Until there is one, the payment stays `checking`.

## The ledger's accounts

| Account | What is in it |
|---|---|
| `bank/A/pending` | Money on its way out of or into bank A |
| `bank/A/final` | Money that bank A confirmed |
| `bank/A/missing` | Money that left an account at A, and neither arrived nor came back |
| `shop/S/owed` | Fees that shop S still has to pay |
| `payzo/earned`, `payzo/collected` | Fees we charged, and fees we received |

Plus means into the account, minus means out of it. The lines of an entry add up to zero, and a line of zero is left out.

## Examples, from bank A to bank B

Every payment starts with `sending`: A pending −, B pending +. Its ending takes both back, and adds what really happened:

| Example | Step | Lines |
|---|---|---|
| 1,234.56 to a shop, fee 6.17 | `completed` | A pending +1,234.56, B pending −1,234.56, A final −1,234.56, B final +1,234.56, shop owed +6.17, earned −6.17 |
| 1.99 to a shop, fee 0 | `completed` | A pending +1.99, B pending −1.99, A final −1.99, B final +1.99 |
| 500.00, refused | `refused` | A pending +500.00, B pending −500.00 |
| 750.00, the account at B is closed | `returned` | A pending +750.00, B pending −750.00, A final −750.00, A final +750.00 |
| 750.00, and only 740.00 came back | `stopped` | A pending +750.00, B pending −750.00, A final −750.00, A final +740.00, A missing +10.00 |
| 200.00, no answer | `checking` | Nothing new. What is in `pending` isn't final, and no screen or total may count it as such |

## Money that moves after the end

- **A refund** is a payment of its own, from the shop to the customer, with its own states.
- **Money that comes back after `completed` or `stopped`,** because of a recall or a late return, is a record of its own, and the payment keeps its ending. It is booked from the bank's answer or report, once for each bank and its reference for the line (`AcctSvcrRef`). More than is left to come back is a case. For 300.00 of the 1,234.56 above: B final −300.00, A final +300.00, shop owed −1.50, earned +1.50. After `stopped` it comes out of A missing instead.
- **Money that arrives after `stopped`** is booked once, from the bank's answer or a document. For 750.00 to a shop: A missing −750.00, B final +750.00, shop owed +3.75, earned −3.75.
- **The monthly fee** is a payment from the shop's bank to Payzo's, sealed and counted from when the server makes it. When 40.00 is completed, the entry also has shop owed −40.00 and collected +40.00. One that ends without money is tried again the next day, as a new payment.
- **A mistake of ours** is corrected with a new entry that names the wrong one. One finance specialist proposes it and a second person approves it.

## The fee is rounded once

The fee is 0.5% of what the shop keeps from a payment, in hundredths, **rounded down**. The rate is saved with the payment. One function does this, and nothing else calculates a fee.

- 0.5% of 1,234.56 is 617.28 hundredths, so the fee is 6.17.
- A refund of 500.00 leaves 734.56, with a fee of 3.67. The entry gives back 6.17 − 3.67 = 2.50.
- Only what is left counts, whether the shop or a bank gave the rest back.
- After the month was already collected, what is given back comes off the next one.

## What the database enforces

- **Adds up to zero.** [Constraint triggers](https://www.postgresql.org/docs/18/sql-createtrigger.html) on the entries and on their lines wait until the end of the transaction. They refuse it if an entry's lines don't add up to zero, or aren't as many as the entry says: none at all, or two more in an old one.
- **Append only.** `payzo_app` may read and insert, and has no `UPDATE`, `DELETE` or `TRUNCATE`. Triggers refuse all three for the tables' owner too.
- **Once.** Unique indexes allow a payment one `sending`, one ending, whichever it is, and one arrival after `stopped`, and each bank's reference for a line back only once.
- **Whole numbers.** Amounts are `bigint`, never zero, and the currency is `SYP`.

An administrator can switch a trigger off. ADR 0006 says how that is noticed.

## Considered

- **One entry at the end only.** A payment that is still checking would be in no ledger, just when it matters most.
- **Marking lines as final later.** That is an edit. "Pending" and then "final" entries are how [TigerBeetle](https://docs.tigerbeetle.com/coding/two-phase-transfers/) does it.
- **A payment that goes from `completed` to `returned`.** People would see "Sent" change its mind.

## Not confirmed

ISO's own lists of codes couldn't be opened from here. The meanings above come from a copy: [status codes](https://cdn.jsdelivr.net/npm/@taprsvp/iso20022_external_codes@1.0.1/code_sets/external_payment_transaction_status_code.json), [reasons](https://cdn.jsdelivr.net/npm/@taprsvp/iso20022_external_codes@1.0.1/code_sets/external_status_reason_code.json). Check them against the originals in #36.
