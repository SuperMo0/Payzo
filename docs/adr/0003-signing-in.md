# Customers stay signed in with a cookie, and the server keeps the session

**ASP.NET Core Identity** keeps the accounts, checks PINs, counts wrong ones and signs people in with its cookie. The session is a row in PostgreSQL (`SessionStore`). The browser holds only a random key, and the row only the hash of it. Who is signed in, and since when, stands in the row as an encrypted ticket that fits only this row and this key. So nobody can take over a session by changing the database (ADR 0002 says what they can still do).

- **Every request asks the database** whether the session still counts, so signing out works at once on every copy of the server.
- **A session ends** after 30 days without use, counted to the hour, and after 90 days at most. Both are settings.
- **Signing in always makes a new key**, so one from before is worth nothing. #43 does the same after a new PIN or a recovery.
- **The cookie** has the settings of RFC 10017 (6.1.3.2): `__Host-Http-`, `Secure`, `HttpOnly`, `SameSite=Strict` and `Path=/`.
- **The phone remembers that somebody is signed in,** when they last used the app and whether Face ID is on, and not who they are. So the app opens at once, or its lock screen does, also without internet, and asks the server in the background. Nothing personal can show too early, because every such answer needs the session. Without that memory, for example after Safari cleared it, the app says that it can't reach Payzo, and never that somebody is signed out.
- **Requests from other sites** are refused before anything reads them, for every endpoint. .NET's `ICsrfProtection` decides (6.1.3.3). It lets `GET` pass, so a `GET` changes nothing but the time when a session was last used.

## The lock

**The server locks a phone that nobody used for five minutes.** From then on every endpoint for signed-in people answers `403` with the problem `locked`, on every copy of the server, until the PIN or a passkey unlocks it. This is part of the default authorization policy, so it holds for every module, also for endpoints that don't exist yet. Only what is marked `WorksWhileLocked` still answers: unlocking and signing out.

**Only a tap, a key or the mouse wheel is use.** The app reports it with `POST /session/activity`, at most every half minute, and no other request counts. So what the app asks by itself, such as after a lost connection or while it waits for a payment, never keeps it open. And a `GET` still changes nothing. The app can lock up to half a minute early because of this, and never late.

**When a phone was last used** stands in the session's row, encrypted for this row and this key, like the ticket. Whatever the server can't read counts as "long ago". So nobody can open a phone by changing the database. Phones that were signed in before this existed ask for the PIN once.

**The app takes away what is on the screen,** because only it can. It has the same five minutes, removes the screen, and forgets every answer of the server. The address stays, so the person comes back to the same place. What was half typed is gone: keeping it would mean keeping personal data where somebody else could find it. A screen whose work must survive keeps it on the server, as a payment intent does.

**Without internet nobody can unlock,** because only the server can check a PIN. The lock screen says so.

## Face ID and fingerprints

These are **passkeys, with ASP.NET Core Identity** writing the challenges and checking the signatures. In the browser, `@simplewebauthn/browser` talks to the phone. Newer browsers can read the server's answer by themselves (`parseRequestOptionsFromJSON`), but iPhones only since iOS 18.4 and Chrome since version 129, and many people have older phones.

- **Each challenge is kept in Redis,** for one session and one purpose, for five minutes, and is deleted before anybody looks at the signature. Identity's `SignInManager` would keep it in a cookie and delete that afterwards. Whoever copied the cookie could then use the same challenge twice, and a passkey that several phones share has no counter that would show it.
- **A passkey's row is encrypted** for this row and this customer. Identity's own store writes plain text and believes any row. Ours (`CustomerStore`) passes over what it can't read, so a row that somebody planted, copied or changed counts for nothing.
- **Face ID is on or off for each phone.** The session says which passkey it uses, so the lock screen offers it only where it works. A passkey is deleted when the last phone that used it turns it off or signs out.
- **Phones can share a passkey,** for example an iPhone and an iPad, or Safari and the app on one iPhone. The browser then refuses to make a second one, because that would replace the first. So Payzo takes the one that is there.
- **The page that asks is checked against `Passkeys:Domain`.** By default Identity compares it with a header of the same request, and a false page in between could set both. **The domain can't change once the first customer has turned Face ID on:** a passkey belongs to its domain for good.

## A fresh approval

Changing the PIN, and turning Face ID on or off, need the PIN or a passkey once more. These take several steps, so the approval is kept in Redis for five minutes. It counts once, for one thing and one phone, and only until the PIN changes. Whoever has just signed up gets one for turning Face ID on, because they typed their PIN twice a moment before.

**Only the app that asked can use it.** The answer has a random secret, which the next request sends back in the header `Payzo-Approval`. The session alone wouldn't do: a thief with a copy of the cookie is on the same one, and would only have to wait until the owner approves something.

**Nothing else can be approved in advance,** above all no payment. There the proof comes with the request that pays, and what is approved, with its id, is in the challenge that the phone signs.

**After a new PIN the other phones stay signed in,** and their Face ID still works. The app says so. #43 lets people sign them out. What anybody approved with the old PIN is over at once.

