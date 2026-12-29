# Payzo: what we build

This is the spec. It changes only by pull request. How the parts work is in the decision records (`docs/adr/`), the rules for code are in `docs/agents/`, and the tickets are GitHub issues #25 to #61. It replaces the text of issues #22, #23 and #24, which stay as history.

## The problem

People in Syria who have a bank account have no simple way to use it from their phone to pay someone at another bank. They want what InstaPay gives people in Egypt: open one app, see the money in their bank, and send lira to a person or a shop in a few seconds.

Today that means cash, or an app where they first have to move money in, trust it to hold that money, and find a way to get it out again. Shops have the same problem: they want to be paid straight into their bank account and see it at the till right away.

## The solution

**Payzo (بايزو)** is an app that connects the bank accounts people already have. A person signs up with their Syrian phone number, links a bank account on the bank's own page, and sees their real bank balance. They send lira to a phone number, a Payzo name, a bank account number or a QR code, and approve each payment with Face ID, a fingerprint or a PIN. The money goes straight from one bank to the other. **Payzo never holds anyone's money.**

Shops use a separate app, **Payzo Business**, to show a QR code, see payments arrive live and give refunds. Payzo's staff use a dashboard to help customers, handle problem payments and act on fraud.

At first everything runs on **test banks** that we build, with test money, and anyone with a Syrian number can sign up and try it. The app is built to full production standard, so going live means connecting real banks, not rebuilding the product.

## User stories

Tickets refer to these numbers, so a number never changes.

### Signing up and signing in

1. As a new customer, I want to sign up with my Syrian phone number, so that I can start without paperwork.
2. As a new customer, I want to receive a 6-digit code in Telegram, so that I can prove the number is mine.
3. As a new customer without Telegram, I want to be told clearly that codes only arrive by Telegram for now, so that I don't wait for a message that won't come.
4. As a new customer, I want to choose a 6-digit PIN, so that nobody else can use my account.
5. As a new customer, I want to turn on Face ID or fingerprint, so that I can open the app and pay without typing.
6. As a new customer, I want to confirm that I'm 18 or older, so that I know whether Payzo is for me.
7. As an iPhone user, I want to be guided to add Payzo to my home screen early, so that it opens like an app and can send me notifications.
8. As a returning customer, I want to unlock the app with Face ID or my PIN after it has been idle, so that someone who picks up my phone can't use it.
9. As a customer with a new phone, I want to sign in with a phone code and my PIN, so that I can carry on where I left off.
10. As a customer, I want an alert when my account is opened on a new phone, so that I notice if it wasn't me.
11. As a customer, I want to see my signed-in phones and sign any of them out, so that a lost phone can't be used.
12. As a person whose number is typed in by a stranger, I want sign-in to give the same answer whether or not I have an account, so that nobody can find out from that screen.

### Linking a bank account

13. As a customer, I want to pick my bank and approve the link on the bank's own page, so that I never type bank or card secrets into Payzo.
14. As a customer, I want Payzo to check that my phone number matches the one at my bank, so that nobody else can link my account.
15. As a customer, I want my verified name to come from my bank, so that I don't have to photograph my ID.
16. As a customer, I want a clear explanation when linking fails, so that I know whether to try again or call my bank.
17. As a customer, I want to link more than one bank account, so that I can choose which one to pay from.
18. As a customer, I want to choose the account where I receive money, so that it lands where I want it.
19. As a customer, I want to remove a linked account, so that Payzo can no longer use it.
20. As a customer, I want to see my real bank balance if my bank can show it, so that I know what I can spend.
21. As a customer, I want to hide my balance, so that people next to me can't read it.
22. As a customer who hasn't linked a bank yet, I want to look around the app and see what to do next, so that I understand it before connecting my account.
23. As a person trying Payzo during the test period, I want to open a test bank account with test money in one tap, so that I can try everything safely.
24. As a person trying Payzo during the test period, I want every screen to say "test money", so that I never confuse it with real money.

### Sending money

