# 19. A letter that anybody could have written

Ticket [#39](https://github.com/SuperMo0/Payzo/issues/39), its second part: receipts by email. The screens where you add your address come next.

## What it does

You buy a table for 1,500 lira and want something to keep. You type your email address into Payzo, with your PIN. A minute later an email with six digits is in your mailbox. You type them into the app, and from then on each payment sends you a receipt: how much, to whom, when, and the payment's number.

If you don't want that, you never have to add an address.

## Where things are

| Place | What is in it |
| --- | --- |
| `src/Payzo.Server/Modules/Notifications/Emails` | What counts as an address, who may add one, how many emails go out, and the way to the provider. |
| `src/Payzo.Server/Modules/Notifications/Telling` | `Receipts` and `EmailCodes` decide what goes out. `Messages` sees to it that it goes out once. |
| `src/Payzo.Server/Modules/Notifications/Wording` | Every sentence, in Arabic and in English. |
| `tests/Payzo.Server.Tests/Notifications` | What has to be true. `PretendMailServer` plays the provider there. |
| `docs/adr/0011-events-and-messages.md` | Why it is like this. |

On your own computer no email leaves the house. All of them wait at <http://localhost:8025>.

## Ideas worth knowing

**An email is a page of text.** Really. At the top are a few lines such as `From:`, `To:` and `Subject:`, then comes an empty line, and then what you read. One computer says to the next: "I have something from A for B, here it is", and that one says "thanks". The language they speak is called **SMTP**. You could type it by hand.

**So the name above it proves nothing.** Who fills in the line `From:`? Whoever writes the email. It is like the sender on the back of an envelope: anybody can write "The President" there. That is why Payzo never asks for your PIN in an email, and why the real answer to "did the money arrive?" is in the app. There are ways for a mailbox to check whether an email really comes from our address. They have the names SPF, DKIM and DMARC, and they come when Payzo gets its own address on the internet.

**Why the code?** You type `lama@mail.example` and mean `lana@…`. One wrong letter, and a stranger reads what you pay to whom. So we first send only a code there. If you can tell us the code, you can read that mailbox. If not, nobody ever gets a receipt there, and after a day we forget the address.

**Why the PIN as well?** Imagine that you leave your phone on the table, open, and somebody has one minute. They type *their own* address. The code goes to *their* mailbox, so they know it. From then on they get a copy of all your receipts, for years, and you notice nothing. The code can't help here, because it only shows that somebody reads the mailbox. The PIN shows that it is you. Two questions, two proofs.

**A door that you build for one person is open to all.** "Type an address and we write to it" sounds harmless. But a person who is angry at somebody can type *their* address, again and again, and Payzo fills that mailbox. So there are limits: three codes a day for an address, whoever asks and however they write it, and five for a person. And what we write there doesn't have a single word from whoever typed it. Otherwise it would be a way to send insults under our name.

**A line break can be a weapon.** Remember that an email is only lines of text. Suppose somebody types this as their address:

```text
me@mail.example
Bcc: everybody@mail.example
```

If a program just copies that behind `To:`, there is suddenly a second line, and the email goes to somebody else too. This is called **header injection**. It is the same trick as SQL injection: somebody types text, and the program takes a part of it for an order. The cure is the same too. Don't put such texts together by hand. Let a library read the address, which knows the rules, and take only what is exactly one.

**Not saying something is also an answer.** Your brother and you share a mailbox, and both of you use Payzo. That works. But we don't tell either of you about the other. That is harder than it sounds. An address gets three codes a day. Suppose the app said for the fourth one "it couldn't be sent". Then somebody could type *your* address, and learn from that sentence that others have asked for it today. So the app says what it always says: "sent". It even makes a code, so that a wrong guess gets the usual answer. Only the email stays at home. And one more thing: sending nothing is quicker than sending something. With a stopwatch you could hear the difference. So for the first ten seconds everybody hears "on its way".

**A promise that costs money.** Whoever sends emails for us gives us 100 a day for free. What happens with number 101? We could keep it for tomorrow. But then tomorrow begins with the leftovers of today, and the day after with even more, and in the end each receipt comes a week late. So we throw it away, and say so to whoever looks after Payzo. You still have the payment in the app. And the last 20 of the 100 are only for codes, and nobody gets more than 30 receipts in a day. Otherwise one busy shop would take them all.

**"No" isn't always about you.** Sometimes the provider says "no such mailbox". Then we stop writing there, and the app tells you. But it can also say no because *our* bill isn't paid, and then it says no to everybody. If we believed that, everybody's address would be marked as broken overnight. So we read exactly what the no is about. There is a list of numbers for that: 5.1.1 means that there is no such mailbox, and 5.7.1 that we may not send.

## How we know it works

- **A provider that behaves badly.** The one in the tests can say no at each step, fall silent in the middle, or begin a sentence and never end it. When we tried that last one with the library alone, it kept 500 MB of the sentence within three seconds. Now we stop listening after 64 KB.
- **Silence holds up nobody.** In one test the provider says nothing at all, while fourteen payments arrive. The phone still gets all fourteen notifications at once. Later the provider wakes up, and all fourteen receipts come, each once.
- **An answer that gets lost.** The provider takes the email, and the line breaks before it says "thanks". We can't know that, so we send it again. Both have the same name (`Message-ID`), and many mailboxes then show only one. After three times we stop. Otherwise a provider that swallows its answers would send you the same receipt thirty times a day.
- **A name with a trap in it.** One test pays from somebody whom the bank calls `<img src=x …>`. In the email, that stands there as text, and nothing happens.
- **A thief in the database.** One test reads every table, everything in Redis, every log line and every trace, and looks for the address. It is nowhere.

## Try it

1. Start Payzo and open <http://localhost:8025> in a second window.
2. The screen for your address comes later. Until then, look at the second test in `web/e2e/tests/notifications.spec.ts`: it does what the screen will do. Run it with `pnpm test:browser notifications` in `web/`.
3. Open the email with the receipt in the inbox, and click on **Source**. There it is, a page of text. Look for `Auto-Submitted`: with it we tell other programs that no human wrote this, so that nobody's "I'm on holiday" comes back to us.
4. Look at **Text** beside **HTML**. Every email has both, and your program chooses.
