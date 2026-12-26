# 20. Is there anything new?

Ticket [#39](https://github.com/SuperMo0/Payzo/issues/39), its last part. [Page 18](18-messages-to-your-phone.md) is about the messages that reach a phone while Payzo is closed. This one is about the app while you look at it.

## What it does

You have Payzo open, and Yazan sends you 750 lira.

- If you are on Home, his payment lands in the list, its row lights up for a moment, and your balance changes.
- If you are anywhere else in the app, a small message comes down from the top: "Yazan Khoury, +750, you got it". It stays for six seconds. Tap it, and the page of the payment opens.
- If you are just typing your PIN, nothing happens. The message waits until you have finished.

## Where things are

| Place | What is in it |
| --- | --- |
| `src/Payzo.Server/Modules/Payments/Activity/GetArrivals.cs` | The question that an open app asks. |
| `web/apps/payzo/src/features/notifications/arrivals.ts` | When the app asks, and what is news. |
| `web/apps/payzo/src/features/notifications/tell-arrivals.ts` | When it may say it, and where. |
| `web/packages/ui/src/toast.tsx` | The small message. |
| `web/apps/payzo/src/features/payments/arrived-page.tsx` | The page of money that has arrived. |
| `docs/adr/0011-events-and-messages.md` | Why it is like this, and what it costs. |

## Ideas worth knowing

**Who speaks first?** On the web, the browser asks and the server answers. The server can't just call you. So how does an open page hear that something happened? There are two ways, and everybody who builds an app has to choose.

- **Asking again and again.** "Anything new?" "No." "Anything new?" "No." "Anything new?" "Yes, 750 lira." It is called **polling**. It is simple, and it repairs itself: if one question gets lost, the next one comes. But most questions are for nothing, and you hear the news a few seconds late.
- **Being told.** The page opens a line to the server and leaves it open, like a phone call in which nobody speaks until there is something to say. That is what **server-sent events** and **WebSockets** are. You hear the news at once. But now the server holds a thousand lines, and it has to know which one is yours. We have two copies of the server. If the payment is noticed by one and your line ends at the other, they need a way to tell each other. And a line that is open stays open, also when your app has locked itself. Somebody has to think of ending it.

Which is better? It depends on what being late costs you. A cashier with a queue of people can't wait five seconds each time, so the shops' app may get a line. You at home can. So here the app asks: every 5 seconds on Home and every 15 elsewhere.

**What does a question cost?** Less than you'd think, and one should work it out instead of guessing. One question is about 0.7 kB. That's half a megabyte in an hour, as much as one photo. If a thousand people look at Home at the same moment, that is 200 questions a second. We measured that: our two servers need less than one processor for it. With more than about five thousand we'd look again. The number at which a decision stops being right belongs next to the decision.

**What is "new"?** Suppose the app asks for the last five payments and gets five. Is that news? The first time, no: they may be from last week. So the first answer only says where things stand. From then on, whatever isn't in our heads yet is new. There is a trap in it. Of seven old payments the app sees only the newest five. If one of them drops out, the sixth moves up, and the app has never seen it. "Great news, you got 5,000 lira!" Last Tuesday. So the app also remembers how old the fifth one was, and whatever is older than that is no news.

**What if a question gets lost?** On a slow line that happens all the time, and it says nothing about our server. So the app just asks again a few seconds later. Only after three in a row it slows down to once a minute. If the server itself says "I'm in trouble" or "you ask too often", the app slows down at once: a thousand phones that keep asking are the last thing a server in trouble needs. This is called **backing off**.

**Asking isn't using.** Payzo locks itself after five minutes in which nobody touched it. Now the app itself talks to the server every few seconds. If the server took that for a person, it would never lock again, and a phone forgotten on a table would stay open all day. So the server counts only one kind of request as use: the one that the app sends after a real tap.

**Good news at a bad moment.** You are about to send 25,000 lira to Lama. You check the name, and you type your PIN. A message slides down right over the name, and you tap to get rid of it. What did you just approve? Nothing should cover what somebody is agreeing to. So the message waits for as long as there is a PIN on the screen. But what if you never finish, and lock your phone? Then it would wait for ever. If you have notifications switched on, the app now gives the message back to the phone, and the phone shows it as if the app had never been there. If not, you find the payment in the list.

**Two voices saying the same.** With notifications switched on, your phone would say "You got 750" at the same moment as the app does. So before the phone shows anything, it asks the app: "You're open. Will you say it?" If the app says yes, the phone stays silent. If it says nothing for three seconds, the phone doesn't wait any longer. It is better to hear something twice than never.

**A promise is kept when it is kept.** The first version of this ticked a payment off as soon as Home had asked for its list again. But that list has only the last five payments by when they were made. Money that you sent last week and that comes back today isn't among them. So the app had told the phone "I'll say it", ticked it off, and nobody ever said it. Now Home looks whether there really is a row. If there is none, the small message comes, and only then the promise is over.

**Never do the bank's sums.** You had 48,250, and 750 came. 49,000! The app could write that at once. But perhaps you have just paid at a shop with your card, and really there are 47,100. The app can't know that, only the bank does. So it asks the bank, and shows whatever comes back. If the bank doesn't answer, the old number stays, and the word "now" beside it goes away.

**Words that are always true.** When money on its way to somebody went back, the app used to say "It didn't reach you. Nothing was added to your account." It sounds right. But sometimes money is in an account for a moment and leaves again before anybody asks. Then both sentences are false. Now it says "It went back to the sender", and that is true in every case.

## How we know it works

- **The clock of the app belongs to the test.** Nobody wants to wait five minutes to see whether the app locks. So a test moves the app's clock, lets it ask nineteen times, and looks that it locks at the same moment as before.
- **Seven old payments.** One test does exactly what the trap above needs: two of the five drop out, and two older ones move up. Nothing may be said.
- **Forty thousand payments.** Another one fills a table and asks PostgreSQL how it would find the last five. It has to say: in the index, and I look at nothing else.
- **An answer that comes too late.** The app asks the bank twice, and the test lets the first answer arrive last. The newer number has to stay.
- **A bank that says nothing, and one that says less.** The number must stay in the first case, and in the second it must just be there, without counting up.
- **What no test here can show:** whether a real phone in a real pocket behaves like this. The browser is real, but the notification from Google is played.

## Try it

1. Start Payzo, and open it in two windows, one of them private. Sign up in both with two numbers, and link a test account in each.
2. Stay on Home in the first window, and send something from the second one. Count the seconds.
3. Go to Me in the first window, and send again. Tap the message.
4. Now open "Change PIN" in the first window, and send once more. Wait. Then go back.
5. Open the tools of your browser (F12), choose **Network**, and watch `arrivals` come by. Go from Home to Me and see how it gets slower. Then look at another tab of the browser for a while, and come back: it hasn't asked meanwhile.
