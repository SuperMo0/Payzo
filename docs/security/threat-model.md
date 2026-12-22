# What could go wrong, and what stops it

Read the part you are building before you start. Each threat has a short name, such as `BANK-4`, for tickets, tests and reviews. When a ticket closes one, or finds a new one, change this page in the same pull request. #60 checks all of it again.

The letters say what kind of threat it is (STRIDE): **S** somebody pretends to be somebody else, **T** something is changed, **R** somebody denies what they did, **I** somebody sees what they shouldn't, **D** something stops working, **E** somebody gets more rights than they have.

- **NOT STOPPED** means that nothing stops it, now or in any ticket.
- **PARTLY** means that a gap stays, and the line says which.
- All others are stopped once their ticket is done.

## What nothing stops yet

The owner has to decide these:

- **STAFF-4:** an admin can invite a second "person" and approve their own request.
- **WEB-4:** a phone number that now belongs to somebody else.

These need an answer before real money:

- **BANK-9:** whoever takes over our server can send payments from every linked account.
- **CLOUD-5:** the owner's Google account opens everything.
- **ABUSE-10:** nobody checks whether a recipient is on a sanctions list.

These stay open for now. The owner accepts each of them, or not, in #60:

- **WEB-3:** a thief who knows the phone's own code.
- **CODE-3, CODE-4, CODE-6:** what Telegram learns, who has Telegram, and no second way when Telegram is down.
- **STAFF-3:** two staff members who cheat together.
- **CLOUD-4:** the last minutes of the audit log.
- **ABUSE-1, ABUSE-7:** somebody talked or forced into paying.

## The app and our server

