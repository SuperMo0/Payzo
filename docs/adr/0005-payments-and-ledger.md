# A payment moves in written steps, and the ledger adds an entry for each

A payment can be slow, fail halfway or get no answer. This page says which steps exist, what the bank must have said before each, and what the ledger writes. Code and tests follow these tables. A step that isn't here doesn't exist.

## The states

| State | What it means | What the app shows |
|---|---|---|
| `sending` | Saved. The instruction is on its way to the bank | Sending |
| `checking` | No clear answer yet | Checking with the banks |
| `completed` | The money is in the other account | Sent |
| `refused` | No money left the account | Not sent, and why |
| `returned` | The money left and came back | Returned, and why |

| From | To | When |
|---|---|---|
| approved intent | `sending` | The approval, the limits and the recipient check are all fine |
| `sending` | `checking` | No final answer after 10 seconds (a setting) |
| `sending`, `checking` | `completed`, `refused` or `returned` | The bank said so, as below |

**The three endings are final.** Each step is a row that is only ever added, and the payment changes only if it is still in the state we expect. So a message that comes twice, late or in the wrong order changes nothing. If it contradicts an ending, it opens a case.

If the server stops between saving and calling the bank, a job sends the same instruction again, with the same reference. An unanswered payment is asked about every few seconds at first, then every minute, and becomes a case after 15 minutes. The asking goes on.

**A check of the recipient,** such as a sanctions list, belongs where the intent is made. Its result is saved with the intent, and an intent without one can't be approved. Today nothing is there, and nothing empty stands in for it. Real money can't start without it (`docs/spec.md`).

## What the bank must have said

| Status in `pain.002` | Meaning | What we do |
|---|---|---|
| `ACCC` | It is in the other account | `completed` |
| `RJCT`, `CANC` | Refused or cancelled | `refused`, unless we already heard that the money left (`ACSC`, `ACWP`): then `checking` until it is back |
| `ACSC` | Settled between the banks, which doesn't say that the other person has it | `checking` |
| `RCVD`, `ACTC`, `ACCP`, `ACFC`, `ACSP`, `ACWC`, `ACWP`, `PATC`, `PDNG` | On its way | `checking` |
| `BLCK`, or a code we don't know | Stuck | `checking`, and a case at once |

`returned` needs a `camt.054` that shows the whole amount back in the payer's account. If less came back, it stays `checking` and becomes a case.

A bank that turns the instruction down straight away counts as `RJCT`. A lost connection or a time-out never does: that is `checking`.

A bank that uses these codes differently is translated inside its connection. `completed` always means the same: the other person has the money.

## The ledger's accounts

Payzo holds no money, so these accounts aren't balances anybody could spend. They record what moved, and what shops owe.

| Account | What is in it |
|---|---|
| `bank/A/pending` | Money on its way out of or into bank A |
| `bank/A/final` | Money that bank A confirmed |
| `shop/S/owed` | Fees that shop S still has to pay |
| `payzo/earned`, `payzo/collected` | Fees we charged, and fees we received |

Plus means into the account, minus means out of it. The lines of an entry add up to zero.

## One example of each ending

**Completed.** Somebody at bank A pays a shop at bank B 1,234.56 lira. The fee is 6.17.

| Step | Lines |
|---|---|
| `sending` | A pending −1,234.56, B pending +1,234.56 |
| `completed` | A pending +1,234.56, B pending −1,234.56, A final −1,234.56, B final +1,234.56, shop owed +6.17, earned −6.17 |

Between two people the fee lines are missing.

**Refused.** 500.00 from A to B.

| Step | Lines |
|---|---|
| `sending` | A pending −500.00, B pending +500.00 |
| `refused` | A pending +500.00, B pending −500.00 |

**Returned.** 750.00 from A to B, but the account at B is closed.

| Step | Lines |
|---|---|
| `sending` | A pending −750.00, B pending +750.00 |
| `returned` | A pending +750.00, B pending −750.00, A final −750.00, A final +750.00 |

The two last lines are the two lines on bank A's statement, so the nightly check finds both.

**Checking.** 200.00 from A to B, without an answer. There is only the entry of `sending`: A pending −200.00, B pending +200.00. Going to `checking` writes nothing. Whatever is still in `pending` isn't final, and no screen or total may count it as such.

## Money that moves after the end

- **A refund** is a payment of its own, from the shop to the customer, with its own states.
- **A recall the bank accepted, or a late return,** is a record of its own, linked to the payment, for the amount that came back. The payment stays `completed`. For 300.00: B final −300.00, A final +300.00.
- **The monthly fee** is a payment from the shop's bank to Payzo's. When 40.00 is completed, the entry also has shop owed −40.00 and collected +40.00.
- **A mistake of ours** is corrected with a new entry that names the wrong one. One finance specialist proposes it and a second person approves it.

## The fee is rounded once

The fee is 0.5% of what the shop keeps from a payment, in hundredths, **rounded down**, so a shop never pays more than 0.5%. The rate is saved with the payment. One function does this, and nothing else calculates a fee.

- 1,234.56 is 123,456 hundredths. 0.5% is 617.28, so the fee is 617: 6.17 lira.
- The shop refunds 500.00 and keeps 734.56. 0.5% of that is 367.28, so the fee is 3.67. The entry gives back 6.17 − 3.67 = 2.50.
- Working from what is left means that many small refunds end at the same fee as one large one, and a full refund ends at zero.
- After the month was already collected, what is given back comes off the next one.

## What the database enforces

- **Adds up to zero.** A [constraint trigger](https://www.postgresql.org/docs/18/sql-createtrigger.html) that waits until the end of the transaction adds up each entry's lines, and refuses the transaction if they aren't zero. It also counts them: an entry says how many lines it has, so nobody can slip two more into an old one.
- **Append only.** `payzo_app` may read and insert, and has no `UPDATE`, `DELETE` or `TRUNCATE`. Triggers refuse all three for the tables' owner too.
- **Once.** A payment can have each step, and each step its entry, only once.
- **Whole numbers.** Amounts are `bigint`, never zero, and the currency is `SYP`.

These rules were tried on PostgreSQL 18, with the examples above. An administrator can switch a trigger off. That is why the audit record of each step repeats the entry's lines, and the nightly check compares the two (ADR 0006).

## Considered

- **One entry at the end only.** A payment that is still checking would be in no ledger, just when it matters most.
- **Marking lines as final later.** That is an edit. Adding "pending" and then "final" entries is how [TigerBeetle](https://docs.tigerbeetle.com/coding/two-phase-transfers/) does it.
- **TigerBeetle itself.** It is a second database, so the payment and its entry could no longer be saved together.
- **Rounding once for the whole month.** The statement's lines would no longer add up to its total.
- **A payment that goes from `completed` to `returned`.** People would see "Sent" change its mind, and a partial return has no place in it.

## Not confirmed

ISO's own list of status codes couldn't be opened from here. The meanings above come from a [copy of it](https://cdn.jsdelivr.net/npm/@taprsvp/iso20022_external_codes@1.0.1/code_sets/external_payment_transaction_status_code.json). Check them against the original in #36.
