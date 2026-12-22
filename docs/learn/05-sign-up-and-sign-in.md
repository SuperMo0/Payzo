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

**Six digits are few.** There are only a million codes and PINs, and a computer tries them all in a moment. What protects them is not the number of digits but the number of tries. A code allows five and lasts five minutes. After five wrong PINs you wait 15 minutes, then 30, then an hour. The server counts a try *before* it checks it. Otherwise a hundred guesses sent at the same moment would all be checked before the first one is counted.

**Hashing** is a one-way street: from a PIN you can make its hash, but not the PIN from the hash. We store only the hash. For PINs we use a slow one, Argon2id, and mix something random into each, so two people with the same PIN have different hashes. But a thief with a copy of the database could still try all million PINs at home. So the hash is also encrypted, with a key that is not in the database.

**Encrypting** is a two-way street, for those with the key. Names and phone numbers are encrypted before they reach the database. Each value is also tied to its place: if somebody copies the encrypted number of one customer into the row of another, it can't be opened there.

**Finding what you can't read.** Encrypting the same number twice gives two different results, so the database can't search for it. Beside it we keep a kind of fingerprint of the number, made with another secret key. The same number always gives the same fingerprint. Without the key it says nothing.

**The database is the last guard.** Sooner or later somebody forgets to write "only the rows of this customer" in a query. With **row-level security** that is no disaster. Each piece of work first tells PostgreSQL which customer it is for, and PostgreSQL hides everybody else's rows, whatever the query asks. If nobody said which customer, there are no rows at all.

**Two tokens.** Asking for the PIN at every tap would be tiresome, so your phone gets something to show instead, like a wristband at a festival.

- The **access token** opens the doors for five minutes. It lives only in the app's memory and is gone when the app closes.
- The **longer-lived token** gets you the next access token. It is in a cookie that no script can read, and changes every time it is used. If an old one turns up again, somebody has copied it, so that phone is signed out.

**Being strict without being unfair.** Imagine you are on a weak connection. Your phone asks for a new token, the server sends one, and it never arrives. Your phone tries again with the old one, and looks just like a thief. So a token only counts as old once a newer one was *used*, because then we know that it arrived.

**Adding Payzo to an iPhone's home screen.** The iPhone gives the new app a copy of Safari's cookies. Two apps with the same token would again look like a phone and a thief, and both would be signed out. So the new app doesn't touch the copy: the first time you open it, you sign in once more, and Safari stays signed in. We could only imitate this in our tests. So it needs a try on a real iPhone: sign in with Safari, add Payzo to the home screen, sign in there, use both for some minutes, and see that neither is signed out.

**Requests from strangers.** A browser adds cookies by itself, also when another website sends the request. That site could try to sign you out, for example. So our cookies stay home when another site asks, and the server also checks where each request comes from.

## How we know it works

- The tests run the real server with a real database, and do what an attacker would: many guesses at the same moment, a code used twice, a stolen token, a request from another site.
- One test asks the database for everything, with no filter, 400 times and for eight customers at once, over only four connections. Each time it gets one customer's rows.
- Another looks at every table. It fails if somebody adds one and forgets to protect it.
- A test signs somebody up in the browser and then searches the console, the addresses, the logs and the traces for the number, the code, the PIN and the tokens.
- We broke the server on purpose in 34 ways and the app in 30, and ran the tests. Five mistakes got through. In one, the database library quietly cleaned up after us, so the test couldn't see that our own part was broken. Now it switches that help off. Four tests are stricter since then. The fifth mistake does no harm: the app asks for a new token twice, and the server allows that.

## Try it yourself

- Sign up at <http://localhost:8080> with `0944 123 456`. Then look at what was stored: `docker compose exec postgres psql -U postgres payzo -c 'select phone, phone_lookup from accounts.customers'`. Can you find your number?
- Run it again with `-U payzo_owner`, who owns the table. Where did the rows go? The answer is in `docs/adr/0001-row-level-security.md`.
- Choose 123456 as your PIN, then 147258. What do the two have in common? Look at a phone's keypad.
- Open the app in two tabs and sign out in one. What does the other do?
