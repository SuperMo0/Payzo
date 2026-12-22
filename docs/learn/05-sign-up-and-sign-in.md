# 5. Sign up and sign in

Ticket [#29](https://github.com/SuperMo0/Payzo/issues/29)

## What it does

You type your Syrian phone number and get a code of six digits. If you are new, you say that you are 18 or older and choose a PIN of six digits. If you have an account, you type your PIN. After that you stay signed in, until you sign out in **Me**.

No message is sent yet. The codes wait in an inbox for developers, at <http://localhost:8080/api/v1/developer/inbox>. Telegram comes with the next ticket.

## Where things are

| Place | What is in it |
| --- | --- |
| `src/Payzo.Server/Modules/Accounts` | The server's side: codes, PINs, customers and sessions. |
| `src/Payzo.Server/Security` | Encryption and the secret keys, for every module. |
| `src/Payzo.Server/Database` | What makes the database keep customers apart. |
| `web/apps/payzo/src/features/sign-in` | The screens. |
| `docs/adr` | Why the hard-to-change parts are the way they are. |

## Ideas worth knowing

**Two proofs.** The code proves that you hold the phone. The PIN proves that you are you, and not somebody who found it. A thief needs both.

**A screen that doesn't gossip.** If the app said "this number has no account", anybody could type in numbers and learn who uses Payzo. So it always says the same: "we'll send a code". Even the time must not differ, because a server that answers known numbers a little slower gives the secret away too. The simplest way to be sure is not to look: until somebody types the right code, the server doesn't check whether there is an account.

**Six digits are few.** There are only a million codes and PINs, and a computer tries them all in a moment. What protects them is not the number of digits but the number of tries. A code allows five and lasts five minutes. After five wrong PINs you wait 15 minutes, then 30, then an hour. And tries at the same moment must not slip through. Otherwise a hundred guesses sent together would all be checked before the first one is counted. So the server counts the try of a code *before* it checks it, and tries of a PIN wait in line for each other.

**A slow visitor must not block the door.** Checking a PIN is hard work on purpose, so only a few are checked at once and the others wait. Our first version gave out a place as soon as a request began to arrive. Eight requests that arrived one letter at a time could then keep all the places, and nobody else could sign in. Now you get a place only when your request is complete and there really is a PIN to check, and each number gets ten a minute.

**Hashing** is a one-way street: from a PIN you can make its hash, but not the PIN from the hash. We store only the hash. For PINs we use a slow one, Argon2id, and mix something random into each, so two people with the same PIN have different hashes. But a thief with a copy of the database could still try all million PINs at home. So the hash is also encrypted, and what opens it is not in the database.

**Encrypting** is a two-way street, for those with the key. Names and phone numbers are encrypted before they reach the database. Each value is also tied to its place: if somebody copies the encrypted number of one customer into the row of another, it can't be opened there. A part of .NET called Data Protection does this. A key is meant for 90 days. The next release after that makes a new one, and the old ones stay, so older values stay readable. Its keys are in the database, but in a box that only the server can open, with a certificate.

**Locked is not the same as genuine.** Anybody can put a letter into a locked letterbox. In the same way, anybody who could write to our database could add a key of their own, locked just like ours, and Data Protection would use it. So the server puts a seal on each key it makes, and ignores a key without one. The entry for your session works the same way: who you are is also written there in a form that only the server could have made. If somebody changes the name beside it, the two don't match, and the session counts for nothing.

**Finding what you can't read.** Encrypting the same number twice gives two different results, so the database can't search for it. Beside it we keep a kind of fingerprint of the number, made with a secret key. The same number always gives the same fingerprint. Without the key it says nothing.

**The database is the last guard.** Sooner or later somebody forgets to write "only the rows of this customer" in a query. With **row-level security** that is no disaster. Each piece of work first tells PostgreSQL which customer it is for, and PostgreSQL hides everybody else's rows, whatever the query asks. If nobody said which customer, there are no rows at all.

**Staying signed in.** Asking for the PIN at every tap would be tiresome, so your phone gets something to show instead, like a cloakroom ticket. The ticket is only a long random number, and the coat, meaning who you are and since when, stays with us. That is a **session**. The number sits in a cookie that no script can read, and we keep only its hash, so not even our own database could be used to make a ticket.

**Opening without internet.** Only the server knows whether you are signed in. What should the app do when it can't ask? "You are signed out" may be untrue. So the phone keeps one word: somebody is signed in here. It doesn't say who. With it, the app opens at once and asks the server in the background. Nothing about you can show by mistake, because all of it comes from the server, which looks at your ticket every time.

**What nobody needs yet can wait.** A visitor's first download was 192 kB, too much for a cheap phone on slow internet. Now the steps of the sign-in load only for somebody who signs in, and the screens of the app only for somebody who is signed in. The part that records problems comes after the first screen, or with the first problem. That made it 155 kB.

**Signing out means throwing the coat out.** The server looks for your session on every single request. When you sign out it is deleted, and every copy of the ticket is worthless from that moment. Without a use, a session ends after 30 days, and in any case after 90.

**A simpler way is often a safer one.** Our first version had two tokens: one for five minutes, and one that changed each time it was used, so that a copy would give itself away. That needed careful rules for bad connections, for two tabs at once and for phones that share cookies, and the reviewers found holes in them. The people who write the internet's standards say that an app which talks only to its own server doesn't need tokens at all. So we threw them out. What we lost: nobody notices when a cookie is copied. That is why every payment will ask for the PIN or your face again.

**Not building it yourself.** Accounts, PINs, wrong tries and the cookie come from ASP.NET Core Identity, which thousands of apps use and many people have attacked. We wrote only what it doesn't have, such as a pause that gets longer each time.

**Adding Payzo to an iPhone's home screen.** The iPhone gives the new app a copy of Safari's cookies. If the app used that copy, signing out of one would sign out the other, without a word. So the new app doesn't touch it: the first time you open it, you sign in once more, and from then on it counts as a phone of its own. We could only imitate this in our tests. So it needs a try on a real iPhone: sign in with Safari, add Payzo to the home screen, sign in there, sign out there, and see that Safari is still signed in.

**Requests from strangers.** A browser adds cookies by itself, also when another website sends the request. That site could try to sign you out, for example. So our cookies stay home when another site asks. The server also checks where each request comes from, before it reads anything else.

## How we know it works

- The tests run the real server with a real database, and do what an attacker would: many guesses at the same moment, a code used twice, a stolen cookie, a request from another site, a changed row in the database.
- One test calls everything that can be read and compares the whole database before and after: looking must not change anything.
- One test asks the database for everything, with no filter, 400 times and for eight customers at once, over only four connections. Each time it gets one customer's rows.
- Another looks at every table. It fails if somebody adds one and forgets to protect it.
- A test signs somebody up in the browser and then searches the console, the addresses, the logs and the traces for the number, the code, the PIN and the cookies.
- We broke the first version on purpose, in 34 places of the server and 30 of the app, and ran the tests. Five mistakes got through, and most of them made a test stricter. In one, the database library quietly cleaned up after us, so the test couldn't see that our own part was broken. Now it switches that help off.

## Try it yourself

- Sign up at <http://localhost:8080> with `0944 123 456`. Then look at what was stored: `docker compose exec postgres psql -U postgres payzo -c 'select phone, phone_lookup from accounts.customers'`. Can you find your number?
- Run it again with `-U payzo_owner`, who owns the table. Where did the rows go? The answer is in `docs/adr/0001-row-level-security.md`.
- Choose 123456 as your PIN, then 147258. What do the two have in common? Look at a phone's keypad.
- Look at your session: `docker compose exec postgres psql -U postgres payzo -c 'select * from accounts.sessions'`. Delete the row, and tap something in the app. What does it say?
- Open the app in two tabs and sign out in one. What does the other do?