25. As a customer, I want to send lira to a phone number, so that I can pay people from my contacts.
26. As a customer, I want to send to a Payzo name such as sara@payzo, so that people don't have to share their phone number.
27. As a customer, I want to send to any bank account number, so that I can pay people who aren't on Payzo.
28. As a customer, I want to see the recipient's full name before I approve, or be told that it can't be checked, so that I don't pay the wrong person.
29. As a customer, I want to see "not on Payzo yet" and share an invite when a number has no account, so that I know what to do next.
30. As a customer, I want to choose which linked account to pay from, so that I control where the money leaves.
31. As a customer, I want to see the amount, the recipient and any fee in large type before I approve, so that nothing surprises me.
32. As a customer, I want to approve each payment with Face ID or fingerprint, so that only I can spend my money.
33. As a customer, I want to use my PIN when Face ID doesn't work, so that I'm never stuck.
34. As a customer, I want to see "sent" as soon as the money arrives, so that I can show the other person.
35. As a customer whose internet drops during a payment, I want to reopen the app and see whether it was sent, so that I never pay twice by accident.
36. As a customer, I want to see "checking with the banks" when a payment has no answer yet, so that I know not to send it again.
37. As a customer, I want my money back automatically if the other bank can't accept it, so that I don't have to chase anyone.
38. As a customer, I want to add a short note to a payment, so that we both remember what it was for.
39. As a customer, I want to see how much of my daily and monthly limit is left, so that I can plan a larger payment.
40. As a customer, I want to ask for higher limits, so that I can make larger payments after a review.

### Receiving, requesting and fixing mistakes

41. As a customer, I want a personal QR code, so that someone can pay me without typing my number.
42. As a customer, I want a notification when money arrives, so that I don't have to keep checking.
43. As a customer, I want to choose my own Payzo name, so that I have an easy address to share.
44. As a customer, I want to request an amount from someone, so that they can pay me in one tap.
45. As a customer, I want to accept or refuse a request, so that nobody can take money without my approval.
46. As a customer, I want to block someone who keeps sending me requests, so that I'm not harassed.
47. As a customer who paid the wrong person, I want to tap "Ask for it back", so that they can return it easily.
48. As a customer asked to give money back, I want to see the original payment, so that I can decide fairly.

### Paying shops

49. As a customer, I want to scan a shop's QR code, so that I can pay without cash.
50. As a customer, I want the amount filled in when the shop set it, so that I only have to approve.
51. As a customer, I want to see the shop's name before I approve, so that I know I'm paying the right shop.
52. As a customer, I want a damaged or expired QR code to be refused with a clear message, so that I don't pay by mistake.
53. As a customer, I want refunds to arrive in the bank account I paid from, so that I don't have to do anything.

### History and records

54. As a customer, I want to see all my Payzo payments with their status, so that I know where my money went.
55. As a customer, I want to search and filter my history, so that I can find an old payment.
56. As a customer, I want to share a receipt, so that I can prove I paid.
57. As a customer, I want a monthly PDF statement of my Payzo payments, so that I can keep records.

### Staying in control

58. As a customer, I want to freeze my own account from the app, so that I can stop payments immediately if something is wrong.
59. As a customer, I want to lift my own freeze by proving who I am again, so that I don't have to wait for staff.
60. As a customer who forgot my PIN, I want to set a new one with a phone code and an approval at my bank, so that I can get back in safely.
61. As a customer who lost my number, I want to update it at my bank and then link again, so that I keep my account.
62. As a customer, I want sending limits to stay low for 24 hours after I recover my account or change phone, so that a thief can't empty my bank account.
63. As a customer, I want to change my PIN, language, digits, theme and notifications, so that the app suits me.
64. As a customer, I want to close my account and have my personal data deleted as soon as the law allows it, so that I can leave cleanly.
65. As an Arabic speaker, I want the app in clear Arabic, laid out right to left, so that it feels natural.
66. As an English speaker, I want to switch to English, so that I can use the app comfortably.
67. As a customer using a screen reader or large text, I want every screen to work with it, so that I can pay independently.
68. As a customer with a cheap phone and slow internet, I want the app to open fast, so that I can pay without waiting.

### Shop owners and cashiers

