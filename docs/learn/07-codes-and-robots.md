# 7. Real codes, and keeping robots away

Ticket [#30](https://github.com/SuperMo0/Payzo/issues/30)

## What it does

The code for signing up now comes in Telegram. Whoever has no Telegram hears that at once, instead of waiting for a message that never comes. SMS is built too, but switched off. And robots can't use the sign-up to spend Payzo's money.

On your own computer nothing changes: the codes still wait in the inbox at <http://localhost:8080/api/v1/developer/inbox>. No real message was sent while building this. The owner has no account at Telegram Gateway yet, so the first real code comes with [#57](https://github.com/SuperMo0/Payzo/issues/57).

## Where things are

| Place | What is in it |
| --- | --- |
| `src/Payzo.Server/Modules/Accounts/Codes` | Who gets a code, what it costs, and what became of it. |
| `src/Payzo.Server/Modules/Accounts/Codes/Providers` | How we talk to Telegram, and to Infobip for SMS. |
| `src/Payzo.Server/Modules/Accounts/SignIn/BotCheck.cs` | The sum that a phone solves first. |
| `web/apps/payzo/src/features/sign-in/bot-check.ts` | The same, on the phone. |
| `docs/adr/0009-codes-and-abuse.md` | Every limit, and why it is what it is. |

## Ideas worth knowing

**Every code costs a cent.** That sounds like nothing. But a robot that asks for a code every second would cost 864 dollars a day. So there is a limit for the day, like a prepaid card: 20 cents for now, which is about 20 codes. The owner can change it with one line in `.env`. When it is used up, sign-up stops until tomorrow, and an alarm goes off. The limit counts money and not messages, because one SMS costs as much as 35 messages in Telegram.

**Making robots pay.** Before each code, your phone solves a sum. It takes a second or two, while you type your number, so you don't notice. For one person that is nothing. For a robot that wants a thousand codes, it is a thousand sums. This is called **proof of work**. It doesn't prove that you are human. It only makes a flood less cheap.

**A limit is also a weapon.** The simplest protection is "five codes an hour for each number". But then anybody who dislikes you types your number five times, every hour, and you can never sign in. The limit that should protect you locks you out. This happens in many real systems. So with every limit, ask: who else could use it up?

We have two answers. Your phone gets a mark when you sign in, and a phone with a mark has a limit of its own, which strangers can't touch. And if you have a new phone? Then think about where the stranger's five codes went: to *you*. Only you can read them. So you type one of them, that proves that you hold the number, and you get a fresh one. And if your phone was off, and they never arrived? Telegram tells us so after five minutes, and then they don't count.

**Guessing doesn't start again.** A code has six digits and allows five tries. But what if somebody asks for a new code after each five? Then they get five more, and five more. So the wrong tries are counted for the number, over all its codes.

**What a small difference gives away.** Suppose every number gets five codes an hour, and a stranger gets only four for yours. Then they know that you asked for one, so you use Payzo. That is why the server takes your codes out of the count again once you have typed the right one.

**Is this really from Telegram?** Telegram tells us later whether a message arrived, by calling an address of ours. Anybody could call that address and say anything. So Telegram signs each report with a secret that only the two of us know, and writes the time into it. If somebody changes one letter, the signature no longer fits. If somebody recorded a real report and plays it again next week, the time is too old.

**When a neighbour doesn't answer.** Telegram can be slow, or down. If our server waited for it forever, everybody would wait. So it waits two and a half seconds and then says honestly: it didn't work, try again. If that happens again and again, it stops asking for a while. This is called a **circuit breaker**, like the fuse at home.

**Sending twice or not at all?** Sometimes the message leaves, but the answer "I sent it" gets lost. If we asked again, you might get two codes and we might pay twice. Telegram gives each message a number of its own, and a number is good for one message. So we can safely send the same request again: if the first one arrived, Telegram only says "I did that already".

**One address, one city.** You could limit each internet address. But phone companies often put thousands of people behind a single one. If one of them runs a robot, the whole city would be locked out. So that limit is high, starts again every hour, and doesn't count for phones that have signed in before. It isn't perfect: a robot that fills it every hour keeps new phones at the same address out. We know that, and wrote it down.

## How we know it works

- The tests start a pretend Telegram, written after the documentation of the real one. It can be slow, broken or out of money, and it can lose an answer.
- They play the attacker: many numbers from one phone, one number from many phones, guesses spread over several codes, all at the same moment, and changed or repeated solutions of the sum.
- For each limit, one test uses it up as a stranger and then signs in as the owner.

## Try it yourself

- Sign up on your computer, and look at what was written down: `docker compose exec postgres psql -U postgres payzo -c 'select * from accounts.sent_messages'`. How much of your number is left?
- Open the app in five private windows, one after the other, and ask for a code for the same number in each. What does the sixth one say? The way around it is on the same screen.
- Watch the sum: open your browser's developer tools, go to "Network", and type a number. When does `bot-check` appear?
