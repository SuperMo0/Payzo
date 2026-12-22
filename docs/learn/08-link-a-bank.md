# 8. Link a bank account and see your balance

Ticket [#32](https://github.com/SuperMo0/Payzo/issues/32).

## What it does

On Home you tap **Link my bank**, choose a bank and type your PIN. The app takes you to that bank's own page. There you open a test account with one tap, read what Payzo will be able to do, and agree. Then you are back in Payzo, with the name that the bank knows you by and what is in your account.

The eye hides the balance from whoever sits next to you. The other test bank doesn't show balances at all, and the app says so. Without a bank you can look around, and Pay and Scan lead you to linking one.

The two banks are invented, and so are their customers and their money. Every screen says "test money".

## Where things are

| Place | What is in it |
| --- | --- |
| `src/Payzo.Server/Modules/Banks` | Payzo's side: which banks there are, linking, and the linked accounts. |
| `src/BankGateway` | The program that a real bank could run one day. Its README is written for a bank. |
| `src/BankMessages` | What goes between the two: the envelopes, the keys, and ISO's schemas. |
| `src/TestBank` | Two pretend banks: the gateway, with books and a sign-in that are only for trying things out. |
| `deploy/test-bank` | What stands in front of the test bank, and its throwaway certificates. |
| `web/apps/payzo/src/features/banks` | The screens. |
| `docs/adr/0004-bank-connection.md` and `0008-how-a-bank-connects.md` | Why it works this way. |

## Ideas worth knowing

**Never give your key to a stranger.** The simplest way would be to type your bank's password into Payzo. But then Payzo could do everything that you can. So you say yes at the bank, and the bank gives Payzo a key of its own that opens only two doors: see this account, and send payments that you approve. This is called **OAuth**, and it is also behind "Sign in with Google".

**Whispering behind your back, to protect you.** Payzo asks the bank *before* you get there, from server to server. Your browser carries only a random number that says "the request from a moment ago". So your phone number is never in an address, where it would stay in the history of your phone and in logs.

**A coat check with four questions.** You come back from the bank with a code. Anybody could try to send you to that address with a code of their own, so that their bank account hangs on your name. So the server asks: Did this person start this? In this browser? Does the answer come from the bank they chose? And has nobody used it before? Only then does it swap the code for the key.

**A key that fits only one hand.** What if somebody steals that key from our database? First, it is encrypted. Second, the bank gives something for it only to whoever shows Payzo's certificate, which never was in the database. That is **mutual TLS**: usually only the website shows a certificate to you, and here both sides do.

**Whose bank account is it?** Picture a phone that lies open on a table. Somebody could link *their* bank account to *your* Payzo, and the next money for you would be theirs. So linking begins with your PIN or your face, although the bank asks who you are as well. And if you need so long at the bank that Payzo locks itself, it keeps the bank's answer until you have unlocked it.

**Our cookie stays at home.** The cookie that says who you are never travels when another website sends you to us. That is good, but the bank *is* another website. So the bank doesn't send you to our server. It sends you to a page of the app, which is the same for everybody. That page takes the code out of the address and hands it to our server itself, and then the cookie goes along. In our test stack the bank has an address on another site too. With both on `localhost`, the test would have passed and the real thing would have failed.

**Moved is not the same as owned.** Somebody who runs the database could write *your* bank account into *their* row. So each account is encrypted together with the name of its customer. In another row it can't be opened.

**Trust nobody more than you must.** The gateway talks to the outside world, so one day somebody may break into it. What could they do then? Our first idea gave it all accounts of the bank. Now you choose the account on the bank's own page, and the bank's books note a link with a random number. The gateway gets only that number. It can't read another account or pay from it, and the database makes sure of that. The one thing it can learn about any account is whose it is, because whoever pays wants to see the name first.

**One person, one account. Almost.** The bank gives each customer a number that never changes, and Payzo remembers which one is yours. So you can't open a second Payzo account with the same bank. But another bank has numbers of its own, and nobody can tell that both are you. We could ask for your national number, but we would rather not know it.

**A letter in a sealed envelope.** When Payzo asks for your balance, it doesn't just call the bank. It writes a letter in the language that banks use everywhere (**ISO 20022**), puts it into an envelope, and seals that. On the envelope it says from whom, for whom, when, until when it counts, and a number. The bank checks the seal and answers with a sealed letter of its own, which names the number of ours. Why so much for one number? Because payments will travel the same way. Then a seal is what proves, months later, who said what.

**A seal needs no secret in common.** Each side has a key with two halves. The private half makes the seal, and never leaves its owner. The public half only checks it, so anybody may have it, and each side puts its own on a page that the other one reads. When a key is stolen, its owner takes it off that page, and within an hour nobody believes it any more.

**Changing a lock without locking anybody out.** Keys have to be changed now and then. Our first gateway used one key for two things: to seal its letters, and to make the permission that Payzo keeps for a year. So a week after the bank changed it, every link would have ended, and a thief of it could have made permissions. Now each has keys of its own. When you design something with keys, ask early: what stops when I change this one?

**A letter can be a trap.** XML, in which these letters are written, has an old trick: a letter can say "and here, put in the file with all the passwords", and a careless reader does it. Our reader refuses every letter that even tries.

**Cents, not commas.** Banks write `1250.50`. Computers are bad at such numbers: with the usual kind, 8.29 × 100 is 828.9999. So one small function turns the bank's number into 125050 hundredths, exactly, and refuses what doesn't come out even. Everything else in Payzo knows only whole numbers.

**Not knowing is an answer.** When the bank is silent, the app doesn't show the number from a minute ago. You could have spent that money at the bakery since. It says that it doesn't know. And because we keep no balance anywhere, nobody can steal it from us.

## How we know it works

- The tests do what you do: they open the bank's pages, tap the buttons and come back. Then they do what a thief would: use somebody else's code, use it twice, change it, pretend to be another bank, come without the certificate, wait too long.
- One test takes everything that passes through the browser and looks for the code: in every request, in the history, in what the phone keeps, and in the logs of all our programs. Without our protection it finds it: the part that measures how fast pages open writes down the whole address, and the browser tells it to every file of the page.
- For the balance, the tests write the envelopes by hand and get each part of them wrong once: another key, no seal at all, another bank, too old, from the future, an answer to another question.
- One test reads a balance and then looks for that number in every table, in Redis, in everything the server printed and in its traces.
- One test changes every key while an account is linked, and then reads the balance.
- One test signs in to the bank's books as the gateway and tries to get at an account that nobody linked.
- One test moves two accounts between two customers in the database. Neither can be used, and when they are moved back, both work again.

## Try it yourself

- Link an account, then look at it: `docker compose exec postgres psql -U postgres payzo -c 'select * from banks.linked_accounts'`. Can you find the account number?
- Look at the bank's side: `docker compose exec postgres psql -U postgres test_bank_core -c 'select * from core.links'`. Now look as the gateway, with `-U test_bank_gateway` and `core.accounts`. How many accounts does it see?
- Change your number at the bank: `update core.people set phone_number = '+963955000000' where phone_number = '+963944123456'`, with your own number at the end. Then link again. What does Payzo say?
- Start a link in one browser, copy the address of the bank's page into another one, and finish it there. What happens, and why is that good?
- Tap **I agree** ten minutes after the page opened.
- Look at Payzo's public key: <http://localhost:8080/api/v1/bank-keys>. Why is it no problem that you can?
- Stop the bank with `docker compose stop test-bank`, and open Home. Start it again, and tap **Try again**.