69. As a shop owner, I want Payzo staff to set up my shop, so that customers can trust it's real.
70. As a shop owner, I want to link the shop's bank account on the bank's own page, so that payments go straight there.
71. As a shop owner, I want a printed QR code for the till, so that customers can pay any time.
72. As a cashier, I want to enter an amount and show a QR code for it, so that the customer can't type the wrong amount.
73. As a cashier, I want to see the payment arrive live, so that I can hand over the goods.
74. As a shop owner, I want to invite and remove cashiers, so that each person has their own login.
75. As a cashier, I want to see the shop's payments but not its bank balance or the owner's personal account, so that I only see what I need.
76. As a shop owner, I want to refund all or part of a payment, so that I can fix a sale.
77. As a shop owner, I want to see today's sales and past days, so that I can check them against my till.
78. As a shop owner, I want one clear monthly statement of the 0.5% fee, so that I know what I'm paying and why.
79. As a shop owner, I want to approve once that Payzo collects the monthly fee from the shop's bank account, so that I don't have to pay it by hand.

### Staff

80. As a staff member, I want to sign in with a second factor, so that a stolen password isn't enough.
81. As a support agent, I want to find a customer by phone number and see their payments' status, so that I can answer their question.
82. As a support agent, I want personal details masked until I give a reason to see them, so that customers' privacy is protected.
83. As any staff member, I want to freeze an account immediately, so that I can stop fraud in progress.
84. As a fraud specialist, I want unfreezing to need a second person, so that nobody can be pressured into it alone.
85. As a fraud specialist, I want to ask a bank to recall a payment after a second person approves, so that a victim has a chance of getting the money back.
86. As a fraud specialist, I want to see unusual activity, such as many name lookups or many new recipients, so that I can look into it early.
87. As a finance specialist, I want payments without a final answer to become cases, so that none is forgotten.
88. As a finance specialist, I want each night's check against the banks' statements to list every difference, so that I can fix it the next morning.
89. As a finance specialist, I want failed fee collections to become cases, so that I can follow up with the shop.
90. As an admin, I want to create shops and change limits and fees, with a second person approving, so that one person can't change the rules alone.
91. As an admin, I want to invite staff and choose their role, so that each person can do only their job.
92. As an admin, I want a record of every staff action that can't be changed without being noticed, so that I can trust it in an investigation.

### Running and building Payzo

93. As the operator, I want a daily cap on spending for sign-up codes, so that bots can't run up the bill.
94. As the operator, I want an alert when payments get stuck, a bank stops answering or the nightly check finds a difference, so that I can act quickly.
95. As the operator, I want to follow one payment from the tap to the bank and back, so that I can find what went wrong.
96. As the operator, I want to release to production only from a version tag that I approve, so that nothing goes live by accident.
97. As a bank's technical team, I want Payzo to use standard bank messages and pass one published set of checks, so that connecting is predictable.
98. As a developer, I want to run everything on my computer with one command and no outside accounts, so that I can start quickly.
99. As the owner, who is also learning, I want a short plain-language explanation with each finished ticket, so that I can explain every part myself.

## Words

- **Customer:** a person with a Payzo account. **Shop:** a business created by staff, with one **owner** and any number of **cashiers**. **Staff:** people who work in the dashboard.
- **Linked account:** a bank account a customer or shop has connected. **Receiving account:** the linked account where a customer gets money.
- **Payment intent:** a payment that has been prepared and shown, but not approved. **Payment:** an approved intent and everything that follows.
- **Request:** asking someone for money. **Refund:** a shop returning money. **Recall:** asking a bank to return money because of fraud.
- **Bank connection:** the one interface through which Payzo talks to any bank or bank network. **Gateway:** our program that a bank can run beside its own system, so that it can be connected. **Test bank:** our gateway with a simulated bank behind it.
- **Settled:** a payment that has left the payer's bank, while nobody has confirmed that it arrived. It is never called "Sent".
- **Case:** something staff have to look at, such as a payment without an answer.

People read "lira" and "your bank balance", never words that suggest Payzo holds money.

## What Payzo is