Wrong PINs count together, whether they were typed for signing in, unlocking or approving, on any phone. Face ID still works meanwhile, and somebody who has it can approve a new PIN with it, which also ends the wait. ASVS 6.2.3 wants the old PIN for that. But the spec counts Face ID as an approval everywhere, and it is the only way back for somebody who forgot their PIN until #43 brings another.

**A forgotten PIN (#43)** needs a phone code and a new approval at the bank. A code alone is enough only for somebody who has **never** linked a bank. Whoever has removed all their accounts isn't one of them: they still have a name and payments here, and the SIM card would open both. `bank_customers` keeps who they are at each bank, also after a removal, so that their bank can still say that it is them. With several banks, it has to be the one of the account that receives money. Otherwise the bank of somebody who shares the phone number could reset the PIN (BANK-2).

## Five wrong PINs, and who can use them against the owner

**The fifth wrong PIN in a row locks payments until there is a new PIN.** It doesn't matter where the five were typed. A pause alone wouldn't do: whoever waits long enough could go on guessing. While payments are locked, a payment doesn't look at the PIN at all.

By itself, this would be a weapon: whoever holds a phone of the owner, its SIM card or a copy of its cookie can type five wrong PINs, and again after each new PIN. So wrong PINs are also counted for the **place** where they were typed. A place is a phone that is signed in, or signing in itself. These are all the rules:

1. **The fifth in a row, wherever they were typed,** locks payments, and pauses the PIN everywhere for 15 minutes.
2. **One place has used up its tries with that:** the one where most were typed. If two have the same, it is signing in.
3. **A place has also used them up** after five in a row there, or a phone after twenty in two weeks.
4. **After that, a wrong one pauses only the place where it was typed,** twice as long each time, up to a day, and locks nothing. This holds everywhere while payments are locked, and for good in a place that has used up its tries, also after the right PIN or a new one.
5. **The right PIN gives all tries back, but not to a phone that has used them up.** There it only unlocks, and approves nothing else until the phone has signed in again with a code. Face ID approves everything there, payments too.

So a stolen phone, its SIM card and a copy of a cookie can each lock the payments once. With a copied cookie, the owner signs out, which makes the copy worthless, and in again. With Face ID they can pay before that.

**Why each of them is there:**

- **Rule 2:** the five can be spread, four from a copied cookie and the fifth from another phone, or from the owner, who has mistyped once. Whoever typed the most pays, so a single typo costs the owner nothing. Signing in goes first because it takes nothing from the owner: they can still sign in, and their phones go on.
- **Rule 3:** a thief who stops after four each time, and lets the owner's right PIN bring them back, would never come to five. With this rule they have 19 guesses in two weeks. Where one count ends and the next begins it can be 38 within a day, and in the 90 days that a session lasts at most it is 133. There are almost a million PINs, but that flatters it: people don't choose them at random, and a thief tries the common ones first. A lower number would hit honest people: at ten PINs a day, somebody who gets every seventh wrong comes to twenty.
- **Rule 4:** a thief with the phone types five there. If they could then go on where people sign in, and make every phone wait with each wrong one, the owner's other phone would be paused for most of a day. The wait goes by what was typed in that place, so a typo of the owner costs half an hour, however much a thief has typed elsewhere.
- **Rule 5:** with a copied cookie, the wrong ones are the thief's and the right ones the owner's. And everything but unlocking leads to money: a new passkey pays, and so does a new PIN. A new kind of approval is refused there by itself, unless its code says otherwise. But whoever has only the cookie doesn't have the passkey. So Face ID still approves there, and the owner goes on paying without signing in again. Only on a phone without Face ID, nobody can prepare a payment any more (`WhyNoPaymentAsync`, and `paymentLock` for the app). While payments are locked for the whole person, Face ID pays nothing either, until there is a new PIN. Face ID can approve that one. Whoever signs in has just shown that they hold the number, so there the right PIN always gives the tries back.

**How many guesses that leaves.** Somebody holds a phone, the SIM card and a copy of another phone's cookie, all at once, and the right PIN is never typed meanwhile. We tried every order in which they could type:

| Within | Guesses now | Before rule 4 held for every place |
|---|---|---|
| The first day | 25 | 26 |
| Two days | 28 | 29 |
| Three days | 31 | 36 |

One of the three alone has 11 on the first day. After that it is about one a day in each place, because each has to wait a day by then. If the owner types the right PIN on the phone with the copied cookie, that gives tries back there, up to the twenty of rule 3. Then that place has 30 on the first day, now as before. For all three together we only estimate it: about 50. So a pause of its own for each place doesn't make guessing easier than it was.

**What can still hit the wrong place.** Each of these needs mistakes of the owner too. So we accept them, instead of adding a rule:

- **Old typos count for rule 2.** They stay with a phone until the right PIN is typed there. If the owner mistyped four times on one phone and went on with another one, and a thief then types three in one place and two in another, the owner's phone has the most. It has to sign in again for a lock that it had no part in, and the thief can lock payments once more with the places that didn't pay.
- **A phone that is used up without a lock pays for nothing after that.** If a thief's fourth in a row is also the twentieth in two weeks, the owner's next typo on another phone is the fifth in a row. It locks payments, and the owner's phone pays. That happens once: from then on, what the thief types there counts nowhere else.

**What stays for the owner of a stolen phone or SIM card:**

- After each of these times they need a new PIN. Until #43 brings another way, only somebody who knows the old one or has Face ID can choose it.
- While somebody else gets the codes, they can keep signing in paused, up to a day each time. A phone that is signed in still works, and a new PIN ends the wait. Without such a phone, the owner has to get the number back from the phone company first.
- **Whoever gets the codes can also go on guessing,** about once a day, without locking payments. A right guess opens a session that can pay. In a year that is about 370 tries, and more of them hit than "out of almost a million PINs" sounds like (see rule 3). The owner notices it, because signing in is paused, and #43 tells them about each new phone.

## Why not OAuth

The first plan named OpenIddict. But our app talks only to our own server, on one address, and for that RFC 10017 (7.1) says: "Too often, simple applications are made needlessly complex by using OAuth to replace the concept of session management." It also advises against tokens in the browser for sensitive apps (6.3.4.3), because a script that gets into the page could take them along. It can't take this cookie, only use the app while the page is open.

OAuth stays the way to talk to banks and to Keycloak.

## What we lose

**Nobody notices a copied cookie.** A token that changes at each use gives a thief away sooner or later. Here, the thief stays in until the session ends. If they use up the PINs of the phone, its owner has to sign in again, and the copy is worthless. But an owner with Face ID goes on paying, and hears of it only when they type their PIN. #43 tells them in Me. What limits the harm: no script can read the cookie, every payment needs its own approval, the server locks the app after five minutes without use, and #43 shows a person their phones and signs one out.

**The server can't see a finger.** It believes the app when it says that somebody uses it. So a changed app, or a thief with a copied cookie, can keep an app open that is open already, by reporting use again and again while nobody is there. They see what the owner sees, and nobody notices. They can use up a challenge, so that the owner has to tap Unlock again. And like anybody who picks up a locked phone, they can type wrong PINs: five of them pause the PIN everywhere for 15 minutes, also for signing in, and lock payments, once (see above). After that they keep only this phone waiting. Face ID still works then. It ends when the owner signs that phone out (#43).

They can't open a locked phone, can't use an approval that the owner gives, and can't change the PIN, turn on their own Face ID or pay without one of their own.

## What stays ours, and why

- **The steps for phone, code and age.** Identity needs an account before it can send a code, and its codes allow any number of tries. Ours belong to one browser, work once and allow five.
- **The pause that doubles after each wrong PIN.** Identity's is always the same, and it loses count of guesses that arrive together. So the row is locked while a PIN is checked.
- **Argon2id for PINs**, inside Identity's `IPasswordHasher`, with 64 MiB and 3 passes: the second choice of RFC 9106, but in one lane, because libsodium has no more. .NET 11 has no Argon2, and graphics cards guess faster against Identity's PBKDF2.
- **Which PINs are too easy:** patterns such as 123456, a part of the person's own number, and some shapes on a keypad. We know of no standard list for six digits.
- **How many codes a number gets:** plain counters in Redis for each hour and each day of the clock (ADR 0009). .NET's own limiter counts in one copy's memory. `RedisRateLimiting`, which brings it to Redis, can't give a try back, and a code that couldn't be sent must not count.
- **How many PINs a number gets:** ten a minute, with the same counter, because the right PIN gives all tries back and could be typed without end. A PIN is hashed only when a processor is free for it. That is .NET's `ConcurrencyLimiter`, but not through ASP.NET Core's rate limiting: that one gives out the places before it has read the request, so a few people who send theirs slowly would stop everybody's sign-in.

## Choices

- **A PIN has six digits,** and NIST wants at least eight characters even beside a second proof (SP 800-63B-4). We accept that, because people type it on a phone many times a day. What makes up for it: it counts only after the code that proves the phone, five wrong ones bring a pause, easy ones are refused, and the slow hash is also encrypted with a key outside the database, which NIST calls "keyed hashing or encryption".
- **Five wrong PINs pause the PIN everywhere** for 15 minutes, and payments stay locked until there is a new one. Each further one pauses only the place where it was typed, twice as long each time, up to a day (see above).
- **30 and 90 days** are longer than NIST advises. Few people would type a code every day, and the lock and the approval of each payment protect what matters.
- **Unlocking keeps the session's key,** although ASVS 7.2.4 wants a new one whenever somebody proves who they are. If the answer with the new key got lost on a weak connection, the phone would be signed out, and its owner would need a code to get back in.
- **Signing in again keeps the old session**, although ASVS 7.2.4 wants it ended. An app on an iPhone's home screen starts with a copy of Safari's cookies and signs in for itself. To the server that looks like signing in again, and ending the old session would sign Safari out.