- **WEB-1 (S) Guessing a PIN.** A code or a known phone comes first. Tries at the same moment wait for each other, and each is counted before the answer. They count together for signing in, unlocking and approving, on all phones. Five wrong ones pause all three, and lock payments until there is a new PIN. A locked payment doesn't look at the PIN, so it is no place to go on guessing. On a phone where five were typed, the right PIN only unlocks, and approves nothing before the phone has signed in again with a code (ADR 0003). → done in #29 and #31, and in #34 except for the payment itself, which comes with its second half
- **WEB-2 (S) Stealing a session. PARTLY.** The cookie holds a random id that no script can read. The session is on the server, locks after 5 minutes without use, ends at sign-out, and can't pay or change how somebody gets in without a new approval. The server has to believe the app that somebody uses it. So whoever has a copy of the cookie while the app is open can keep it open, and read along. An approval that the owner gives is of no use to them, because it needs a secret that only the owner's app has. → done in #29 and #31, #43
- **WEB-3 (S) A stolen phone whose code the thief knows. NOT STOPPED.** Where Face ID fails, a phone asks for its own code, and the passkey accepts that. With it, the thief can also choose a new PIN. Limits, freezing from another phone and the bank's own block keep the damage small. → #37, #44
- **WEB-4 (S) A number that got a new owner. NOT STOPPED.** The PIN and the bank keep the new owner out of the old account. But they can't open one of their own, and money sent to the number still goes to the old owner. #43 has to decide what happens. Until then the name before the approval is the only warning.
- **WEB-5 (T) Changing the amount or recipient after the person saw them.** The approval counts for exactly one saved intent, once, for 2 minutes. → #34, #35
- **WEB-6 (T) Paying twice** by a double tap or a retry: the intent and the `Idempotency-Key`. By an instruction that is sent again: the bank knows its reference, and Payzo sends only for a few minutes. By a bank that says "I never had it" too early: that counts only when no instruction can still be on its way (ADR 0005). By our gateway, which says "refused" only when the bank's own system can't carry the order out any more, however slow it is (ADR 0004). By two steps of one payment at the same moment: the ledger books each after the one before. → the gateway and the ledger done in #34, the payment itself in its second half, then #36 and #59
- **WEB-7 (T) Another website sends requests** with the person's cookie. The cookie stays with our own pages (`SameSite=Strict`), and the server refuses requests that come from elsewhere. Only a `GET` gets through, so no `GET` may change anything, and a test holds that. → done in #29
- **WEB-8 (T, E) A foreign script in our page. PARTLY.** The browser ignores scripts that aren't ours, and Trusted Types will close one more door. If one still gets in, it could show one amount and have another approved. → done in #26, Trusted Types in #58
- **WEB-9 (T) A poisoned package.** Versions are locked, licences and weaknesses are checked, and each image carries its list of parts and a signature. → done in #26
- **WEB-10 (R) "I never paid that."** The audit log keeps which passkey or PIN approved which intent, and when. It has no place for a name, a number or a text. → the log is there since #34, the approval comes with its second half and #35, #45
- **WEB-11 (I) Seeing somebody else's data.** The customer comes from the session, never from the request, and the database shows only their rows. → done in #29, #42, and every ticket that adds a table
- **WEB-12 (I) Personal data in logs, traces or addresses.** Two filters mask it, and a test proves it. → done in #25, #56
- **WEB-13 (I) Data left in the browser.** Answers are never stored, and only the app's own files work offline. The phone remembers that somebody is signed in, and not who. One more cookie recognises a phone that has proven a number, with a hash that only the server can make. A web page can't stop a screenshot. → done in #28 and #29, #60
- **WEB-14 (D) Locking somebody out on purpose. PARTLY.** Whoever guesses wrong needs the code first, or the phone itself. A stranger can use up the codes and tries for a number, but a phone that has proven the number has its own. On a new phone, the owner types a code from one of the stranger's messages and gets another. A message that never arrived doesn't count (ADR 0009). But ten wrong guesses at codes that never arrived, or somebody who holds the limit of a shared internet address full, can still keep a new phone out. So can whoever uses up the day's money for codes, 16 of them while it is 20 cents. And somebody with a locked phone, its SIM card or a copy of its cookie can use up the five tries for the PIN. That pauses the PIN everywhere for 15 minutes, and locks payments until there is a new one, but only once with each of the three: what they type after that pauses only this phone, or only signing in, also after a new PIN (ADR 0003). So the owner needs a new PIN each of these times, and until #43 only the old PIN or Face ID can choose it. With a copied cookie, the owner has to sign in again before the PIN approves anything on that phone. While somebody else has the SIM card, they can keep signing in paused, up to a day each time. The owner's phones that are signed in go on. Somebody with copied cookies of two phones that are both in use can lock payments again and again. → done in #30 for the codes and in #34 for the PIN, #43 for another way to a new PIN
- **WEB-15 (D) Flooding the server. PARTLY.** Codes are limited for each number, phone and internet address, and PINs for each number. The limit of an address can be held full for nothing, hour after hour, and then new phones behind it get no first code. While codes may cost only 20 cents a day, one address can use that up within minutes, and then nobody new signs up that day. Checking a PIN takes 64 MB of memory, so only as many run at once as there are processors. A hundred wait, and the rest are told to try again. Only a request that has fully arrived, from somebody who proved a number, gets a place there. A very large flood would still take us offline. → done in #29 and #30, #58
- **WEB-16 (D) Flooding `/telemetry`.** It takes up to 1 MB at a time from anybody, as often as they like. It gets a limit before staging opens. → #58
- **WEB-17 (E) A customer reaches functions of staff or shops.** Separate apps, addresses and sessions, and the server checks the role each time. → #45, #50, #52
- **WEB-18 (S) A false Payzo page** asks for the number, the code and the PIN, and signs in with them. PARTLY: a passkey doesn't work on another address, and the server accepts none from one. The owner gets an alert about the new phone, and it can send only 5,000 lira a day for 24 hours. The screen for the code and our SMS say to type it only at Payzo's address. Telegram's message can't, because Telegram writes it. But somebody who types everything in and misses the alert can be robbed. → done in #30 for the warning and in #31 for passkeys, #43
- **WEB-19 (S) A till left signed in. PARTLY.** It locks after 5 minutes, and a cashier can only take payments and see them. Until it locks, anybody at the till sees them too. → #51, #52

## Our server and the banks

How it works is in ADR 0004 and ADR 0005.

