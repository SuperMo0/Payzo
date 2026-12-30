# A payment moves in written steps, and the ledger adds an entry for each

Code and tests follow these tables. A step that isn't here doesn't exist.

## The states

| State | What it means | What the app shows |
|---|---|---|
| `sending` | Saved. The instruction is on its way to the bank | Sending |
| `checking` | No clear answer yet | Checking with the banks |
| `settled` | The money left the payer's bank and was settled with the other one. Nobody has confirmed that it arrived | It has left your bank. The other bank is adding it, usually by … (later: see below) |
| `completed` | The money is in the other account | Sent |
| `refused` | No money left the account | Not sent, and why |
| `returned` | The money left, and all of it came back | Returned, and why |
| `stopped` | The money left, and not all of it arrived or came back. Only staff can set this | Stopped by a bank, how much came back, and whom to ask |

| From | To | When |
|---|---|---|
| approved intent | `sending` | The approval, the limits and the recipient check are all fine |
| `sending` | `checking` | No clear answer after 10 seconds |
| `sending`, `checking` | `settled`, `completed`, `refused` or `returned` | The banks' answers say so, as below |
| `settled` | `completed` or `returned` | The same |
| `settled` | `checking` | A refusal, or lines that no longer fit. A code that only passes by changes nothing |
| `checking`, `settled` | any of the four endings (after `settled`, not `refused`) | Two staff members copy it from the bank's document, as below |

**The last four are endings, and an ending is final.** Each step is a row that is only ever added, and the payment changes only if it is still in the state we expect. Whatever contradicts an ending changes nothing and opens a case. A payment can become `settled` again, but the ledger writes that only the first time.

**A check of the recipient,** such as a sanctions list, belongs where the intent is made, and its result is saved with it. Today nothing is there. Real money can't start without it (`docs/spec.md`).

## Sending, and asking

The times here are those of the test banks. **Each connection has its own** (ADR 0008). One thing holds for all: "I don't know it" counts only when the last instruction has run out.

- **Payzo sends only in the first 5 minutes after the approval,** and always the same instruction with the same references. Once the bank has shown that it has it, Payzo only asks. Each message runs out after 5 minutes, and 10 minutes after the approval at the latest, also if the server stood still before it sent one. So after 10 minutes no bank starts on one any more (ADR 0004).
- **It asks until there is an ending:** every few seconds at first, then every minute, and every hour after the first day. After 15 minutes the payment is also a case, unless it is `settled` (below). That holds too if something goes wrong inside Payzo each time it asks. After `stopped` it asks on, until nothing is missing.
- **If a bank says after 15 minutes that it doesn't know the payment, it never had it.** That is `refused`, and the person reads: "Not sent. We couldn't reach your bank in time, and no money left your account." It doesn't count once this bank has answered about the payment or confirmed that it got it, also to another copy of the server, or after 90 days, when it may have forgotten. Nor does it count once either of the two banks has named the payment in a message of its own (see "When a bank speaks first"). Nor does it count while Payzo has stopped using this bank for payments (ADR 0008): then the payment stays `checking` and is a case.
- **A silent bank holds up only those who wait for it.** Each copy of the server has 16 places at each bank (`Payments:AtOnceAtOneBank`). Whoever asks a bank takes a place there, and goes on to the recipient's bank before asking that one. If that one is full, it is asked another time. The last 4 places are for new payments (`Payments:KeptForNewPayments`): those that can still be sent, and whose bank has never shown that it has them. Only they can come too late. That holds also for one that went out, because its instruction may have got lost. After its 5 minutes a payment isn't new any more, also if it never went out. Otherwise, in a long outage, the stuck ones would keep these places for good. Of the new ones, those that never went out come first: a bank that is only slow may have the others already. There is no limit for all banks together, or a few silent ones would fill it. For the same reason each bank has a circuit breaker of its own, also when several share one gateway.
- **One person can have 10 payments on their way** (`Payments:MostUnderway`), and prepare 60 in an hour on each phone and 300 on all of them together (`Payments:MostIntentsAnHour`, `Payments:MostIntentsAnHourOnAllPhones`). Otherwise somebody could take all places at a bank, or fill the database. Preparing one needs no PIN, so each phone has a limit of its own: a thief with a copy of its cookie uses up only that one (WEB-14). A `settled` payment doesn't count, because it can stay so.
- **If nothing was ever sent and nothing can be any more, the payment is `refused` at once.** That happens when their bank gives no permission for the account any more, or when Payzo has stopped using one of the two banks for payments (ADR 0008). In the second case the reason is `notSentByPayzo`, and it doesn't say which bank it was. (The person can't remove the account meanwhile: see below.) No bank has to say so, because Payzo writes down each time before an instruction goes out. Of "it goes out" and "it was never sent", only one can be written down, also when two copies of the server have the payment in their hands. If the bank says 403 to the instruction itself, that proves nothing. It only becomes the reason that the person reads, once "I don't know it" counts.

