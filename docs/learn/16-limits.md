# 16. How much you can send

Ticket [#37](https://github.com/SuperMo0/Payzo/issues/37). This page is about the server's half. The words on the screen for the amount come after the screens for paying.

## What it does

You can send up to 50,000 lira a day and 300,000 a month. Before you pay, Payzo says how much of that is left. If you want to send more, Payzo says no before you type your PIN, and tells you what is still possible.

Why does an app tell you what to do with your own money? Because it may not be you. A thief may have your phone and your PIN, or somebody on the telephone may have talked you into it. A limit doesn't stop them, but it makes the damage smaller, and it gives you time to notice.

## Where things are

| Place | What is in it |
| --- | --- |
| `src/Payzo.Server/Modules/Payments/Limits/SendingLimits.cs` | Adds up what you have sent, and says what is left. |
| `src/Payzo.Server/Modules/Payments/Limits/GetSendingLimit.cs` | The address where the app asks: `GET /sending-limit`. |
| `src/Payzo.Server/Modules/Payments/PaymentsSettings.cs` | The numbers. They are settings, so nobody has to change the program for another limit. |
| `docs/adr/0005-payments-and-ledger.md` | The rules: "How much somebody can send". |

## Ideas worth knowing

**Look early, and look again.** Payzo checks the limit twice. The first time is when you prepare the payment, only to be kind: nobody should type a PIN in vain. But between preparing and approving, something can change. You may have two windows open, with 30,000 lira in each. Both are fine when you look at them, and together they are too much. So the check that counts is the second one, at the moment when the payment is saved.

**Fifty at the same moment.** Now imagine that somebody writes a program that approves fifty payments at once. Each of them asks "how much is left?", all hear "50,000", and all go through. This is a **race**, and computers lose it all the time: between looking and writing, somebody else has written. The answer is a door with one key. Whoever wants to pay from your account takes the key, looks, writes, and gives the key back. The next one looks only after that, and sees what the one before has written. We run two copies of the server, so the key can't hang in one of them. It hangs in the database, which both share. PostgreSQL calls it an **advisory lock**. Other people have other keys, so nobody waits for you.

**What counts?** A payment that arrived counts, of course. One that was refused doesn't, because the money never left. But what about one where the bank hasn't answered yet? It counts, because the money may have left. If the bank refuses it an hour later, you get your room back. When we don't know, we take the side that can't go wrong: a limit that says "wait" by mistake is annoying, and one that lets too much through is useless.

**Which day is it?** You pay at 23:59, and the bank moves the money at 00:01. Today or yesterday? For Payzo it is the day on which you said yes. That is the only moment that you know and that never changes. And if the bank refuses it after midnight, yesterday is over. Only the month still has something to give back.

**Midnight belongs to a place.** Computers all over the world count time in the same way, called **UTC**. When it is midnight in Damascus, it is nine in the evening there. A program that asks "is it a new day?" without saying where gives you a new limit at three in the morning.

"Then add three hours!" That is right today. In January 2022 it was two. Later that year Syria stopped changing its clocks, and a government can change its mind again. So never write such a number into a program. There is a public list of all these rules for the whole world, the **time zone database**, and people keep it up to date. We say "Asia/Damascus" and let the list do the rest.

**It works on my computer.** We nearly fell into a trap here. .NET can read that list, but it doesn't bring one along: it uses the one of the computer. Our computers have one, and so do those where our tests run. The small box in which Payzo runs in the end, its **container image**, has none, because it was made as small as possible. All tests of the server would have been green, and the first payment on the real one would have failed. We looked into the box before we wrote the code. PostgreSQL has the list, so it does the counting now. A test tells you what happens where the test runs, and nothing about other places.

**A month is not thirty days.** "One month after the 28th of February at nine in the evening" is the 28th of March, says the computer. But if that moment is midnight in Damascus, the 1st of March, then the next month begins on the 1st of April, which is the 31st of March in UTC. You get the right answer only if you count in Damascus and not in UTC.

**Less for strangers.** Soon you can pay a bank account by typing its number. Not every bank tells us whose account it is. If you mistype a digit there, no name warns you. So only 5,000 of your 50,000 lira a day can go to such accounts. We count all of them together. If the rule were "at most 5,000 in one payment", ten payments would walk around it.

**Your bank has a limit too.** We don't know how high it is, so we can't warn you. If your bank refuses, Payzo says that it was your bank, because then you have to ask them and not us.

**One person, two accounts.** Somebody with two phone numbers and accounts at two banks can have two Payzo accounts, and so twice the limit. Can we stop that? Only if we asked everybody for their national number. We don't want to collect that. So we wrote the gap down in the threat model instead of keeping quiet about it. It works the other way round too: a couple who share one phone number share one limit.

## How we know it works

- **Fifty at once.** A test prepares fifty payments of a little more than 3,000 lira, and approves them all in the same moment, half of them at each of two servers. Exactly sixteen fit. It must always be sixteen, whichever they are.
- **A clock that we can turn.** The tests move the server's clock to the last millisecond of a month, and then to the first one of the next. They also try midnight in UTC, where nothing may happen.
- **The past.** One test asks when a day ended in January 2022, when Damascus was only two hours ahead. Whoever writes "+3" into the program fails it.
- **Mistakes on purpose.** We put mistakes into our own code, such as looking before taking the key, or counting refused payments, and checked that a test notices each one.

## Try it yourself

- Ask what is left: sign in, and open <http://localhost:8080/api/v1/sending-limit> in the same browser. Send something, and open it again. Why does it say 5000000, and not 50000?
- Look for the list in the two boxes: `docker compose exec postgres ls /usr/share/zoneinfo/Asia/Damascus` finds it. The box of the server doesn't even have `ls`. Why is that good?
- Ask PostgreSQL about the past: `docker compose exec postgres psql -U postgres -c "select timestamptz '2022-01-15 00:00 Asia/Damascus' at time zone 'utc', timestamptz '2027-01-15 00:00 Asia/Damascus' at time zone 'utc'"`. Why are the two hours different?
- Change the limit: add `Payments__MostSentADay: "10000000"` to the settings of the server in `compose.yaml`, and start it again. How many lira is that? Look into the log, it says so: `docker compose logs server-1 | grep "lira a day"`. Then try one more zero. Why doesn't the server start any more, and why is that better than starting?
- Think about it: at 23:59 somebody sends 50,000, and at 00:00 another 50,000. Is that a mistake? What would you have to give up to stop it?
