# 24. Money that comes back

Ticket [#36](https://github.com/SuperMo0/Payzo/issues/36), its last part. [Page 23](23-a-bank-speaks-first.md) is about how a bank tells Payzo that something happened. This one is about what Payzo writes into its books then, and whom it tells.

## What it does

Ahmad has paid Lama 750 lira, and it arrived. Three days later 300 of it goes back, for example because Lama's account was closed. Until now only we could see that, in a list of things to look at.

Now Ahmad gets a message: "300 lira came back to you", out of the 750 that had gone to Lama. Lama gets one too: "300 lira left your account again". Whoever has a receipt in their mailbox gets a second email, because the receipt alone no longer tells the whole story. And our books say it.

In the books, the payment itself is still called "completed". That isn't a mistake. But the app no longer says "it's there". Its page now says "300 lira came back to you", the line in the list says so too, and so does the receipt.

## Where things are

| Place | What is in it |
| --- | --- |
| `src/Payzo.Server/Modules/Payments/Carrying/AfterTheEnd.cs` | Looks at what a bank shows, and says which lines are money that goes back. |
| `src/Payzo.Server/Modules/Ledger/Ledger.cs` | `AddMovedAsync` says what fits, and books it. |
| `src/Payzo.Server/Modules/Payments/Paying/PaymentStore.cs` | `BookAsync` saves the entry together with what the person sees. |
| `src/Payzo.Server/Modules/Payments/Activity/MoneyBack.cs` | One part that went back, as one person sees it. |
| `src/Payzo.Server/Modules/Notifications/Telling` | Tells them. |
| `web/apps/payzo/src/features/payments/kind.ts` | How a payment looks to the person who opens it. |
| `web/apps/payzo/src/features/notifications/news.ts` | What an open app takes for news. |
| `tests/Payzo.Server.Tests/Payments/MoneyBackTests.cs` | Every way in which it can go. A good place to start reading. |
| `web/e2e/tests/money-back.spec.ts` | What people read in the app then. |

## Ideas worth knowing

**Why isn't the payment changed?** It would be easy: go to the payment, and write "450" where "750" stood. But it *was* 750, and it *did* arrive. Ahmad has a receipt that says so, and it was right on that day. If we changed the payment, nobody could explain that receipt any more.

People who keep books solved this hundreds of years ago. They write with ink. If something changes, they don't rub out the old line, they write a new one below it. Then the page doesn't only say how things are, but also how they came to be so. Our database even refuses to change a line of the books, whoever asks. When you design something where people may ask "what happened here?", add lines, and don't change them.

**Each bank speaks only for itself.** Ahmad's bank says: "300 came in." Do we now know that 300 left Lama's account? It sounds logical. But the two banks have two computers, and the money can be on its way between them, or one of the two can have made a mistake. If we wrote both down because one bank said so, we would never notice that the other one disagrees.

So the books have two halves. Each half is written on the word of the bank that it belongs to: Ahmad's on the word of Ahmad's bank, and Lama's on the word of Lama's. In between, the 300 stand in an account of our books that is called "pending". If that isn't empty after a week, two banks disagree, and people have to look. A number that must become zero is a very good alarm: you don't need to know *what* went wrong to see *that* something did.

And because each half belongs to one person, it also decides who reads what. Lama doesn't read "your money is gone" because Ahmad's bank said something.

**How do you do something exactly once?** The bank may say the same thing five times. Two copies of our server may hear it in the same second. And some of these lines had been noted by the version before this one, which didn't book them yet.

The first idea is: "Is this message new? Then book it." That goes wrong with every one of the three. The message is new and the money isn't, or the line is old and nobody has booked it. The right question is: "Is this money in the books already?" And only the books can answer that. So the check and the writing are in the same place, and only one at a time may go in there. Whenever something must happen once, ask whoever does it, not whoever talks about it.

**Two people who both check.** The part of the program that asks the banks could also look whether more comes back than there is, before it goes to the books. That sounds twice as safe. But the two look at different moments: the first one looks, then somebody else books something, and then the second one looks. And one day somebody changes the rule in one place only. So there is one that decides, the books, and all others ask it.

**News without a change.** Our program that sends messages had a simple rule: "tell people how the payment stands now, once for each state". It is a good rule for messages that come late or twice. But here the state stays "completed". And if 300 comes back on Monday and 100 on Thursday, that's two pieces of news.

So what makes a piece of news *this* one? Not the state, and not the sum, because if our program is away until Friday, it finds only the sum. Each part needs a name of its own. Now each one is a small row with an id, and everybody who tells it, by phone, by email or in the app, remembers that id. If you ever have to do something once for each thing, first give the things names.

**The app that is still open.** Somebody has opened Payzo in the morning, and at noon we bring out this new version. Their app is still the old one, and it knows: "completed" means "you got it!" If the server had simply put the payment into its list of news again, Ahmad's old app would have shown "You got 750 lira", in the very moment in which 300 came *back*. So the server puts it into a new list. The old app doesn't know that list and says nothing, and the phone shows the message instead. A server always talks to apps that are older than itself.

**Late, and still true.** Our program that sends messages was away for a day. The money arrived, and a part of it went back. Then the program comes back and finds three pieces of news. The first one says: "You got 750 lira, the money is in your account." That was true yesterday. So it isn't sent any more, and the other two have to be complete without it: how much, out of how much, and from whom.

**What is stored and what is said are two things.** "Completed" is a word for our program: the money arrived, and we no longer wait for an answer. "It's there!" is a sentence to Ahmad. Until now the two went together, so the app simply turned one into the other. Now they don't any more. The state stays as it is, because it is still true that the money arrived. The sentence changes, because Ahmad would read something false. One small function looks at both, the state and how much came back, and gives the thing a name. Everything on the screen asks only for that name.

**Don't say more than you know.** Ahmad's page says that 300 lira is back in the account that paid. It doesn't say "Lama has the other 450". That sounds like simple arithmetic, but only Ahmad's bank has spoken, and it knows nothing about Lama's account. Lama's page has a small picture of where the money is. There the ball doesn't lie with Ahmad, it is still on its way there, because Lama's bank knows only that it left. Whenever you write a sentence for somebody, ask: who told us that?

**Proof that gets old.** A receipt is a picture, and a picture can't change. Ahmad can have sent it to somebody on Monday, when it was right. We can't bring that one back. But we can stop making new ones that aren't right any more: from now on the picture says "A part of it came back", with how much and when. Once all of it is back, there is nothing left to prove, so there is no receipt.

**The same name for the same thing.** The phone shows a message, and the open app could say the same. Only one of them should. So they need a way to say "I mean *this* one". Before, they used the payment. But now one payment can have two pieces of news, 300 on Monday and 100 on Thursday. With the payment as the name, the app would say "yes, yes, I have told that" about the second one, and nobody would ever hear of it. Each notification already has a name of its own, its tag. Now the app uses exactly that name.

## How we know it works

- **The example in our rules is a test,** with the same numbers: 300.00 of 1,234.56.
- **The bank says it once, twice, mixed up, late or never.** The first four must give the same books. After "never" there is nothing in the books, because nobody knows it. One day a report from the bank will bring that too.
- **Two copies of the server** hear the same thing in the same moment. The test lets both wait until both have the answer, and then lets them go.
- **Nonsense.** A bank says that more came back than there was, or gives one line two amounts. What fits is booked, and people look at the rest.
- **A flood.** A bank cuts 300 lira into 30,000 parts. All of them are booked, but Ahmad hears only of the first ten. Then people look at it.
- **A phone and an app at the same time.** Two parts come back while the app is closed, while it is open, or while somebody types a PIN and then the app locks. Each part has to be said once, by the phone or by the app.
- **Two people and two banks.** In the running stack, Ahmad pays Lama, the bank sends 300 back, and a minute later both read it on their own phones. If one half is missing, the test says which.
- **Books that make themselves up.** A program invents payments, and lets every second move come three times. After each step it works out in the plainest way where the money must be, and compares.

## Try it yourself

The tests need Docker. Run them with `dotnet test --filter-class "*MoneyBackTests"`.

- In `Ledger.AddMovedAsync`, leave out the question whether the reference is there already. Which tests notice, and what does the database itself say?
- In `PaymentStore.BookAsync`, let the recipient's record change together with the payer's. Which test notices?
- In `GetArrivals`, leave out the condition with `AmountBack`. Read in the test what an old app would have said.
- In `isReplaced` in `news.ts`, compare the payments instead of the tags. Which test notices, and which message would nobody have heard?
- Why is `Kept - Waiting` the most that can come back, and not just `Kept`? Try it with 750 lira and two parts of 500.