- **BANK-1 (S) Somebody pretends to be a bank** and says "completed". PARTLY: every message is signed, keys come only from the address in our settings, and only the answer to our own question ends a payment. A stolen key works until the bank takes it out, and for up to an hour after that. → #36
- **BANK-2 (S) Linking somebody else's bank account.** The answer must belong to the link this person started and come from the bank they chose. The phone number must match, and one person at a bank has one Payzo account. An answer counts once, for the customer who started it, in the same browser. A link begins only with a fresh approval, so nobody links their own account on somebody else's open phone. → done in #32, #33
- **BANK-3 (S) Somebody pretends to be Payzo.** The bank wants our certificate and our signature. The signing key can't leave the key service, or the hardware in Syria later. → done in #32 for the certificate and for asking about a balance, #36, #58
- **BANK-4 (T) Messages that are changed, repeated, late or in the wrong order.** Each has a signature, a time and a number. A message never ends a payment, it only makes us ask the bank, so the order can't change the result. Money that comes back later is booked once for each of the bank's references, and never more than there is, also when several come at the same moment. A refusal counts only if every reason in it is clear, and none is about a repeat. → the books and the reasons done in #34, #36, #49
- **BANK-5 (T) A bank counts in old lira,** 100 times too much. The shared checks send a known amount and read it back. → #59
- **BANK-6 (T) A harmful message** that makes our reader open files or addresses. Schemas are checked, and external entities are off. → done in #32 for balances, #36
- **BANK-7 (R) A bank or Payzo denies an instruction.** Both sides sign, and we keep every message with the key that checked it. → #36
- **BANK-8 (I) The bank's tokens are stolen from our database.** They are encrypted, and useless without our certificate. → done in #32
- **BANK-9 (E) Our server is taken over and pays from every linked account. NOT STOPPED.** The bank sees Payzo's instruction, not the person's approval. Only the bank's own limits hold, and the person's statement shows it afterwards. #59 asks each bank for a daily limit on what Payzo may send from one account. Two things would stop it: a bank that checks the person's passkey with a key it kept from the day of linking, or a bank that wants its own confirmation (ADR 0004, ADR 0008).
- **BANK-10 (D) A bank is slow or silent.** Time limits, "checking", a case after 15 minutes, and an alert. → #36, #48, #56
- **BANK-11 (T) A bank says something wrong. PARTLY.** We believe the bank's answer. The nightly check finds where it disagrees with its own statement, or with the other bank. → #55
- **BANK-12 (S) One bank speaks about another bank's account.** The payer's bank can say only what left and came back, and the recipient's bank only what arrived. Neither completes a payment between two banks alone, unless it is a network that hears from the other one. Sender, bank, both references, amount and currency have to fit the payment. → #36

These come with the ways in which real banks connect (ADR 0008). None of them exists while there are only test banks.

- **BANK-13 (S, T) Somebody in a bank controls our gateway there. PARTLY.** They have its keys, so everything they say is signed: false names and balances, or money that "left" or "arrived" at their own bank and didn't. They can also say that a payment was refused although the money left, so that the person pays again. They can't speak about other banks' accounts, and a payment to another bank completes only when that bank has the money. Where both accounts are at their bank, a payer can be in it together with them, and the shop is the victim. The daily report should come from the core system by another way and through other people, so that it can disagree. If the same person controls both, only the customer notices. → #36, #55, #59
- **BANK-14 (I, T, E) Somebody breaks into a gateway and books in the bank's core system. PARTLY.** It can't make a link or name another account: people make links on the bank's own page, and the gateway gets only a random reference (ADR 0008). A link counts for a year at most. From accounts with a link the intruder can take money, and sees who those people are. That includes somebody who chose an account and then closed the page without agreeing or cancelling, because nobody ends that link. A daily limit in the core system holds the damage small. The bank sets it, and in the test bank the database itself keeps to it, by its own clock and in every kind of transaction. For any other account number they can learn the name. The page and the gateway have to run apart, or whoever has one has both. In the test bank they are one process. Whoever steals only the gateway's signing key can sign answers until partners stop believing it, and can't make tokens. Whoever can only write to its database can't either, because it uses no key that its certificate didn't sign. Whoever has the token with which Payzo asks about payments learns only how Payzo's own stand, and only with both references. Another partner that uses the same reference gets a payment of its own, and hears nothing of ours. → the links and the keys done in #32, the limit and that token in #34, #59 for a real bank's limit and for the two processes
- **BANK-15 (T) A false or old gateway. PARTLY.** Each version is signed, and the guide tells the bank to check that before it installs one. Payzo doesn't refuse old versions yet. A harmful version from us would reach every bank (CLOUD-7). → #59
- **BANK-16 (S) A false key at a handover in person. PARTLY.** Both sides compare the fingerprints from their own screens. A stolen key works until the bank calls, which can take longer than with an address. This is only a plan until a bank needs it (ADR 0008). → #59
- **BANK-17 (S) Linking where a bank has no sign-in of its own. PARTLY.** An account number and a code to the phone that the bank knows are enough. Whoever has the SIM card and knows the number gets through. The sending limit stays low for the first 24 hours, as after a new phone. Such a connection never counts as an approval for a forgotten PIN, a lost number or a freeze. → #43 and #44 for the approval, #59 for the rest
- **BANK-18 (S) Somebody takes over a network. PARTLY.** It speaks for all its banks, also about both sides of a payment. Where one of these banks also sends us its own daily report, the lie shows the next day. → #55, #59
- **BANK-19 (R) A bank whose interface doesn't sign. PARTLY.** Nobody can prove later what it answered. We keep each answer with its time, and the bank's report confirms it the next day. → #59
- **BANK-20 (T) A connection that keeps fewer rules than we think. PARTLY.** A repeat could then pay twice, or "I don't know it" could end a payment that still moves. A connection is used for payments only once it has shown all seven rules of ADR 0004. For what nobody can test from outside, such as remembering for 90 days, we have only the bank's written word. → #36, #59