- Payzo never holds money and stores no balances. A balance is read live from the bank, shown and forgotten.
- Lira only (`SYP`), in new lira. How amounts are written and counted is in `docs/agents/money.md`.
- Sign-up is open to anyone aged 18 or over with a Syrian (+963) number, one account for each number and for each person at a bank (see "Banks"). The person confirms their age, and the bank's answer is checked too if it shares one. The allowed country is a setting. What the person agrees to first is under "Names and privacy".

## How it is built

- One server on ASP.NET Core, split into modules: **Accounts** (sign-up, PIN, passkeys, phones, freezing), **Banks** (linking, balances, bank connections, messages from banks), **Payments** (intents, payments, requests, refunds, QR codes, limits), **Ledger**, **Shops** (shops, cashiers, fee statements), **Admin** (cases, approvals, audit log) and **Notifications** (what people are told, on which phones and by email).
- PostgreSQL with row-level security, Redis, and Kafka with a transactional outbox from a widely used library. The server keeps no state in memory, so several copies run at once.
- One background worker publishes events and sends notifications and emails (ADR 0011). A nightly job checks the banks' statements.
- Three installable web apps in React share one design system: **Payzo**, **Payzo Business** and the **staff dashboard**. Each app and its API share one web address, so there are no cross-site requests.
- Standards and ready-made tools come before our own code: `docs/agents/standards.md`. How we write code and tests: `docs/agents/engineering.md`.

## Signing in, unlocking and approving

**Sessions.** Customers sign in through ASP.NET Core Identity. The browser holds only a random session id, in a cookie that no script can read. The session is on the server and ends after 30 days without use, or after 90 days at most. Signing out ends it at once on every copy of the server. Staff sign in through Keycloak with a second factor.

**The lock.** The app locks after 5 minutes idle. The server enforces this: it gives no new access until the person unlocks again.