**What is looked at once more when the payment is saved.** The account to pay from has to be there still. Whoever changes a customer's accounts and whoever saves a payment take the same turn (`LinkedAccountsTurn`), so an account can't go at that moment, and as long as a payment from it is `sending` or `checking`, it can't be removed. The recipient's account and its name have to be those that the payer saw. If the recipient has chosen another account since, or their bank has another name for them, the payment is refused, and the payer looks once more. If they have no account any more that gets money, the payer reads "not on Payzo yet", as when they look somebody up. And if Payzo has stopped using the payer's own bank for payments, the payer reads that. Nobody can hold somebody else's account, so if the recipient changes it in the last milliseconds before the payment is saved, the money still goes to the account whose name the payer saw.

**The same amount to the same person, twice.** Whoever approves an intent has been told what they had paid before it was made (`samePayment` in its answer). Nobody has asked them about anything paid after that: in a second window, or because an approval got lost on its way and arrived late, when they had already paid with a new intent. So the server also refuses an intent if this person has paid the same amount to the same person **since it was made**, and that payment is `settled` or `completed` (`same-payment-since`). The answer about an intent says it before that (`wasPaidSince`), so the app goes back to the amount before anybody types a PIN in vain. The next intent is made after the first payment, so it says so, the app asks, and "yes" counts for that new one. A payment that was refused or came back is in nobody's way. If all of the first one had arrived and has come back since, the refusal still holds, because that one stays `completed`: this is enough, since an intent lasts only two minutes, and the next one asks instead of refusing. For this to have no gap, preparing and saving take the same turn, one after the other for each payer, and read the clock only after that. So an intent either sees a payment, or that one was approved after it. (Each server has a clock of its own. Between two of them, a gap of a few milliseconds is left.) **Only the same amount is compared.** Whoever pays somebody 500 and then 501 isn't asked, although the second one can be a mistake too: two different amounts are what two different payments look like, and a question that comes too often is answered without reading it.

**The seal.** Somebody who can write to the database could plant a payment, and Payzo would send it. So once the server has checked the approval, it seals the payment: a keyed hash of its id, both people, both banks and account numbers, the payer's name, the note, both references, the amount, the fee, what it was approved with and when, whether a bank has told the recipient's name, and the account that the payer typed, if they did, with a key of its own from `Keys:Hashing` (ADR 0002). Without a good seal nothing is sent, nobody can "pay again" with it, and a case opens. What a phone signed isn't under the seal, because it stays only for minutes and the seal for good. It is encrypted for this one row, so nobody can put another there, and a payment without it isn't sent (ADR 0004). An intent is sealed when it is made, so that what gets approved is what was shown. What each of the two people sees is sealed too, and without a good seal it isn't shown. **Each seal says its version.** Whoever puts something more under a seal adds a version and leaves the old ones as they are (`SealVersions`), because payments from before a release still have them. **A new version takes two releases:** the first can only read it, and the next one writes it. While a release goes out, the copies from before it still run, and a version that they don't know is a forgery to them.

