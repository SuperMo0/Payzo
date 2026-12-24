# 12. Send lira to a phone number

Ticket [#34](https://github.com/SuperMo0/Payzo/issues/34). First comes the server's half, and then the screens.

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
| `web/apps/payzo/src/features/payments` | The screens: to whom, how much, the PIN, and what became of it. |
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

## What the screens have to do

The screens are what people believe. A server can be as careful as it likes: if the phone says "sent!" too early, somebody has read a lie about their money.

**Say no more than you know.** Between your last digit and the answer, there are about two seconds in which nobody knows anything. In them the tunnel begins, the battery dies, or our server falls over. The easy way is to show "something went wrong, try again", and that is the sentence that makes people pay twice. So the app divides all answers into two kinds. The server says *no*, and names the reason: then nothing was sent, and you may try again. Everything else, whatever it is, means "we don't know". Then the page says exactly that, and "don't pay again", and goes on asking until there is an answer. "وصلت!" on an orange page comes only when the bank has said that the money is there. Money that has left and that nobody has confirmed yet says "خرجت من بنكك", which is true, and less.

**Asked about what?** If you pay Huda 500 and then 500 again, Payzo asks whether you mean it. You say yes, and pay. Fine. Now open two windows, prepare 500 to Huda in both, and pay in the first. In the second, the page with the PIN has been there all the time. It was made *before* the first payment, so nobody has ever asked you about that one. Type your PIN, and Huda has 1,000. The same happens without a second window: your approval gets stuck in a tunnel, you start again and pay, and then the first one crawls out of the tunnel and arrives too. A question only covers what was known when it was asked. So the server compares two times: when was this prepared, and when was the other one approved? If the other one is younger, the answer is no, and you are asked again, this time about everything. We tried it with fifty windows at once. Before the repair, two of them paid.

That repair was safe, and annoying. The page with the PIN noticed the other payment too, asked "pay again?", took your yes and your PIN, and then the server said no, because that yes was about an old question. So you answered twice and typed twice. The server had known it all along and hadn't said so. Now it does, in the same answer that the page reads anyway, and the page goes back before you type anything. **Being right isn't enough. Say it as early as you know it.** (A test had missed this, because it held back exactly the answer that would have shown it. A test that makes the world simpler than it is only sees the simple world.)

**A key that nobody has to keep.** To try again safely, the app needs the same `Idempotency-Key` as before, also after you closed the app in the middle. Where do you keep it? Not in the browser's storage: somebody else may use this phone next. The solution was there already. The prepared payment has an id, that id stands in the address of the page, and one prepared payment can become one payment at most. So the id *is* the key. A reload, a second window and a phone that was locked in between all find the same one, and nothing has to be stored.

**What you type is written on glass.** The number, the name, the amount and the note live only in the memory of the open page. They are in no address, because addresses end up in histories and logs, and in no storage. When the phone locks, the screens go away and everything on them too. That costs you ten seconds of typing if you are slow. It costs a thief everything. There was one hole in the glass: a phone that two people share. Rami types a payment, opens a second tab, and signs out there. Lama signs in. The first tab slept through all of that. When it woke up, it asked "is somebody signed in?", heard "yes", and was content. That was the wrong question: *is it still the same person?* Now the second tab doesn't shout "something changed" to the first, but says what: "it's still me, I only unlocked", or anything else. And after anything else, the page starts from nothing.

**A number that is too long, or not finished.** Our first version kept the first ten digits of whatever you pasted. That sounds harmless. But a number from Lebanon, `+961 70 123 456`, cut to ten digits, is a perfectly good number in Syria, `0961 701 234`, and belongs to a stranger. You would have seen their name, and maybe not looked. So we refused pasted numbers that were too long, and were proud of it. Then a reviewer *typed* one, key by key: `963944123456`. After nine digits our code said "that is a whole number, somebody forgot the 0", made `0963 944 123` of it, and ignored the last three keys. Another stranger. The mistake was the same one again: throwing digits away and deciding from the rest. Now every digit stays where you typed it, and all of them decide together. 963 at the beginning is always the country. One digit too many, and the name is gone at once. There are people whose number really begins with 0963, though. They read what to do: type the 0 too. The rule: **when something doesn't fit, say so. Never make it fit, and never decide before you have read all of it.** A test types seven numbers in eight ways, key by key, and looks after each key.

**The app doesn't do sums.** It knows your balance and what you typed, so it could forbid "too much". It only says so, and lets you go on. Maybe your salary arrived a second ago. The bank knows, and the app only thinks it knows.

**Who remembers the answer?** You type your PIN and, while the request is on its way, press "back". The page notices that something is still open and brings you to the approval again. But it is a *new* page: the old one is gone, and the answer is addressed to the old one. So the new page didn't know that you had paid, and asked for your PIN. You would have typed it, sure that you hadn't paid yet. Nothing bad would have happened, thanks to the key above, but a page that asks for a PIN says "you haven't paid", and that was a lie for ten seconds. Now the answer is written down in a place that every page reads. **Whoever may be gone when the answer comes must not be the only one who hears it.**

**A dead end is a bug too.** Somebody pays from their only account and removes it on another phone. "Continue" did nothing at all: no account, no payment, no word. Nothing was wrong with the money, and the person was stuck. For every "no" we now ask three questions. What does the page say? Is it true? And what can this person do next, with exactly the accounts that they have? If the answer is "link another one", that button stands there, in the place where their thumb already is.

**Movement is a guest.** Six balls jump together, become the money and land in their seat. It is lovely the first time. But the page with the answer is there from the first moment, with all its words and buttons, and the balls only fly above it. One tap and they are gone. If you have asked your phone for less movement, they never come. Nothing ever waits for a movement, and no movement decides anything.

**Every file has a price.** Whoever opens Payzo for the first time downloads at most 170 kB, and paying must not cost them anything, because they can't pay yet. So these screens come when somebody taps "إرسال". The surprising part was how much *little* things cost: words that only customers read, a dozen icons in a dozen files, a pattern of 300 letters that checks whether a time looks like a time. We took all of that out, and the limit stayed where it was.

## How we know it works

- **Everything that can go wrong, in every order.** A test makes up courses: the order is lost, the answer is lost, the bank waits ten minutes and then pays, two orders wait at once. After each step it compares what Payzo says with the bank's real books. "Sent" has to be true, and "not sent" has to stay true.
- **Twenty-one kinds of unkind banks.** They confirm before they book, send money back in two parts, book a hundred times too much, or say "done" when nothing was done. 4,000 made-up courses check that what Payzo says is true each time, and that no ending ever has to be taken back.
- **At the same moment.** Two copies of the server, two steps, five taps, ten returns. The tests hold one of them still until the other one is there too, so they don't depend on luck.
- **As a cheat.** One test changes each part of a payment in the database, one after the other. Another plants a whole one with its books and its notes. Nothing is sent.
- **A bank that says nothing to one person.** The browser tests use the real server and the real test bank. For some of them, the bank is told to sleep for one customer, while everybody else goes on paying. Others cut the line at the worst moment: the request arrived, and the answer didn't. Then they count the money at the bank.
- **Mistakes on purpose.** We put mistakes into our own code and looked whether a test notices. A few weren't noticed, and those tests are better now. One said "a key ends the movement". It pressed a key and then waited until nothing moved any more. But every movement ends by itself after a second, so this test could never fail. Now it looks at once. A test that has never failed has never proven anything.

## Try it yourself

- Pay somebody, and read the books: `docker compose exec postgres psql -U postgres payzo -c 'select number, step, account, l.amount from ledger.entries e join ledger.lines l on entry_id = e.id order by number, position'`. Add up one entry in your head.
- Try to cheat: `update ledger.lines set amount = 1`. You are the administrator there. What does the database say?
- Stop the bank with `docker compose stop test-bank`, pay somebody, and wait ten seconds. What does Payzo say, and what doesn't it say? Start the bank again within five minutes.
- Do the same, and start it again after twenty minutes. Why is the answer another one now?
- Approve a payment and stop Payzo in the same second: `docker compose kill payzo`. Start it again and look into Activity.
- Pay somebody, and turn off the phone's connection right after the last digit. Read every word on the page. Is there one that isn't true? Turn it on again.
- Type your PIN and reload the page at once, as fast as you can. What does it say?
- Pay the same amount to the same person twice. When does Payzo only ask, and when does it refuse?
- Change a payment before it is sent, with the bank stopped: `update payments.payments set amount = amount * 10 where state = 'sending'`. Start the bank, and look into Payzo's log.