**Face ID and fingerprint** are passkeys ([Web Authentication](https://www.w3.org/TR/webauthn-3/)). The face never leaves the phone: the phone signs a one-time challenge from our server, and the server checks the signature.

- Each phone has its own passkey, made after sign-up or later in Me, and it can be removed there.
- The phone must check the person each time (`userVerification: "required"`).
- A web page can't ask for Face ID by itself. So the lock screen has one **Unlock** button, with the PIN below it.
- Synced passkeys may always report a usage counter of zero. A counter that stays at zero is no reason to refuse.
- Identity's own passkeys do signing in and unlocking. [Microsoft limits them to that](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/passkeys/), so **fido2-net-lib** checks the approval of payments.
- Browsers can show the amount in a window of their own (Secure Payment Confirmation), but [Safari can't](https://caniuse.com/wf-secure-payment-confirmation). So our own screen shows it.
- The PIN always works instead, and the app never requires Face ID.

**What needs a fresh approval,** with Face ID, a fingerprint or the PIN: every payment and refund, changing the PIN, adding or removing a passkey, phone or bank account, and choosing the account where money arrives. Lifting a freeze needs more (see "Staff and control").

**Wrong PINs.** Five wrong tries lock payments until the PIN is reset. Signing in pauses too (ADR 0003).

**A PIN of six digits is weaker than NIST asks for,** which is [eight characters](https://pages.nist.gov/800-63-4/sp800-63b/authenticators). We accept that, so that people can type it at a till. What makes up for it: five tries, a code or a known phone as well, an approval for each payment, and low limits after a new phone. The stored PIN is hashed, then encrypted with a key the database doesn't have (ADR 0002).

## Getting back in

- **Forgot PIN:** a phone code, and approving again at the bank. Only somebody who has **never** linked a bank needs nothing but the code. Whoever has removed all their accounts still needs a bank that knew them before: otherwise the SIM card would be enough to see their name and their payments. With several banks, it is the one of the account that receives money.
- **Not every bank can give this approval on a page.** Where it can't, the person visits the branch (ADR 0008). The same counts for a lost number and for lifting a freeze.
- **New phone, same number:** a phone code and the PIN.
- **Lost number:** the person changes it at the bank, then signs up with the new number and links the same bank. Payzo recognises the person and moves their account to the new number.
- After any of these, other phones are signed out, an alert is sent, and sending is limited to 5,000 lira a day for 24 hours.

## Codes and messages

- Only a Telegram or SMS code can prove a phone number, never an email. During the test period only Telegram is switched on. SMS is built and tested, but off.
- Codes have 6 digits, last 5 minutes and allow 5 tries. A bot check, limits per number and per device, and a daily spending cap protect against abuse.
- Email is optional and used only for receipts, and later perhaps for alerts. An address counts once its owner has typed the code that went there (ADR 0011).
- Notifications go out from the background worker, so a slow provider never delays a payment.
- On an iPhone, notifications only work after the person added the app to the home screen.

## Banks

- The bank connection is the most important interface in the system: small, and hiding everything specific to a bank. It can start and finish linking, read a balance, find the name for an account number, send a payment, report its status, ask for a recall, collect an agreed fee, and fetch the bank's report on Payzo's payments. Not every bank can do all of it. Each connection says what it can do, the app offers only that, and says what is missing. ADR 0004 says what a connection speaks, and ADR 0008 how a bank gets one.
- Linking always happens on the bank's own page. The bank returns a reference to the account, the holder's name, whether the phone number matches, and a stable reference for the person. Payzo keeps a keyed hash of that last one, so that a person at one bank has only one account. Two banks can't tell us that two people are the same, so somebody with two numbers and two banks can have two (ABUSE-11 in the threat model). We don't collect national numbers to prevent it. The holder's name stays with its account: others see the name of the account where they send money, or from which they get it.
- With every bank that is used for payments, an instruction is safe to repeat: sending it twice moves money once. A bank where that isn't sure isn't used for payments. Payzo sends an instruction only in the first minutes after the approval, and after that only asks what became of it.
- Real banks can connect through our gateway, through an interface of their own, or through a network. No public technical documents were found for any of the networks, so nothing in the design may depend on one.

**The test bank** is a service of its own that behaves like at least two different banks, so payments between banks can be shown. The names are clearly invented and never look like a real bank. It has its own linking page, one-tap test accounts with test money, live messages and daily statements.

It can be told to be slow, refuse a payment, fail to credit the other side and return the money, not answer, repeat or reorder messages, and put a wrong line in a statement. **These controls exist only locally, in automated tests and on staging, never for the public.**

## How a payment works

1. The app creates a payment intent with the payer's account, the recipient, the amount and any fee. The server keeps it for 2 minutes, with a challenge that works once and is made for exactly this payment (ADR 0004).
2. The app shows the amount, the recipient and the fee in large type. Face ID or fingerprint signs the challenge, or the PIN approves the same intent.
3. The server checks that the approval belongs to exactly this intent and that nothing changed. Approving it again returns the first result.
4. The payment is sent to the bank, and ends as **completed**, **refused** (no money left the account) or **returned** (money left and all of it came back). Without a clear answer it shows as **checking**. If the money left but nobody confirms that it arrived, the app says exactly that: it has left your bank, and the other bank is adding it (**settled** in ADR 0005). "Sent" is only for money that arrived.
5. While a payment is on its way or checking, the server keeps asking, and the app blocks a second payment of the same amount to the same person. After 15 minutes a payment that is still checking also becomes a case. Payzo never guesses the result: only the bank's answer ends a payment. Where that can't, two staff members copy the ending from a document of the bank that says it is the end. Only they can set another ending, **stopped**: the money left, and not all of it arrived or came back.

Refunds and paid requests use intents too. There are no offline payments. The steps, the bank's answers and the ledger are in ADR 0005, and the rules for code in `docs/agents/money.md`.

## Names and privacy

- **Before signing up,** the app says in plain words what Payzo stores, that the test's servers are in Belgium, and who else sees something: Telegram gets the number and the code, and the email service the address and what we write. Whoever pays a person sees their full name. The person agrees with a tap of its own. Payzo keeps when they agreed and to which text. Closing the account takes it back.
- **What Law 12 of 2024 on personal data says,** for whoever builds something with it ([text](https://www.bunud.ai/sy/laws/personal-data-protection-law)): data about money is sensitive data (article 1). Handling personal data needs a licence or permit from the data protection authority, and sensitive data also the person's written and express consent (articles 5, 6 and 13). Taking data out of the country needs a licence too, with exceptions if the person clearly agrees, for example for a contract in their interest (article 15). Whoever handles it from outside Syria names a representative there (articles 5 and 6).
- Only customers with a linked bank can look up a recipient. They see the full name, as the bank of the recipient's receiving account has it, or "not on Payzo yet" with an invite. Each person can look up at most 20 new people a day (a setting), so that nobody collects the names behind phone numbers. Whoever scans a QR code has it from its owner, so that doesn't count here: it has a limit of its own.
- Names, phone numbers, bank account numbers, emails, notes and the banks' messages are encrypted in the database. A keyed hash finds a phone number without storing it in plain text (ADR 0002).
- Each side of a payment has its own record, visible only to that person, and the database itself enforces this (ADR 0001). Neither side sees the other's bank details.
- An account can be closed when no payment is sending or checking. What happens then depends on whether the money is real, and the app says which of the two counts before the person confirms:
  - **During the test,** personal data is deleted, and payment records are kept without a name. Two things stay for a while: backups forget the account after 30 days (ADR 0007), and the banks' signed messages, which are proof and have names in them, stay encrypted for a fixed time (ADR 0010, #61).
  - **With real money,** the data of customers and their payments has to be kept for at least five years after they leave ([Decision 1124](https://cb.gov.sy/legislation/2188), article 27c). So it is locked, not deleted. Only the customer, the central bank or a court may see it (article 27b). It is deleted when the time is over, unless another law asks for longer.

## Limits and fees

- A customer can send 50,000 lira a day and 300,000 a month, counted in Damascus time. Of a day's 50,000, at most 5,000 can go to accounts whose name can't be checked. Staff can raise the limits for one person after a review. The bank's own limits also apply.
- Sending is free. Shops pay 0.5% of completed payments, collected once a month from the shop's linked account with the owner's permission, with an itemised statement. A refund, or money that a bank sends back, cancels the matching part.
- **The law limits fees** ([Decision 828](https://cb.gov.sy/legislation/2213) of 29 November 2026):
  - For paying a shop, all commissions together are at most 1% of the bill, and everybody who takes part shares them: the banks, a network and Payzo. So our 0.5% has to fit inside. The decision doesn't say who pays them. With us it is the shop.
  - Between people, up to 25,000 lira is free. Above that it is at most 0.5%. Payzo takes nothing for either, but a bank might, and the app shows every fee before the person approves.
  - Asking for a balance through another company may cost up to 50 lira. So the app doesn't ask while the balance is hidden.

## QR codes and requests

- QR codes follow the EMVCo format used by real payment QR codes, with a checksum. They contain an opaque id, never a name, a phone number or a bank account (ADR 0012).
- Customers have a personal code. Whoever scans it sees the full name before the amount. Shops have a printed code without an amount, and a code with an amount that lasts 10 minutes.
- A money request lasts 7 days.

## Shops

Only the owner can refund. Cashiers can take payments and see the shop's payments, not its bank balance.

## Staff and control

- There are four roles: support, fraud, finance and admin.
- Any staff member can freeze an account alone. These need a second person: unfreezing, recalls, raising limits, changing limits or fees, creating a shop or changing its bank account, ending a stuck payment, and correcting the ledger. Nobody can approve their own request.
- Freezing stops the person using Payzo. It does not affect their bank account. A customer who froze their own account can lift it with a phone code and an approval at the bank. A freeze by staff always needs two staff members.
- Payzo can't take money back from a bank account. For fraud, it asks the bank for a recall and records the bank's decision.
- Every night each bank's report on Payzo's payments is compared with the ledger, and each difference becomes a case.
- Every staff action and payment decision goes into an audit log in which a missing or edited record is noticed (ADR 0006).

## Brand and design

The owner chose this look on 22 December 2026, after many sketches. How it was drawn, with every size and movement, is in `docs/brand/new-look/build-the-mix.md`. The exact values are in `web/packages/ui/src/tokens.css`, the logo's rules in `docs/brand`, and the rules for building screens under "Look" in `docs/agents/engineering.md`.

- **Light blue leads,** in soft light: the ground, the cards, the fields and the keys. In the dark version, night blue takes its place. Night blue also carries the words and the bar at the bottom.
- **Orange is the one signal.** It marks one thing on a screen, the main action or the one fact that counts, and is never decoration. Only the page after sending is filled with it. Scan is always orange, and so is one part of the logo: the dot where it is flat, and the ز where it is in 3D.
- **The logo is زو,** the last two letters of بايزو: two people, and the dot that goes from one to the other. The app's icon stays orange, so that people find it.
- **Everything round means something at first sight,** such as Scan, a digit of a PIN, or money. No letter stands in a circle, and nobody has a picture or a colour: people are their full names.
- **Flat,** almost without shadows. Only the logo is in 3D, on the first screen and on Home.
- **Readex Pro is the only typeface,** in two weights.
- **Rich through space,** very large type, light and small movements, and calm all the same.
- **The test bank** has another look, so that nobody takes the bank's page for one of ours.

What holds for every screen:

- **The name:** Payzo, بايزو. It is close to Payz, a European payment service, and Payzah, a payment app in Kuwait. So a trademark check comes before real money.
- **Clean and calm:** space, one large number or line, one main action on a screen, simple lists, almost no decoration. Revolut first, then Wise and Monzo, show the spirit. None of their names, logos, colours, pictures or screens are copied.
- **Arabic first,** right to left, and English. Digits are 123 by default, and ١٢٣ as a setting.
- **Short, friendly words** in clear Arabic. Every error says what to do next.
- **For everybody:** contrast of WCAG 2.2 AA, things to tap at least 44 px high, little motion, and none for people who switch it off.
- **Colours for success, warning and danger** only say that, and never decorate.

## Running it

- **Belgium is only for test money.** With real money, data centres, customer data and backups have to be in Syria ([Decision 1124](https://cb.gov.sy/legislation/2188) of 18 August 2026, articles 27b and 31h, and the central bank's [security rules](https://cb.gov.sy/guides/2/22), article 35d). Exceptions need an approval first. The second site has to be in Syria as well, away from the first (article 22b of those rules). So Payzo may not need anything that only Google has.
- Until then: Google Cloud in Belgium (`europe-west1`), defined as code, with separate staging and production. Merging deploys to staging, and a version tag deploys to production after the owner's approval.
- The target is about $140 a month: production always on, staging on only when needed, and one combined background worker. The Google free trial starts only when there is something ready to deploy.
- The smallest database size allows only about 25 connections, so use the next size up and keep connection pools small.
- Kafka runs on one small server during the test period and on several before real money. If it stops, payments continue and notifications arrive late.
- Backups, and how we come back after a disaster: ADR 0007.
- Production opens on a Payzo web address bought before public sign-up, because passkeys, the installed app and notifications are tied to it. Staging uses a domain the owner already has.
- Tracing, metrics and logs have personal data removed before anything leaves the server.

## Security

- `docs/security/threat-model.md` says what could go wrong, what stops it, and what nothing stops yet.
- With real money, AI agents may not work in the live payment system, and customers' data may not go to AI services abroad (the central bank's [security rules](https://cb.gov.sy/guides/2/22), article 36).
- `docs/security/asvs.md` is the checklist: OWASP ASVS 5.0, with MASVS as a cross-check.
- Changes to sign-in, money, keys, migrations and workflows get a security review of their own before they are merged.

## Testing

A good test does something a customer, shop, staff member or bank could do, and checks what they would see. It doesn't check how the code works inside. Where tests live and how they are written is in `docs/agents/engineering.md`.

**The server tests must cover:**

- **Payments:** every ending (completed, refused, returned, stopped) and checking, approving twice, a lost connection, and bank messages that arrive twice, late or in the wrong order.
- **Approvals:** a changed amount or recipient, an expired or used challenge, someone else's passkey, and a locked PIN.
- **Limits:** 50 payments approved at the same moment by one customer never go over the limit.
- **Privacy:** a database query with no filter returns only the current customer's records, and sign-in gives the same answer for known and unknown numbers.
- **Ledger and nightly check:** every entry adds up to zero, records can't be edited, and a planted difference is found.
- **Staff:** each role can do only its job, nobody approves their own request, and an edited audit record is noticed.

**In a browser,** on phone-sized Chrome and Safari engines, in Arabic and English, with accessibility checks: sign up, link a bank, send, request, pay a shop, refund, recover an account, and handle a staff case. Automated Face ID runs in Chrome; the Safari runs use the PIN.

**Bank connections:** one shared set of tests describes how any bank connection must behave. The test bank passes it now, and every real bank must pass it before going live.

**On every change:** type and format checks, contrast and right-to-left rules, app size, a check that the apps match the API, and security scans. Install and offline behaviour have their own browser tests.

**After each deploy** a short smoke test runs; on production it only reads.

**By hand before each production release:** [a short checklist](checks-by-hand.md) on a real iPhone and a real Android phone, because Face ID and the installed iPhone app can't be fully automated.

## Not part of this

- Holding balances, topping up and withdrawing. Cash and cash agents.
- Dollars or any other currency, and exchange.
- Paying with credit cards, or typing card details into Payzo.
- ID photos, selfies and liveness checks.
- Phone numbers outside Syria, and international transfers.
- Bill payments, mobile top-up, salaries and scheduled payments.
- Paying by tapping the phone (NFC). Safari has no Web NFC.
- Native App Store and Google Play apps.
- Connecting a specific real bank or national network. The interface, the shared checks and the test bank are in scope; the connection itself needs that bank's cooperation.

## What real money waits for

These depend on others. We aren't lawyers, and we read Decision 1124 and Law 12 in a copy of their text. So **a lawyer in Syria has to confirm everything here that is about the law.**

- **A licence, or a partner that has one.** Starting payments and showing account information are payment services (Decision 1124, article 4), and nobody may offer them without a licence or an approval (article 8a). Every transfer has to run through a licensed or approved system (article 8h). Licensed companies may not connect with one that has no licence (article 31c).
- **Questions for the lawyer:**
  - Which permit does Payzo need to handle personal data, and is a tap in the app the written consent that Law 12 asks for (articles 5, 6, 13, 15 and 37)?
  - Only the customer, the central bank or a court may get customers' data (Decision 1124, article 27b). May codes then go through Telegram, and emails through a service abroad? And may the payer see the recipient's full name before approving?
  - How do the five years of article 27c fit with Law 12, which wants data deleted once it has served its purpose (articles 5 and 40)?
  - Do our electronic signatures count as proof? Are the amounts in Decision 828 in new lira? Does a test with test money need an approval?
- **The sandbox.** The central bank may allow tests of new services under its supervision (Decision 1124, article 7). We found no rules on how to take part.
- **Paying from an account at another bank.** The central bank decides how an app gets that permission (article 1, "payment permits"). We found no rules for it yet.
- **The national instant payment system.** It is planned, in a [World Bank project](https://documents1.worldbank.org/curated/en/099072026120080439/pdf/BOSIB-0c2d7f18-ae65-43ff-9b99-6f000d4b5a68.pdf) that is expected to end in October 2031. Until it exists, payments between banks can take longer, and "sent in a few seconds" isn't a promise we can make everywhere.

## Before real money

- The list above is answered, and a bank or a network agrees to connect.
- Servers, data, backups and a hardware module for the keys in Syria (ADR 0004).
- Checking recipients against sanctions lists, if it applies. ADR 0005 says where that belongs.
- An outside security review, and a trademark check on the name.
- A Kafka that survives the loss of a server, and a new look at what a disaster may cost and at how the keys for customers' data are kept (ADR 0007).
- A new, empty database. Test accounts and test payments never carry over.

## Numbers that are settings

These were filled in while writing and can change: 5,000 lira a day for 24 hours after a recovery or new phone, 5,000 lira a day to accounts whose name can't be checked, 15 minutes until an unanswered payment is a case (each bank connection has its own times), 10 minutes for a shop's code with an amount, 7 days for a request. Limits and the fee are settings too.