## Codes by Telegram and SMS

- **CODE-1 (S) A false delivery report.** Telegram [signs its reports](https://core.telegram.org/gateway/api) and adds the time. Both are checked. → done in #30
- **CODE-2 (S) "Tell me the code you just got." PARTLY.** The screen where people type it says never to pass it on, and so does our SMS. The message in Telegram has no words of ours. The code alone doesn't open an account that has a bank: it needs the PIN, or a new approval at the bank. → done in #30, #43
- **CODE-3 (I) Telegram learns who signs up. NOT STOPPED.** It sees the number and the code. The privacy page says so. → #61
- **CODE-4 (I) A stranger learns whether a number has Telegram, and whether it was reachable just now. NOT STOPPED.** We have to tell people when a code can't reach them. And a code that didn't arrive within five minutes doesn't count, so another one can be asked for. The bot check and the limits for each phone and address keep it slow, and here also the answers count that sent nothing. → done in #30
- **CODE-5 (D) Bots make us pay for codes. PARTLY.** A bot check, limits for each number, phone and address, and a daily cap on spending. Bots that reach the cap keep everybody out that day whose phone hasn't proven its number: new people, and customers with a new phone. While the cap is 20 cents, 16 codes are enough for that. It has to go up before many people are invited. A fifth of the money is kept for phones that have signed in before, three codes a day for each number. If Redis loses its data, the day's count starts again, and only the prepaid account at Telegram is left. → done in #30
- **CODE-6 (D) Telegram is down. NOT STOPPED.** Nobody new gets in, and nobody can use a new phone. People who are signed in notice nothing. SMS is ready but off.
- **CODE-7 (S) A thief gets the person's number moved to another SIM.** This matters once SMS is on. NIST calls codes over the phone network ["restricted"](https://pages.nist.gov/800-63-4/sp800-63b/authenticators): offer another way, and look for a recent SIM change first. Whether Syrian operators can tell us isn't known. SMS is off, and its setting says that this has to be answered first. → before SMS is switched on

## The staff dashboard

- **STAFF-1 (S) A stolen staff password. PARTLY.** The second factor stops it. But six digits from an app can be typed into a false page too. A passkey as the second factor can't. → #45
- **STAFF-2 (T) One person changes limits, fees or a shop's bank account.** A second person has to approve. → #46, #47, #50
- **STAFF-3 (T) Two staff members cheat together. NOT STOPPED.** The audit log shows it afterwards. → #45
- **STAFF-4 (E) An admin works around the second person. NOT STOPPED.** Admins invite staff alone, so an admin could invite themselves a second time. Inviting staff and changing roles should need a second person too. That changes the spec, so the owner decides. → #46
- **STAFF-5 (R) "That wasn't me."** Every action is in the audit log, with the person's own account. → #45
- **STAFF-6 (I) Looking somebody up out of curiosity. PARTLY.** Details are masked, and showing them needs a reason that is recorded. Nobody has the job of reading those records yet. → #45
- **STAFF-7 (D) A staff member freezes many accounts.** One alone may freeze, so many in a short time raise an alarm. → #46
- **STAFF-8 (S) Somebody talks support into letting them in.** Support has no button for it: only the person's own code, PIN and bank do that. → #43, #46
- **STAFF-9 (E) Using rights of another role, or after leaving.** The server checks the role each time, and removing somebody works at once. → #46
- **STAFF-10 (E) Keycloak's own administration page** can't be reached from the internet. → #58
- **STAFF-11 (T) Staff end a stuck payment falsely.** Two people have to do it, from a document of the bank that says it is the end and that the record names, and the nightly check compares it with the bank's report. → #48, #55

## The test bank

- **TEST-1 (E) The public reaches the failure controls.** They have an address of their own that the public never gets, and they don't exist where the public signs up. A test tries. → #36, #58, #61
- **TEST-2 (S) Test money in the real system.** A real-money system starts with an empty database and refuses test banks. → #59
- **TEST-3 (S) Somebody pays a victim with test money** and says that it is real. PARTLY: every screen says "test money". Notifications, receipts, statements and emails have to say it too. → the screens done in #32, #39, #42
- **TEST-4 (D) Endless test accounts.** One tap opens one, so there is a limit for each phone number, which Payzo has checked before. → done in #32

## Administrators of the cloud and the database

- **CLOUD-1 (I) A stolen database or backup.** Names, numbers, emails, notes, bank messages and the hashes of PINs are encrypted, and what opens them isn't in it. Nor can somebody plant a key of their own there first, to read later what it encrypts: the server uses only keys that carry its own seal. The thief sees amounts and times between unknown people. → done in #29 for names, numbers and PINs, #34, #36, #39, the backup ticket
- **CLOUD-2 (I) An administrator reads the database. PARTLY.** Names stay encrypted, and [pgAudit](https://docs.cloud.google.com/sql/docs/postgres/pg-audit) records who read what, outside the database. That shows it afterwards, if somebody looks. → #58
- **CLOUD-3 (T) An administrator changes the ledger or the audit log. PARTLY.** Triggers refuse every change, also for the tables' owner. An administrator can switch them off, and then the chain breaks, no longer fits a checkpoint, or no longer fits the ledger. A new chain counts only once the owner confirmed it. What gets through is a false entry added together with its record. If it says that money moved, the bank's report gives it away. → done in #34 for the triggers and the record beside each entry, #45, #55
- **CLOUD-4 (T) A record changed before its checkpoint. NOT STOPPED,** for 5 minutes. ADR 0006 says why.
- **CLOUD-5 (E) Somebody takes over the owner's Google account. NOT STOPPED.** It opens the database and the keys together. A passkey on that account and an alarm at every sign-in are the least. A second person for the keys would stop it. → #57
- **CLOUD-6 (D) The database and its backups are deleted. PARTLY.** The vault is locked, and in a project of another Google account. Somebody who has both accounts can still delete both. → #57, the backup ticket
- **CLOUD-7 (T) A harmful version goes live. PARTLY.** Only a tagged version that the owner approved is deployed, and GitHub holds no Google key. But one person writes, merges and approves. Changes to sign-in, money, keys, migrations and workflows get a separate security review. → #58
- **CLOUD-8 (T) Putting a backup back undoes freezes and deletions, and brings back staff who left.** The order in ADR 0007 starts a new audit chain, checks the staff, repeats deletions, signs everybody out and lowers the limits. → the backup ticket
- **CLOUD-9 (D) Our single Kafka server loses events it already took.** The outbox keeps what was sent for 7 days, so it can be sent again (ADR 0007). A Kafka that survives the loss of a server comes before real money. → #39
- **CLOUD-10 (D) Google's region is down.** Up to 24 hours offline, and up to 6 hours of data lost. Accepted for test money (ADR 0007). → the backup ticket
- **CLOUD-11 (S) An administrator of the database signs in as a customer. PARTLY.** A session is encrypted and tied to its row, and so are a passkey and the time when a phone was last used, so a changed or planted row counts for nothing, and a locked phone stays locked. The keys in the database count only with a keyed hash that needs `Keys:Hashing`. A number has to be the one that was proven. But whoever can write there can bring back what was there before, such as a deleted session: a phone that signed out is then signed in again until its 30 or 90 days end. It is still locked, though. They can bring back the PIN from before the last change too, and a passkey that its owner turned off. They can also read and change everything that isn't encrypted. If they can write to Redis too, they can say that a number is proven without its code, and set the count of wrong PINs back, so that they can try them all in about 14 hours (ADR 0002). An alarm for many wrong PINs of one customer comes with #56. → done in #29 for sessions, numbers, PINs and keys, and in #31 for passkeys and the lock, #56, #58
- **CLOUD-13 (T) An administrator of the database pays from somebody's account without signing in. PARTLY.** A planted or changed payment has no good seal, so it isn't sent. A linked account is tied to its customer or shop, so nobody can move it to themselves, or put their own in somebody's place. What stays: they can point a Payzo name or a QR code at another account. Then only the name that the app shows before paying gives it away. → linked accounts done in #32, #34, #50
- **CLOUD-12 (E) An administrator of the database makes themselves staff. PARTLY.** Keycloak keeps its roles in the same PostgreSQL, under a database user of its own, and Payzo's users have no way to its tables. So a hole in our server doesn't open them. The administrator can still change them, also twice, and be their own second person. pgAudit records it outside the database, which shows it afterwards. → #45, #58

## People who cheat people

- **ABUSE-1 Somebody is tricked into paying. NOT STOPPED.** They approve it themselves. The name before paying, the limits, "Ask for it back" and a recall help, but the money is usually gone. → #34, #37, #40, #49
- **ABUSE-2 Accounts that pass stolen money on. PARTLY.** A person at one bank has one account, with the bank's name on it. A rule notices somebody who suddenly receives from many new people, and staff can freeze the account. Payzo doesn't see what leaves the bank in other ways. → #46, #49
- **ABUSE-3 Finding out who uses Payzo, and whose number it is. PARTLY.** Signing in tells nothing, except that somebody asked for a code within the last day and never typed it. The payer sees the full name of the person they pay, because a wrong payment is hard to get back. So somebody could type numbers and collect names. Looking up a name needs a linked bank, is capped at 20 new people a day (a setting), and is watched. Numbers without an account count too, and who has signed up without a bank is "not on Payzo yet" like everybody else. During the test period anybody can link a test bank in one tap, so only the cap is left. → done in #29 and #30 for signing in and in #34 for phone numbers, #38, #49 for watching it
- **ABUSE-4 A false QR code** stuck over the shop's. The app shows whose code it is before paying. PARTLY: people have to read it. → #41, #51
- **ABUSE-5 A picture of a payment that never happened. PARTLY.** Shops see payments arrive in their own app. Between people, only the receiver's own app or bank counts. → #42, #51
- **ABUSE-6 Bothering somebody** with requests or notes. A cap per day, blocking, and notes that are plain text. → #34, #40
- **ABUSE-7 Somebody is forced to pay. NOT STOPPED.** The limits keep it smaller. → #37
- **ABUSE-8 A Payzo name that looks like somebody else's.** Rules refuse it. → #38
- **ABUSE-9 False refunds and recalls.** Only the owner refunds, never more than was paid, and only to the account that paid. A recall needs two staff members, and the bank decides. → #49, #53
- **ABUSE-10 Paying somebody who is on a sanctions list. NOT STOPPED** while there is only test money. Real money can't start without a check (`docs/spec.md`).
- **ABUSE-11 (E) One person with two Payzo accounts. PARTLY.** Two banks can't tell us that two people are the same, so somebody with two phone numbers and accounts at two banks can have two. They gain twice the sending limits, a second account when the first is frozen, and rules against fraud that see only half. Each account needs a number that its bank knows, and staff can freeze both. A reference that is the same at every bank would stop it. We don't collect national numbers for that. → #37

## Sources

[OWASP Threat Modeling](https://community.owasp.org/Threat_Modeling), [OWASP API Security Top 10 (2023)](https://api-security.owasp.org/editions/2023/en/0x11-t10).
