# 6. Lock the app and unlock it with Face ID or your PIN

Ticket [#31](https://github.com/SuperMo0/Payzo/issues/31)

## What it does

When nobody has used Payzo for five minutes, it locks. One tap on **Unlock** asks for Face ID, your fingerprint or your phone's own code, and your PIN always works instead. You can turn Face ID on right after signing up, or later in **Me**, and turn it off there. **Me** also lets you change your PIN.

Before you change any of this, Payzo asks you to show once more that it is you.

## Where things are

| Place | What is in it |
| --- | --- |
| `src/Payzo.Server/Modules/Accounts/Sessions` | The lock: `SessionLock.cs`, `NoteActivity.cs` and `Unlock.cs`. |
| `src/Payzo.Server/Modules/Accounts/Passkeys` | Face ID and fingerprints. |
| `src/Payzo.Server/Modules/Accounts/Approvals` | Showing once more that it is you. Payments will use it too. |
| `web/apps/payzo/src/shared/lock.ts` | Notices when nobody uses the app. |
| `web/apps/payzo/src/features/lock` | The lock screen. |
| `web/apps/payzo/src/shared/proof` | The button for Face ID with the PIN below, wherever it is asked for. |

## Ideas worth knowing

**A lock on the screen is only a curtain.** If the app alone decided that it is locked, somebody could change the app and look behind the curtain. So the server decides. It writes down when you last used the app, and after five minutes it answers every question with "locked", whatever the app looks like. The lock screen is there to be kind: it tells you why, and it takes your number off the screen.

**What does "using the app" mean?** Our first thought was: any request to the server. But an open app also asks by itself, for example when the internet comes back. A phone that lies on a table would never lock. So only a finger, a key or a mouse wheel counts, and the app reports it at most every half minute. The server has to believe this report. It can't see your finger.

**Locked unless somebody says otherwise.** There are two ways to protect a hundred doors: put a lock on each, or lock the corridor in front of them. With the first, somebody forgets one. We locked the corridor. Every new part of Payzo is locked without anybody having to think of it, and a test knocks on every door to be sure.

**Your face never leaves your phone.** Face ID in Payzo is a **passkey**: a pair of keys. The secret one stays in a safe place inside your phone. The other one, which can only check signatures, is with us. To unlock, our server sends a random text, the **challenge**. Your phone looks at your face, and if it is you, it signs the challenge with the secret key. We check the signature. So we learn that your phone recognised you, and nothing about your face. If somebody steals our database, they find nothing that opens anything.

**Why the challenge is new each time.** If it were always the same text, somebody could record your phone's answer once and send it again later. So each challenge works once, for five minutes, on one phone and for one purpose. The server throws it away *before* it looks at the signature. Otherwise ten copies of the same answer, sent at the same moment, could all get in.

**A false page gets nothing.** A passkey belongs to an address, and the browser knows which page you are on. On a page that only looks like Payzo, your phone doesn't even offer it. A PIN has no such protection: you can type it anywhere.

**Somebody who can write into our database** could try to add their own passkey to your account. So each passkey is encrypted, together with whose it is and which row it stands in. Copy it to another row, and it can't be read there. The same goes for the time when you last used your phone: nobody can open a locked phone by writing "just now" beside it.

**Asking twice is not rude.** You put your phone down, unlocked, and somebody else picks it up. They can look around as long as it stays open. But if they could also change your PIN and add their own face, the account would be theirs. So a few things need a **fresh approval**, even while the app is open. It counts for one thing, once, and for five minutes.

**An approval needs an owner.** Our first version wrote down "this phone has approved a new PIN". A reviewer showed what is wrong with that. A thief who had copied the cookie looked to us like the same phone. They only had to wait: the owner typed the old PIN, and the thief was quicker with a new one. Now the owner's app gets a secret word with each approval, and has to say it. The thief doesn't know it. The same reviewer found that an approval given with the old PIN still counted after the PIN had changed. Now it doesn't.

**Mistakes that can't be made.** Payments will use this part next. If the rule were "always check the approval first", somebody would forget it one day, and nobody would notice. So the method that pays will ask for the approval like a machine that asks for a coin. Without one, the program can't even be built.

**Phones that share.** Your iPhone and your iPad can share one passkey. Many passkeys count how often they were used, and a number that goes backwards would mean that somebody copied it. Shared ones can't keep count together, so they always say zero. We accept zero, as long as it was never anything else.

**What we decided not to do.** After you unlock, you are on the same screen again, or on the one that you were just opening, but what you had half typed is gone. We could have kept it hidden in the page. But hidden isn't gone, and a lock that leaves your things lying around isn't a good one.

## How we know it works

- The server's tests move its clock, and ask at 4:59, 5:00 and 5:01, on both copies of the server.
- Twenty wrong PINs, sent at the same moment from two phones to two servers, are still only five tries.
- A small program in the tests signs like a phone, and also in every wrong way: with somebody else's key, for another address, without looking at the person, twice, too late.
- A test plays the thief with the copied cookie, who waits for the owner's approval and tries to use it.
- A test does what a cheating administrator could: it plants a passkey, copies one, changes one, and writes "just now" beside a locked phone. Nothing opens.
- In a real Chrome with a pretend face, a test signs up, turns Face ID on and unlocks. In the engine of Safari, another does it with the PIN.
- What no test can do: Face ID on a real iPhone. Try it there once: turn it on, wait five minutes, unlock.

## Try it yourself

- Sign up at <http://localhost:8080>, open **Me**, and leave it alone for five minutes. Watch what happens to your number.
- Lock it without waiting: `docker compose exec postgres psql -U postgres payzo -c 'update accounts.sessions set active_at = null'`. Then tap something.
- Now try to open it from there: write a time instead of `null`. What does the server say, and what does it write into its log (`docker compose logs server-1 server-2`)?
- Chrome can play a phone with a fingerprint: open its developer tools, then **More tools**, **WebAuthn**, and add an authenticator of the kind "internal" with user verification. Turn Face ID on in Payzo, and look at the key it made.
- Type a wrong PIN five times. What still works?
