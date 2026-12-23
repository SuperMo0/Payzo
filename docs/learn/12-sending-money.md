# 12. Send lira to a phone number

Ticket [#34](https://github.com/SuperMo0/Payzo/issues/34). This page is about the server's half. The screens come next.

## What it does

You type a phone number and an amount, and see the full name of whoever you are about to pay. You type your PIN. Then your bank sends the money to their bank, and both of you see it in Activity. Payzo never touches the money. It asks your bank to pay, and listens carefully to what the bank says.

That sounds easy, and most of the time it takes a second. This page is about the other times: the bank doesn't answer, the server stops in the middle, somebody taps twice, or somebody tries to cheat. **The money has to move once or not at all, and Payzo must always know which, or say that it doesn't know.**

## Where things are

| Place | What is in it |
| --- | --- |
| `src/Payzo.Server/Modules/Payments` | Preparing, approving, sending and asking, and what both people see. |
| `src/Payzo.Server/Modules/Ledger` | The books: what happened to the money of every payment. |
| `src/Payzo.Server/Modules/Admin` | The audit log: who did what. |
| `src/BankGateway/Messages` | The bank's side: taking an order, carrying it out once, and saying how it stands. |
| `docs/adr/0005-payments-and-ledger.md` | Every step of a payment, as tables. The code follows them. |

## The way of a payment

```text
prepared ──PIN──▶ sending ──▶ completed        the money is there
 (2 minutes)        │  │
                    │  ├────▶ refused          no money left your account
                    │  ├────▶ returned         it left, and all of it came back
                    │  └────▶ settled          it left, and nobody has said yet that it arrived
                    ▼
                 checking ──▶ any of these      we don't know yet, and keep asking
```

## Ideas worth knowing

**First show it, then sign it.** When you tap "next", nothing moves. The server writes down exactly what you see: this account, this person, this amount. That is called a **payment intent**. Your PIN approves *that*, and the request with the PIN doesn't even have an amount in it. So nobody can show you 100 lira and let you sign for 1,000. After two minutes it is over, because a price you agreed to an hour ago may not be what you want now. And if Huda has chosen another account in these two minutes, with another name on it, your PIN counts for nothing: you agreed to the name that you saw.

**"It failed" is a dangerous sentence.** You call a friend and say "please pay Huda 500". The line goes dead. Did they hear you? If you say "it failed" and pay her yourself, she may get 1,000. If you say "it's done", she may get nothing. The only honest answer is "I don't know, I'll ask". Computers have this problem all the time, and there is no trick that makes it go away. So Payzo has a state for it: **checking**. An error message, a lost connection or silence never means "refused". Only the bank's own signed answer ends a payment.

**Ask, don't listen.** Banks send messages like "payment refused". They can come late, twice or in the wrong order, and one can even be about the second try, although the first one went through. So a message never ends anything. Payzo asks the bank itself: "How does payment 4711 stand now?" and believes the answer to exactly that question.

**Sending twice without paying twice.** If nobody heard us, we have to say it again. That is safe because every payment has a name that never changes, and the bank promises: the same name moves money only once. Imagine an order at a bakery with your number on it. You can hand in the same slip five times, and you get one cake. This is called **idempotent**, a long word for "doing it again changes nothing".

**The same for your thumb.** The app gives each thing you do a random number and sends it along (`Idempotency-Key`). If you tap twice, or the app tries again in a tunnel, the server sees the same number and gives you the first answer again. Two taps in the same moment are the hard part, because neither has finished when the other begins. Then the database decides: it keeps each number only once.

**When may we say "it never got there"?** The bank answers "I don't know this payment". Is that the end? Not if our letter is still on its way. So every order says until when it counts, and Payzo sends only for five minutes. After fifteen, no letter can still be underway, and then "I don't know it" means that no money moved. But if the bank has *ever* known it, those words mean only that it has forgotten.

**Even if we fall asleep.** Imagine our server looks at the clock, sees "four minutes, still time", and then freezes for ten minutes, letter in hand. That happens, for example when its machine is moved. It wakes up and posts the letter. If the letter said "good for five minutes from now", the bank would pay, although another copy of the server has already told you that nothing was sent. So the letter says "good until 12:10", counted from your PIN and not from when it leaves. **A deadline belongs into the message, because whoever checks a clock can be late by the time they act.**

**The bank can be slow too.** Our first gateway wrote down how long an order counts, and then waited for the bank's old computer, all in one go. When it lost patience, it threw both away, also the note. So it later said "refused, too late", while the order was still waiting in the old computer, and then the money left. A reviewer found it. Now the note is saved before the waiting begins. The rule behind it: **write down what you are about to do before you do it, and never hold something open while you wait for somebody else.**

**Two books that keep each other honest.** For every step, Payzo writes an entry into the **ledger**. An entry never says just "500 left". It says where the 500 came from *and* where they went, and both together are always zero. That is **double-entry bookkeeping**, and merchants have used it for more than 500 years, because a mistake shows by itself: the sum isn't zero. For 500 lira from Jasmine Bank to Cloud Bank it looks like this:

| Step | Jasmine, on its way | Cloud, on its way | Jasmine, for sure | Cloud, for sure |
| --- | --- | --- | --- | --- |
| sending | −500 | +500 | | |
| completed | +500 | −500 | −500 | +500 |
| **what is left** | **0** | **0** | **−500** | **+500** |

"On its way" is there from the first moment, so a payment that nobody knows the end of is in the books too, just when it matters most. And no screen ever counts it as finished.

**Ink, not pencil.** Nobody can change an entry or delete one, not even we. The database refuses it. If something was wrong, a new entry corrects it, and both stay readable. It also refuses an entry that doesn't add up, a second ending, and two steps that didn't know of each other. Why not check that in our code? We do. But code has mistakes, and there will be more of it. The database looks at every entry, whoever writes it.

**All or nothing.** The payment, its entry in the ledger, the note about who approved it and what you see in Activity are saved together. If the power goes out in the middle, none of them is there. This is a **transaction**. The call to the bank is never inside one: a bank can take ten seconds, and nothing can be "undone" at a bank.

**What if the server stops right after saving?** Then the payment is in the database, and nobody has told the bank. Every second, each copy of the server looks for payments without an ending and takes care of them. So the next one simply goes on. There is no list in anybody's memory that could get lost.

**Two hands on one payment.** We always run more than one copy of the server. Whoever takes a payment writes "mine until 12:03:45" on it. If that copy dies, the time passes, and another one takes it. And if both have it for a moment after all, each step says what it expects: "from *checking* to *completed*". Only one of them can be right.

**One closed counter must not close the whole post office.** At first our server could wait for 32 answers at once, whichever bank they came from. Then one bank falls asleep, all 32 stand in front of its counter, and you, with a healthy bank, wait behind them until it is too late. Now each bank has its own line, and whoever waits for the *other* person's bank stands there, and not at yours. The last places in each line are for letters that can still be sent and that the bank has never confirmed, because only those can come too late. Our first rule was "letters that were never sent". It sounds the same, but think of a long outage: nothing can be sent, so every old letter stays "never sent" for ever, stands in the last places, and the new ones wait behind letters that nobody may send any more.

**A seal against ourselves.** Somebody who runs our database could write a payment into it by hand, from your account to theirs, and Payzo would send it. So when you approve a payment, the server puts a seal on it: a number worked out from everything in it and from a secret that isn't in the database. Before every sending it checks the seal. A planted payment has none. A changed one has the wrong one. Neither is sent, and an error in the log calls for people. The seal also says its version. If we put one more thing under it next year, payments that are on their way that day still have the old seal, and must not look like forgeries. The other way round it is just as dangerous: a new copy of the server runs beside an old one for some minutes, and the old one has never seen the new seal. So first all copies learn to read it, and only the next release writes it.

**One payment, two diaries.** You and Huda each have a record of your own. Yours says "to Huda, from my account ending in 4417". Hers says "from you, to my account ending in 9023". Neither says anything about the other one's bank. The database shows each of you only your own, even if our code forgets to ask for the right one.

**Five wrong PINs, and who can use them against you.** After five wrong PINs, nobody can pay until there is a new PIN. Good, but think like a thief: "I have the stolen phone. I can't guess the PIN, but I can lock the owner out again and again." So each phone can do that once. After that, it only locks itself. A clever thief types four, waits until you mistype once on your other phone, and has locked you out without ever typing five. So the phone with the most wrong ones pays for it, not the one with the last. And a patient thief, who stops after four each time and lets your right PIN bring the tries back? Twenty wrong ones in two weeks also use up a phone. The last thief has your phone *and* your SIM card. After five on the phone they went on typing where people sign in, and each wrong one made all your phones wait, twice as long each time: in a test, almost 16 hours. Now each place waits for its own mistakes only. We asked before we changed it: can they guess more often that way? A small program tried every order of typing. It is 25 guesses on the first day, and it was 26.

## How we know it works

- **Everything that can go wrong, in every order.** A test makes up courses: the order is lost, the answer is lost, the bank waits ten minutes and then pays, two orders wait at once. After each step it compares what Payzo says with the bank's real books. "Sent" has to be true, and "not sent" has to stay true.
- **Twenty-one kinds of unkind banks.** They confirm before they book, send money back in two parts, book a hundred times too much, or say "done" when nothing was done. 4,000 made-up courses check that what Payzo says is true each time, and that no ending ever has to be taken back.
- **At the same moment.** Two copies of the server, two steps, five taps, ten returns. The tests hold one of them still until the other one is there too, so they don't depend on luck.
- **As a cheat.** One test changes each part of a payment in the database, one after the other. Another plants a whole one with its books and its notes. Nothing is sent.
- **Mistakes on purpose.** We put mistakes into our own code and looked whether a test notices. A few weren't noticed, and those tests are better now. A test that has never failed has never proven anything.

## Try it yourself

- Pay somebody, and read the books: `docker compose exec postgres psql -U postgres payzo -c 'select number, step, account, l.amount from ledger.entries e join ledger.lines l on entry_id = e.id order by number, position'`. Add up one entry in your head.
- Try to cheat: `update ledger.lines set amount = 1`. You are the administrator there. What does the database say?
- Stop the bank with `docker compose stop test-bank`, pay somebody, and wait ten seconds. What does Payzo say, and what doesn't it say? Start the bank again within five minutes.
- Do the same, and start it again after twenty minutes. Why is the answer another one now?
- Approve a payment and stop Payzo in the same second: `docker compose kill payzo`. Start it again and look into Activity.
- Pay the same amount to the same person twice. When does Payzo only ask, and when does it refuse?
- Change a payment before it is sent, with the bank stopped: `update payments.payments set amount = amount * 10 where state = 'sending'`. Start the bank, and look into Payzo's log.