**A payment to the number of an account,** which its payer has typed (#38), can be for somebody who isn't on Payzo. Then it has no recipient (`recipient_id` is empty), and there is no record, no notification and no part of money that came back for them. Everything else is the same: the ledger knows only banks. If the account belongs to a customer, they see the payment like every other one, and **the payer must never learn that.** So for the payer, the account that they typed is whom they have paid (`to_account_lookup`), also if they pay the same person by phone too: in the list of people paid before the two stand apart, and paying the same amount both ways gives no warning. A warning would say whose account it is. An intent never says it either: it has a recipient or a typed account, and never both.

**If the bank tells no name,** the end of the number stands in its place in the payer's record, such as "•••• 4417", and beside it that nobody has checked a name (`name_is_checked`). So nothing that reads a record ever finds an empty place, also not an app or a worker from before there were such payments. Whoever knows them says it better.

No release makes such payments yet. This one can read them, so that its copies can take care of them while the next one goes out. Until then, it refuses to save one (`intent-over`) and to pay one again.

## What the bank must have said

**A message never ends a payment. It only makes Payzo ask,** and it can keep Payzo from believing "I don't know it" (below). Messages come twice, late and in any order, and a bank may "refuse" a repeat although the first instruction went through. So only the bank's answer to our own question counts (ADR 0004). The payer's bank gives the status now and the lines it booked for this payment. The recipient's bank is asked too, if its connection can say that money arrived. **The first row that fits counts:**

| Status at the payer's bank | Lines for this payment | What we do |
|---|---|---|
| `ACCC` | One line out, of exactly the amount | `completed` |
| Any but a refusal | One line out, and at the recipient's bank one line in, both of exactly the amount | `completed` |
| `RJCT`, `CANC` | No line | `refused` |
| Any | One line out, of exactly the amount, and all of it back | `returned` |
| `ACSC`, or any but a refusal once it is `settled` | One line out, of exactly the amount, and nothing back | `settled` |
| Everything else | | `checking`. A case at once for `BLCK`, a code we don't know, or lines that don't fit |

- **`RJCT` with `AM05`, `DUPL` or `DU01` to `DU05` is no refusal.** It is about a repeat, and says nothing about the payment. A bank can give several reasons, and one of these is enough, wherever it stands.
- **A refusal counts only if we know every reason in it.** `PaymentCodes` has the list. Without a reason it counts too. One that the bank wrote in its own words, or that says that something broke or took too long (`AB01` to `AB11`), is like a code we don't know: by then the money may have moved. So is `AM07`: an authority has blocked the amount, and it may be stuck.
- **`ACCC` counts only from somebody who can know it:** the bank that has the recipient's account, or a network that hears from it. From any other bank Payzo reads it as `ACSC`.
- **A line in a bank's daily report counts like one in an answer,** together with the last status and the lines we already know, because a report has only its own day. A line that is missing there says nothing.
- **The recipient's bank ends nothing alone.** Without a line out at the payer's bank, its line in is a case.
- **Why money came back** stands on its line (`RtrInf` in `camt.052`), and the payer reads it. ISO has a list of its own for that, and some codes mean something else there than in a refusal: `AC16` is the wrong number of a card in the one, and an account that a court holds in the other.
- If money arrived and all of it came back before anybody told us, the payment ends as `returned`. That is just as true, and the ledger's sums are the same. But if B still shows the money then, it is a case.
- **A bank can forget the lines** of money that left and came back, and still say `RJCT`. If Payzo never heard that the money had left, it reads a refusal then. That isn't the whole story, but nothing in it does harm: the payer has their money.

## When a bank speaks first

A bank can say by itself that something happened to a payment (ADR 0004). Payzo then asks, and the table above decides as always.

- **As long as the payment has no ending, Payzo asks at once,** instead of at the next time that it would have. Many messages are one question: it asks about one payment every 2 seconds at most. If the banks don't answer, it goes on like that for a minute. After that, only the usual questions at the usual times go on, as if nobody had spoken.
- **A payment that has ended is asked about too,** because money can come back later. Nobody is waiting for it, so Payzo asks **a minute after** the first message. Then the two or three messages that a bank sends about one payment are one round of questions to both banks. Without an answer it asks again every hour. After a week it stops, with a report for people. A new message begins that anew.
- **After the end, nothing is sent, and the ending stays.** Money that came back after `completed` is booked (see "Money that moves after the end"). People hear, once for each payment and reason, of whatever contradicts the ending: a status that doesn't go with it or that we don't know, a line that shouldn't be there, or one that has another amount than before. The lines that the banks show at the moment of the ending are judged in the same way.
- **No message gets lost.** The payment notes when the bank said it (`told_at`). A turn takes that away only if it is still the same moment as when the turn began, and only if every bank that it asked has answered, or after a week. So a message that comes while Payzo is asking makes it ask once more. After the end it stays also while one half of money that went back is missing (see "Money that moves after the end"). If money is back already when a payment ends, Payzo writes the moment there itself, because perhaps nobody has asked the other bank yet.
- **A line that Payzo knows already is no news,** if its reference, direction and amount are the same. Then nobody asks. Everything else asks, also the same amount under another reference. An ordinary payment gets one more round that way: when the payer's bank says that the money has arrived, nobody asks the other one, so its line is new. That round brings it.
- **Payments without an ending come first.** Of the places at a bank, those that have ended get only what is left while half of the ordinary ones are free.

**What a bank that speaks and then is silent costs the other one.** Each turn asks the payer's bank and then the recipient's, also if one of them has answered before. So one message costs a healthy bank at most about 30 questions more for a payment without an ending, and about 170 in a week for one that has ended. It answers each at once, and Payzo waits for the silent one only at that one's places. A bank can cause that for many payments, but only for those that it knows, and with 600 messages a minute at most.

**A bank that has named a payment has it.** The recipient's bank can know a payment only from the payer's, and the payer's only from Payzo. So from the first message of either that fits (`first_told_at`, which stays for good), "I don't know it" doesn't prove any more that the payment never got there. It stays `checking`, people look at it (`Contradiction`), and nobody reads that no money left, or they would pay again. If it had ended as "the bank never had it" before that, the ending stays, and people hear of it too. This is all that a message can do besides making Payzo ask. It only ever keeps Payzo from saying something, and never leads to an ending. Payzo sends the payment and asks about it as before.

**`payments.lines` has the lines of the banks for a payment that has ended,** only from their answers to our own questions and never from a message. The ledger can't do this: it has one entry for a step, with the reference of a line only where money moved after the end, and what doesn't fit is never booked. The other way round, a line that is noted here isn't booked because of that: only the ledger knows what it has. And the kept messages have every line, but no server can read them (ADR 0010). The server can add rows here and never change one.

## `settled`: it left, and we don't know more

Where banks pay each other through a settlement system, the payer's bank often learns only that the money was settled. `settled` says exactly that.

- **The words change with time.** At first: "It has left your bank. The other bank is adding it, usually by …". After that time: "It left your bank on … We don't know whether it arrived. Ask the other person, or your bank", with the payment's reference.
- **It may stay so for good, and that isn't a case.** It becomes one if the recipient's bank could say that the money arrived and doesn't by the usual time, if the lines stop fitting, or if somebody reports that the money isn't there.
- **After the usual time Payzo asks once a day.** Once there are daily reports (#55), it asks only a bank that could still say that the money arrived. For all others the reports are enough: money that comes back carries our reference (rule 7).
- **The usual time is a setting of each connection,** and may be missing. Then the app names none, and a day counts as usual. Each person gets the time of their own bank, because the other one's could give away which bank it is.
- **Everything that needs the money to be there waits for `completed`:** "Sent", the cashier's green screen, the shop's fee, and a refund. So a shop can link only a bank that says at once when money arrived. A daily report is no help at a till.
- **It holds nobody up.** The same amount to the same person is possible again, after a question (see below). Only while the first one is `sending` or `checking`, the server refuses a second one. An account can be closed, because money that comes back goes to the bank account. But it counts towards the limits, because the money left.

## When the bank's answer can't end it

Money gets stuck: blocked at the other bank, settled but missing, returned only in part, or forgotten. Then a finance specialist copies the ending from a document of the bank, and a second person approves it. The record names the document. **The document itself has to say that this is the end.** A line that is missing today doesn't, and a phone call isn't a document. Until there is one, the payment stays as it is.

## How much somebody can send

**50,000 lira a day and 300,000 a month,** for each person and from all their accounts together (`Payments:MostSentADay` and `Payments:MostSentAMonth`, in hundredths). Days and months begin at midnight in Damascus.

- **A payment belongs to the day on which it was approved,** also if its money moves after midnight. It counts from that moment on, and stops counting once it is `refused` or `returned`. All other states count: the money has left, or it may have.
- **What comes back after `completed` still counts,** and so does all of a payment that is `stopped`. The payment keeps its ending, so its day keeps it too.
- **Payzo looks twice.** When an intent is made, so that nobody types a PIN in vain. And in the transaction that saves the payment, after the lock on that person's payments. So fifty approvals at the same moment wait for each other, on all copies of the server, and each counts those before it. Whatever a bank says meanwhile can only make room.
- **An account whose name nobody can check** (ADR 0008) gets less: of a day's 50,000 lira, at most 5,000 go to all such accounts together (`Payments:MostSentADayToUncheckedNames`). If it held for each payment alone, ten of them would get around it. Whether the name was checked is under the seals of the intent and the payment.
- **The bank's own limit is another one.** Payzo doesn't know it. The bank refuses the payment (`OverBankLimit`), and the person reads that it was their bank.
- **PostgreSQL says when a day begins in Damascus.** .NET could too, but the image in which Payzo runs has no time zones. It would work on a developer's computer and in the server's tests, and fail in that image.
- **The settings can't be anything.** The server doesn't start if a day's limit is above that of a month, if the one for unchecked names is above that of a day, or above a million lira a day and five million a month. When it starts, the log says all three in lira.
- **What was refused is counted,** by the limit and by whether it was an intent or its approval (`payzo.payments.over_limit`), without anything about the person.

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

Every payment starts with `sending`: A pending −, B pending +. Each later step takes back what is no longer pending, and adds what really happened:

| Example | Step | Lines |
|---|---|---|
| 1,234.56 to a shop, fee 6.17 | `completed` | A pending +1,234.56, B pending −1,234.56, A final −1,234.56, B final +1,234.56, shop owed +6.17, earned −6.17 |
| 1.99 to a shop, fee 0 | `completed` | A pending +1.99, B pending −1.99, A final −1.99, B final +1.99 |
| 500.00, refused | `refused` | A pending +500.00, B pending −500.00 |
| 750.00, the account at B is closed | `returned` | A pending +750.00, B pending −750.00, A final −750.00, A final +750.00 |
| 750.00, and only 740.00 came back | `stopped` | A pending +750.00, B pending −750.00, A final −750.00, A final +740.00, A missing +10.00 |
| 200.00, no answer | `checking` | Nothing new. What is in `pending` isn't final, and no screen or total may count it as such |
| 750.00, settled | `settled` | A pending +750.00, A final −750.00. B pending stays, because nobody confirmed that half |
| … and it arrived | `completed` | B pending −750.00, B final +750.00, and the fee if B is a shop |
| … or all of it came back | `returned` | B pending −750.00, A final +750.00 |
| … or only 740.00, and staff ended it | `stopped` | B pending −750.00, A final +740.00, A missing +10.00 |

## Money that moves after the end

- **A refund** is a payment of its own, from the shop to the customer, with its own states. Its part of the fee is given back once the money has left the shop, at `settled` or `completed`, and is owed again if the refund comes back. What can still be refunded is the payment, minus its refunds, minus everything that either bank says came back.
- **Money that comes back after `completed` or `stopped`,** because of a recall or a late return, is a record of its own, and the payment keeps its ending. It is booked from the bank's answer or report, once for each bank and its reference for the line. For 300.00 of the 1,234.56 above: A final +300.00, B pending −300.00.
  - **B's half waits for B's word,** if B can speak for itself: B pending +300.00, B final −300.00, shop owed −1.50, earned +1.50. If B is first, its line waits until A shows the money, because until then nobody knows where it is. A and B can cut the same money into different parts, so only the sums are compared.
  - If B never tells us anything, both halves are booked at once. After `stopped`, the money comes out of A missing (#48). If B learns to speak between two parts of one payment, it also shows the line of the first, which is booked already on the word of A, and nobody can tell that. Then the sums don't come out even, and after a week people look at it.
  - **As long as one half is missing, Payzo asks both banks every hour, for a week.** After that, two banks disagree: a case, and what is booked stays, so a shop still owes the fee. The week begins when the half goes missing, and nothing that a bank says meanwhile begins it anew, or a bank that says something every few days could keep the case from ever coming up. If a bank speaks after that week, both are asked once more, and the other half is booked if it is there by then.
  - **What doesn't fit is a case at once, and isn't booked:** more than is left to come back, a reference that has another amount than before, or one that this bank has used for something else. So a bank needs a reference of its own for each line, also if both people have their account there (rule 7 in ADR 0004). If a bank has ever shown the payment itself twice, a line back can be the correction of that, so it isn't booked either. Its answer now isn't enough to tell, because a bank can forget lines and still show the correction.
  - **Only the ledger says what fits and what it has already** (`ILedger.AddMovedAsync`), while it holds its lock on the payment. So it makes no difference how often a bank says something, how many copies of the server hear it at the same moment, or whether a line was noted long before.
  - **Nobody asks about a payment that has ended unless a bank speaks.** So money that comes back is booked only once one of the two banks has said something. From a bank that says nothing by itself, the daily report has to bring it (#55).
  - **What a person reads follows the half that is theirs,** and never comes before it is booked. The payer reads how much came back, when and why, once A has said so. The recipient reads how much left their account again and when, once B has. If B can't speak, both halves are booked on the word of A, and both people read it then, just as the recipient had read "it arrived" on the same word. The recipient never reads why, also not after `returned`: it could say something about the payer.
  - Each half of each part is a row in `payments.money_back`, made together with its entry. Its id is what people are told once (ADR 0011). **Only the first ten parts of a payment have one for each person.** A bank can cut 750 lira into 75,000 parts, and nobody's phone and mailbox belong to a bank. More than ten are booked and count in the sum, and they are a case.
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
- **One after the other.** Each entry names the payment's entry before it, from which it was worked out. No two can name the same, and none can name itself or a later one. So two steps at the same moment that don't know of each other are never both booked. In our code, the second one waits for the first. The database numbers the entries, because an id only begins with a time, and each server has its own clock.
- **Once.** Unique indexes allow a payment one entry each for `sending` and `settled`, one for its ending, whichever it is, and one for an arrival after `stopped`, and each bank's reference for a line back only once. `settled` and `refused` exclude each other.
- **Whole numbers.** Amounts are `bigint`, never zero, and the currency is `SYP`.

An administrator can switch a trigger off. ADR 0006 says how that is noticed.

## Considered

- **One entry at the end only.** A payment that is still checking would be in no ledger, just when it matters most.
- **Marking lines as final later.** That is an edit. "Pending" and then "final" entries are how [TigerBeetle](https://docs.tigerbeetle.com/coding/two-phase-transfers/) does it.
- **Calling `settled` finished.** Every payment that comes back afterwards would have been shown as "Sent".
- **Keeping it on `checking`.** With a settlement system most payments would become cases, and people would read that something is wrong.

## Where the codes come from

On 23 December 2026 we compared every code here and in `PaymentCodes` with ISO's own list, the [external code sets](https://www.iso20022.org/sites/default/files/media/file/ExternalCodeSets_XLSX.zip) of the third quarter of 2026 (`3Q2026_externalcodesets_v1.xlsx`, a file from 1 December 2026). The three lists in it are `ExternalPaymentTransactionStatus1Code`, `ExternalStatusReason1Code` and `ExternalReturnReason1Code`. Until then we only had a copy that somebody else had made.

- **All of our codes are in it,** and mean what we took them for. `ACSC` is only for banks that agreed to use it, so #59 asks each bank what it means by it.
- **Changed:** `AM07` isn't a clear refusal any more. `SL15` and `SL16` are limits of the bank for a period, and the person reads that now.
- **Left out on purpose:** nine statuses about cheques, cash, payment requests and checks of names, which Payzo doesn't use, and most of the 317 reasons. Whatever isn't in our list ends nothing and is reported, so a bank that uses one more shows us which.

ISO brings out a new list every three months. #59 compares again with the list that a real bank uses.
