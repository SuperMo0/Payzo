# Security checklist

Payzo is checked against the [OWASP ASVS 5.0.0](https://github.com/OWASP/ASVS/tree/v5.0.0/5.0/en), a public list of what a secure web app does. It has three levels. We aim for the second, which it advises for most apps, plus the rows of the third that guard money, keys and approvals.

A ticket that builds a row adds the link to the code or test that proves it, in the same pull request. #60 goes through the whole standard and closes what is left. The numbers are those of ASVS. The text is what Payzo does about it.

## Input and business rules (V1, V2)

| What we do | ASVS | Ticket | Proof |
|---|---|---|---|
| Every query has parameters; none is put together from text | 1.2.4 | every ticket | CodeQL |
| What people write is plain text, never HTML | 1.2.1, 1.3.1 | #34, #38, #39, #40 | `PayTests.cs`, for notes; `EmailTests.cs`, for names in emails |
| Nobody can add a header, another recipient or a command to an email | 1.3.11 | #39 | `EmailTests.cs` |
| QR codes are read strictly: format, checksum, length, and nothing in them that we don't write | 1.3.3, 2.2.1 | #41 | `QrCodeFormatTests.cs`, with EMVCo's own example; `QrCodeTests.cs`; `scan.spec.ts`: other codes open nothing and never leave the phone |
| Bank messages are checked against their schema, with external entities off | 1.5.1 | #32, #34, #36 | `BalanceMessageTests.cs`, for balances; `PaymentCodeTests.cs` and `PaymentGatewayTests.cs`, for payments; `BankDoorTests.cs`, for what a bank says by itself, also with a DTD |
| The server checks every field again, and refuses fields it doesn't know | 2.2.1, 2.2.2, 15.3.3 | every ticket | `ErrorTests.cs`, and the tests of each endpoint |
| A payment's steps happen in order, and each once | 2.3.1 | #34, #36 | `BankNewsCourseTests.cs`, for messages of banks in any order, and `BankSpeaksTests.cs`, with the test bank itself; `MoneyBackTests.cs`, for money that comes back after the end; `VerdictTests.cs`, `SlowPaymentTests.cs`, `EndingTests.cs`, `LedgerTests.cs`, `unanswered.spec.ts` |
| Limits hold, also for 50 payments at the same moment | 2.3.2, 2.3.4, 15.4.2 | #37 | `SendingLimitTests.cs` |
| A payment is saved whole or not at all | 2.3.3 | #34 | `PayTests.cs`, `CarryingTests.cs` |
| Money moves in entries that add up to zero, one after the other, and the database refuses to change one | 2.3.3, 15.4.2 | #34 | `LedgerTests.cs`, `LedgerExampleTests.cs` |
| Two staff members for unfreezing, recalls, limits, fees, shops and stuck payments | 2.3.5 | #46 to #50 | |
| Bots are held off when codes are sent and names looked up | 2.4.1 | #30, #34, #39, #41 | `BotCheckTests.cs`, `CodeLimitTests.cs`, for codes; `RecipientTests.cs`, for names; `QrCodeTests.cs`, for QR codes; `EmailTests.cs` and `EmailTroubleTests.cs`, for emails |

## The app in the browser (V3)

| What we do | ASVS | Ticket | Proof |
|---|---|---|---|
| A strict content security policy, no frames, no foreign resources. Only the worker that reads QR codes may run WebAssembly | 3.4.3 to 3.4.6, 3.4.8 | #26, #41 | `web/e2e/tests/browser-rules.spec.ts`; `scan.spec.ts`, for the worker |
| Trusted Types, and reports of what the policy blocked | 3.2.2, 3.4.7 | #58 | |
| The session cookie: `__Host-`, `Secure`, `HttpOnly`, `SameSite=Strict` | 3.3.1 to 3.3.4 | #29 | `SessionTests.cs`, `web/e2e/tests/session.spec.ts` |
| Requests from other sites are refused | 3.5.1 to 3.5.3 | #29 | `AccessTests.cs` |
| Only HTTPS, remembered for a year | 3.4.1 | #26, #58 | `web/e2e/tests/browser-rules.spec.ts` |
| Payzo, Payzo Business and the dashboard each have an address of their own | 3.5.4 | #45, #50 | |

## The API (V4)

| What we do | ASVS | Ticket | Proof |
|---|---|---|---|
| Plain HTTP is refused, not redirected | 4.1.2 | #58 | |
| Bank messages are signed one by one | 4.1.5 | #32, #34, #36 | `SignedQuestionTests.cs`, `SignedMessageTests.cs`, for balances; `SignedPaymentTests.cs`, for orders and questions; `BankDoorTests.cs` and `NewsTests.cs`, for what a bank says by itself |
| A proxy in front can't be fooled about who is asking | 4.1.3, 15.3.4 | #29, #30, #36, #58 | `ClientAddress.cs`, `web/Caddyfile`, `CodeLimitTests.cs`; `bank-door.spec.ts`, for the door for banks |

## Files (V5)

| What we do | ASVS | Ticket | Proof |
|---|---|---|---|
| Nobody can upload a file | 5.2 | every ticket | |
| Statements and receipts get a name from us, and only their owner can open them | 5.4.1 | #42, #54 | |

## Signing in and sessions (V6, V7)

| What we do | ASVS | Ticket | Proof |
|---|---|---|---|
| Guesses at the same moment wait for each other and are all counted, and nobody can lock out somebody else | 6.1.1, 6.3.1 | #29, #30, #31, #34 | `CodeTests.cs`, `CodeLimitTests.cs`, `PinTests.cs`, `LockTests.cs`, `PaymentLockTests.cs` |
| **Different:** a PIN has 6 digits, not 8 characters (`docs/spec.md` says why) | 6.2.1 | #29 | `PinTests.cs` |
| Easy PINs are refused | 6.1.2, 6.2.11 | #29 | `PinTests.cs` |
| Two proofs to get in: the phone, and the PIN or the bank | 6.3.3 | #29, #43 | `SignUpTests.cs` |
| A passkey counts only for our own address, with a random challenge that works once, after the phone checked the person. Nobody can change it in the database | 6.7.1, 6.7.2 | #31, #35 | `PasskeyTests.cs`, `lock.spec.ts`; `FaceIdTests.cs` and `face-id.spec.ts`, for payments |
| **Different:** changing the PIN needs the old one, or Face ID instead (ADR 0003 says why) | 6.2.2, 6.2.3 | #31 | `ApprovalTests.cs`, `journeys.spec.ts` |
| Staff need a second factor | 6.3.3 | #45 | |
| An alert after a new phone, a new PIN, a recovery or another address for receipts | 6.3.5, 6.3.7 | #43 | |
| An email never proves who somebody is | 6.3.6 | #30, #39 | `ICodeSender.cs`, `KeysTests.cs`; `EmailTests.cs`: a code by email changes nothing about who is signed in |
| Known and unknown numbers get the same answer, in the same time | 6.3.8 | #29 | `SameAnswerTests.cs` |
| Getting back in is as strict as getting in | 6.4.3, 6.4.4 | #43 | |
| Codes: random, 6 digits, for one sign-in, once, 5 minutes, 5 tries. Those by email are for one address and last 10 minutes | 6.5.1, 6.5.3 to 6.5.5, 6.6.2, 6.6.3 | #29, #39 | `CodeTests.cs`; `EmailTests.cs` |
| Before SMS is switched on: another way is offered, and its risks are known | 6.6.1 | #30 | `InfobipSms.cs`, `SmsTests.cs`: off, and never alone. What has to be true first stands at the setting |
| **Different:** a session lasts 30 days without use, 90 at most, but locks after 5 minutes without use (ADR 0003 says why) | 7.1.1, 7.3.1, 7.3.2 | #29, #31, #39 | `SessionTests.cs`, `LockTests.cs`; `arrivals.spec.ts`: what the app asks by itself keeps nothing open |
| The session id is random, new at each sign-in, and useless after signing out | 7.2.2, 7.2.3, 7.4.1 | #29 | `SessionTests.cs` |
| **Different:** signing in again doesn't end the session before it, and unlocking keeps its key (ADR 0003 says why) | 7.2.4 | #29, #31 | `SessionTests.cs` |
| Closing or freezing an account ends its sessions | 7.4.2 | #44, #46 | |
| People see their phones and can sign them out | 7.4.3, 7.5.2 | #43 | |
| A fresh approval for payments, for changing how to sign in and for where receipts go | 7.5.1, 7.5.3 | #31, #32, #33, #34, #35, #39 | `EmailTests.cs`, for an email address; `LinkTests.cs`, for linking a bank account; `RemoveAccountTests.cs` and `SeveralAccountsTests.cs`, for removing one and for where money arrives; `ApprovalTests.cs`: for the PIN and Face ID, and that no code can go on without one; `PayTests.cs` and `SealTests.cs`: a payment needs the approval of exactly what was shown; `FaceIdTests.cs` and `face-id.spec.ts`: also with Face ID, and the bank can check it |

## Who may do what (V8)

| What we do | ASVS | Ticket | Proof |
|---|---|---|---|
| The server decides, never the app | 8.2.1, 8.3.1 | every ticket | `AccessTests.cs` tries every endpoint, signed out and locked |
| The database shows a customer only their own rows, and the worker those of one customer at a time | 8.2.2, 8.4.1 | #29, #39, and every new table | `RowLevelSecurityTests.cs` |
| Answers hold only the fields a person may see | 8.2.3, 15.3.1 | #34, #39, #41, #45, #52 | `PayTests.cs`, for both sides of a payment; `QrCodeTests.cs`, for whoever scans a code; `ArrivalTests.cs`, for what an open app hears |
| Losing a role or a job works at once | 8.3.2 | #46, #52 | |
| The dashboard needs more than being in the right network | 8.4.2 | #45 | |

## Signed tokens, OAuth and keys (V9 to V11)

| What we do | ASVS | Ticket | Proof |
|---|---|---|---|
| Signature, algorithm, sender, receiver, type and time are checked, for staff and for banks | 9.1.1 to 9.2.4 | #32, #36, #45 | `SignedQuestionTests.cs`, `SignedMessageTests.cs`, `PublishedKeysTests.cs` and `BankDoorTests.cs`, for banks |
| Keys come only from the address in our settings | 9.1.3 | #36, #45 | `PublishedKeysTests.cs` and `BankNewsTests.cs`, for banks |
| Linking a bank follows FAPI 2.0 (ADR 0004) | 10.1.1 to 10.2.3, 10.5.1 to 10.5.4 | #32 | `LinkTests.cs`, `web/e2e/tests/link.spec.ts` |
| The test bank's server: exact return addresses, codes for one minute, pushed requests, bound tokens | 10.4.1 to 10.4.16 | #32, #34 | `GatewayTests.cs`; `PaymentGatewayTests.cs`, for the token that stands for no person |
| Staff sign in with the authorization code flow and PKCE | 10.2.1, 10.4.6 | #45 | |
| Every key has a purpose, an owner and a way to change it | 11.1.1, 11.1.2, 13.1.4 | #29, #58 | ADR 0002, ADR 0010, `KeysTests.cs`, `EncryptionTests.cs` |
| Encryption comes from the platform, never from us | 11.2.1, 11.3.1 to 11.3.3 | #29 | `PersonalDataEncryption.cs`, `EncryptionTests.cs` |
| PINs are hashed with Argon2id | 11.4.2 | #29 | `Pins.cs` |
| Random values that must not be guessed have 128 bits | 11.5.1 | #29, #34, #35, #41 | `SessionStore.cs`, `SignInAttempts.cs` and `PaymentSignatures.cs`, with 256; `QrCodeStore.cs`, with 128 |

## Connections and settings (V12, V13)

| What we do | ASVS | Ticket | Proof |
|---|---|---|---|
| TLS on every connection that leaves a machine, also to the database | 12.1.1, 12.2.1, 12.3.1 to 12.3.4 | #39, #58 | `EmailTroubleTests.cs`: no email without it, or with a certificate that nobody has signed |
| Payzo and the banks show each other certificates | 12.1.3, 12.3.5 | #32, #58 | `GatewayTests.cs`, `web/e2e/tests/bank-door.spec.ts` |
| The server's database role can do only what a migration grants, and the worker has a role of its own with less | 13.2.2 | #25, #39 | `deploy/postgres/init.sql`; `KeptMessageTests.cs`: it adds messages of banks and can't read them; `EventTests.cs` |
| Payzo calls only addresses from its own settings. Where a browser names one, only those of the known push services count, and no redirect is followed | 1.3.6, 13.2.4, 15.3.2 | #39 | `NotificationTests.cs`, for phones |
| Secrets come from Secret Manager, and signing keys never leave KMS | 13.3.1 to 13.3.4 | #45, #58 | |
| The worker gets no key for banks and nothing for signing in, and the servers not the password for sending emails | 13.3.2 | #39 | `KeysTests.cs` |
| Production has no debug pages, and nothing of ours that watches it is public | 13.4.2, 13.4.5 | #56, #58 | |

## Personal data (V14)

| What we do | ASVS | Ticket | Proof |
|---|---|---|---|
| It is encrypted in the database, also emails, notes, bank messages and the addresses of phones | 14.2.4 | #29, #31, #32, #34, #35, #36, #39 | `EncryptionTests.cs`, for names, numbers and PINs, `PasskeyTests.cs`; `LinkedAccountTests.cs`, for bank accounts; `PayTests.cs`, for payments and notes; `FaceIdTests.cs`, for what a phone signed; `KeptMessageTests.cs`, for the messages of banks; `NotificationTests.cs`, for the addresses of phones; `EmailTests.cs`, for email addresses |
| It is never in an address | 14.2.1 | every ticket | `personal-data.spec.ts`, `LinkTests.cs`, `paying.spec.ts`; `QrCodeTests.cs`: what was scanned is in no log either |
| Account numbers, and for staff also names, are masked until there is a reason | 14.2.6 | #34, #45 | `PayTests.cs`: only the last four digits, and only of one's own |
| Answers aren't stored, and nothing personal stays in the browser, or on the screen of a locked app | 14.3.1 to 14.3.3 | #28, #31, #32, #39, #41, #60 | `offline.spec.ts`, `session.spec.ts`, `lock.spec.ts`, `balance.spec.ts`, `paying.spec.ts`; `switching-on.spec.ts` and `receipts.spec.ts`, for the addresses of phones and email addresses; `arrivals.spec.ts`, for money that arrives; `my-code.spec.ts` and `scan.spec.ts`, for QR codes and the camera |
| A written time for how long each kind is kept, and a job that deletes it | 14.1.1, 14.1.2, 14.2.7 | #33, #36, #39, #44, #61 | `UnusedPermissionTests.cs` and `RemoveAccountTests.cs`, for the tokens of bank accounts; `EmailTroubleTests.cs`, for email addresses that nobody confirms; `NewsTests.cs`, for what the test bank has told Payzo |

## Our code and its parts (V15)

| What we do | ASVS | Ticket | Proof |
|---|---|---|---|
| Packages are locked, checked for weaknesses, and listed for each image | 15.1.1, 15.1.2, 15.2.1 | #26 | `.github/workflows/security.yml`, `release.yml` |
| Costly work is limited, such as checking a PIN | 15.1.3, 15.2.2 | #29, #36, #58 | `PinTests.cs`; `BankDoorTests.cs` and `BankNewsTests.cs`, for banks that send too much |
| The test bank's failure controls aren't in what the public uses | 15.2.3 | #36, #58, #61 | `ControlTests.cs`; `bank-door.spec.ts`, from outside the running stack |

## Logs and errors (V16)

| What we do | ASVS | Ticket | Proof |
|---|---|---|---|
| Personal data is masked, and can't get into the audit log | 16.2.5 | #25, #34, #35, #56 | `ConsoleTests.cs`, `PersonalDataTests.cs`, `AuditLogTests.cs`, `personal-data.spec.ts`; `KeptMessageTests.cs`, for the messages of banks; `FaceIdTests.cs`, for what a phone signed |
| Signing in, refusals, approvals and staff actions are recorded | 16.3.1 to 16.3.3 | #29, #31, #34, #35, #45 | `SignInLogTests.cs`, for signing in, unlocking and approving; `PayTests.cs` and `FaceIdTests.cs`, for what the audit log keeps of a payment; `PaymentLogTests.cs`, for how many went over a limit |
| Nobody can change the audit log unnoticed (ADR 0006) | 16.4.2, 16.4.3 | #45 | |
| Errors tell strangers nothing about the inside | 16.5.1, 16.5.4 | #25 | `ErrorTests.cs` |
| When a bank, Telegram, Redis or Kafka fails, nothing is guessed or let through | 16.5.2, 16.5.3 | #30, #32, #36, #39 | `TelegramTests.cs`, for Telegram; `BalanceTests.cs` and `balance.spec.ts`, for a bank that is silent; `EndingTests.cs`, for a payment at a bank that is slow or silent; `EventTests.cs` and `NotificationTests.cs`, for Kafka and whoever carries notifications; `EmailTroubleTests.cs`, for the provider of our emails |

V17 is about video calls (WebRTC), which Payzo doesn't have.

## MASVS, as a cross-check

[OWASP MASVS](https://mas.owasp.org/MASVS/) is for apps from an app store. Payzo runs in the browser, so ASVS counts. These are the ideas that still help:

| Group | In Payzo |
|---|---|
| Storage | Applies: nothing sensitive stays in the browser |
| Cryptography | Partly: no keys in the browser, everything is on the server |
| Sign-in | Applies: the server decides, and each payment is approved |
| Network | Partly: HTTPS and HSTS. A web page can't pin a certificate |
| Platform | Partly: the camera only on the Scan screen. A web page can't block screenshots, so balances can be hidden |
| Code | Applies: a version that is too old has to update first (#58) |
| Resilience | Doesn't apply: a web page can't tell whether a phone was tampered with. Limits, approvals and the nightly check are on the server |
| Privacy | Applies: only the camera and notifications, asked when needed; a privacy page and closing the account |
