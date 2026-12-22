# Customers stay signed in with a cookie, and the server keeps the session

**ASP.NET Core Identity** keeps the accounts, checks PINs, counts wrong ones and signs people in with its cookie. The session is a row in PostgreSQL (`SessionStore`). The browser holds only a random key, and the row only the hash of it. Who is signed in, and since when, stands in the row as an encrypted ticket that fits only this row and this key. So nobody can take over a session by changing the database (ADR 0002 says what they can still do).

- **Every request asks the database** whether the session still counts, so signing out works at once on every copy of the server.
- **A session ends** after 30 days without use, counted to the hour, and after 90 days at most. Both are settings.
- **Signing in always makes a new key**, so one from before is worth nothing. #43 does the same after a new PIN or a recovery.
- **The cookie** has the settings of RFC 10017 (6.1.3.2): `__Host-Http-`, `Secure`, `HttpOnly`, `SameSite=Strict` and `Path=/`.
- **The phone remembers that somebody is signed in,** in one word and not who. So the app opens at once, also without internet, and asks the server in the background. Nothing personal can show too early, because every such answer needs the session. Without that word, for example after Safari cleared it, the app says that it can't reach Payzo, and never that somebody is signed out.
- **Requests from other sites** are refused before anything reads them, for every endpoint. .NET's `ICsrfProtection` decides (6.1.3.3). It lets `GET` pass, so a `GET` changes nothing but the time when a session was last used.

## Why not OAuth

The first plan named OpenIddict. But our app talks only to our own server, on one address, and for that RFC 10017 (7.1) says: "Too often, simple applications are made needlessly complex by using OAuth to replace the concept of session management." It also advises against tokens in the browser for sensitive apps (6.3.4.3), because a script that gets into the page could take them along. It can't take this cookie, only use the app while the page is open.

OAuth stays the way to talk to banks and to Keycloak.

## What we lose

**Nobody notices a copied cookie.** A token that changes at each use gives a thief away sooner or later. Here, the thief stays in until the session ends. What limits the harm: no script can read the cookie, every payment needs its own approval, #31 locks the app after five minutes on the server, and #43 shows a person their phones and signs one out.

## What stays ours, and why

- **The steps for phone, code and age.** Identity needs an account before it can send a code, and its codes allow any number of tries. Ours belong to one browser, work once and allow five.
- **The pause that doubles after each wrong PIN.** Identity's is always the same, and it loses count of guesses that arrive together. So the row is locked while a PIN is checked.
- **Argon2id for PINs**, inside Identity's `IPasswordHasher`, with 64 MiB and 3 passes: the second choice of RFC 9106, but in one lane, because libsodium has no more. .NET 11 has no Argon2, and graphics cards guess faster against Identity's PBKDF2.
- **Which PINs are too easy:** patterns such as 123456, a part of the person's own number, and some shapes on a keypad. We know of no standard list for six digits.
- **How many codes a number gets:** a plain counter in Redis for each hour of the clock. So up to 10 codes can come close together where two hours meet; #30 adds limits for a day. .NET's own limiter counts in one copy's memory. `RedisRateLimiting`, which brings it to Redis, can't give a try back, and a code that couldn't be sent must not count.
- **How many PINs a number gets:** ten a minute, with the same counter, because the right PIN gives all tries back and could be typed without end. A PIN is hashed only when a processor is free for it. That is .NET's `ConcurrencyLimiter`, but not through ASP.NET Core's rate limiting: that one gives out the places before it has read the request, so a few people who send theirs slowly would stop everybody's sign-in.

## Choices

- **A PIN has six digits,** and NIST wants at least eight characters even beside a second proof (SP 800-63B-4). We accept that, because people type it on a phone many times a day. What makes up for it: it counts only after the code that proves the phone, five wrong ones bring a pause, easy ones are refused, and the slow hash is also encrypted with a key outside the database, which NIST calls "keyed hashing or encryption".
- **Five wrong PINs pause signing in** for 15 minutes, then twice as long each time, up to a day. The spec (`docs/spec.md`, "Wrong PINs") wants five to lock payments: that comes with #31 and #34, and #43 opens it again.
- **30 and 90 days** are longer than NIST advises. Few people would type a code every day, and #31 and the approval of each payment protect what matters.
- **Signing in again keeps the old session**, although ASVS 7.2.4 wants it ended. An app on an iPhone's home screen starts with a copy of Safari's cookies and signs in for itself. To the server that looks like signing in again, and ending the old session would sign Safari out.
