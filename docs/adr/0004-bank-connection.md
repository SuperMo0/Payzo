# Every bank is reached in one way, built from public standards

Everything Payzo does with money goes through one small interface in the `Banks` module, and nothing outside it knows which bank is behind it. Three standards do the work: **ISO 20022** for the messages, **FAPI 2.0** for linking an account, and **JWT** for signatures. The test bank speaks the same three, so a real bank changes one connection and nothing else.

How a real bank can connect, for example with our gateway, and what happens where it can do less, is in ADR 0008.

## The messages

Payzo isn't a bank, so it uses the messages between a customer and a bank (`pain`, `camt`), not those between banks (`pacs`).

| What Payzo does | Messages |
|---|---|
| Send a payment, or collect the monthly shop fee | `pain.001` |
| Hear how it went | `pain.002` |
| Ask how a payment stands | A question of our own, then `pain.002` and `camt.052` |
| Hear by itself that something happened to a payment | `camt.054`, `pain.002` |
| Ask for a recall, and get the answer | `camt.055`, then `camt.029` |
| Read a balance | `camt.060`, then `camt.052` |
| Find the name for an account number (see below) | `acmt.023`, then `acmt.024` |
| Compare with the bank's books | `camt.053` for a finished day, `camt.052` for today |

- **Asking how a payment stands.** We found no ISO message for a customer who asks that (`pacs.028` is between banks). So our question is a signed JWT with the payment's two references. The bank's signed answer has the status now and the lines it booked for this payment, or says that it doesn't know the reference. It names the question's `jti`, and counts only as the reply to that question. Both are JSON (`src/BankMessages/PaymentQuestions.cs`), and the answer has the two ISO messages in it as text.
- **An HTTP status never says how a payment ended,** whatever it is. Something between us and the bank can send one, and the bank itself can fail after it has booked. So everything but the signed answer to our question is "we don't know".
- **The bank's books** come as one report for each bank, with only the lines of Payzo's payments, never a customer's whole statement.
- **A bank can also speak first,** but that is only a hint (see below). A message about a payment we don't know opens a case.
- The bank sends the full name, because the payer sees it before approving. Payzo stores it only with a payment. (The name of a customer comes with the link of their account, and stays with it: see below.) A bank may send only a part of it, and then the app shows that.
- Messages are checked against ISO's schemas, with DTDs and external entities off. We use one version of each (`IsoMessages`). They become settings when a bank needs another one.
- **An answer about a payment has no balance in it.** ISO allows one there (`Bal` in `camt.052`). But Payzo keeps these answers as proof (ADR 0010), and never stores a balance. So no connection may send one, and #59 looks for it before a bank is used.
- Only the connection turns ISO's decimal amounts into our hundredths and back.
- **The new lira has the same code as the old one,** `SYP`, and is worth 100 of them. So the shared checks (#59) send a known amount and read it back, to find a bank that still counts in the old one.

## The references, and what Payzo relies on

- **`EndToEndId`** is the payment's id, without hyphens, because the field holds 35 characters.
- **`UETR`** follows the payment from bank to bank. ISO wants a UUID of version 4, so it is a second id. It is certain as soon as the payment is prepared, because a phone signs it too (see below).

ADR 0005 says when Payzo sends, sends again and asks. That is only safe if these rules hold, so a connection without one of them isn't used for payments. The test bank keeps all of them:

1. **A repeat moves no money.** It has known references and the same content: payer's account, recipient's account and bank, amount and currency. The message's id, its dates and its `jti` are new each time and don't count. With other content the bank refuses it.
2. **It knows an instruction before it confirms or starts it,** so it never says "I don't know it" about money that is about to move.
3. **It checks the time limit when it starts,** not only on arrival. What ran out in its queue is never carried out.
4. **It remembers a payment for at least 90 days.**
5. **Status and lines in an answer are from the same moment.**
6. **A final status stays:** `ACCC`, and `RJCT` or `CANC` unless it is about a repeat.
7. **A line can be recognised.** It has one reference of the bank (`AcctSvcrRef`), the same in every message, answer and report. And it carries our references, also when it is money that comes back.

## Linking an account

Payzo is an OAuth client that keeps to the [FAPI 2.0 Security Profile](https://openid.net/specs/fapi-security-profile-2_0-final.html):

1. The person approves it with Face ID, a fingerprint or the PIN, so that nobody links their own account on somebody else's open phone. Payzo's server sends the request straight to the bank (RFC 9126), and the browser carries only a random reference to it.
2. The person signs in and approves on the bank's page.
3. The browser comes back with a code that works once, for a minute. Payzo checks that this person started this link and that the answer came from this bank (`iss`, RFC 9207), and swaps the code with its PKCE secret (RFC 7636).
4. Payzo proves with its certificate who it is (mutual TLS, RFC 8705). The bank's tokens only work together with it, so a stolen one is useless.
5. Payzo reads the bank's stable reference for the person (`sub` in [OpenID Connect](https://openid.net/specs/openid-connect-core-1_0.html)), the name and the account. It asks the bank whether the person's phone number matches, and gets yes or no.

**The way back leads to a page of the app,** because our session cookie doesn't come along from another site. The page takes the answer out of its address before anything else can read it, and sends it to the server. If the app is locked by then, it keeps the answer in memory until the person has unlocked it. Each connection has a page of its own, and the answer counts once, for the same customer in the same browser.

**The phone number goes along with the pushed request** (`login_hint` in OpenID Connect), so that the bank's sign-in doesn't have to ask for it. It stays at the gateway for about a day, encrypted: what has ended is deleted every hour once it is a day old.

**Payzo's certificate has an RSA key** and is signed by itself. OpenIddict can't read one with an elliptic key back from its table of clients (7.10.1, with Microsoft.IdentityModel 8.23).

**One account per person holds only within a bank.** Each bank has its own `sub`, so two banks can't tell us that two people are the same. Payzo can only make sure that a phone number has one account, and a person at one bank too. What somebody with two numbers gains is in the threat model (ABUSE-11).

Three permissions are asked for separately: reading the account, sending payments, and collecting the shop fee. The bank's tokens, the account numbers and the names are encrypted as in ADR 0002, and tied to their customer or shop and to their account. A linked account that somebody moves to another customer in the database is useless there.

**Each linked account has the name that its own bank has for the owner,** new each time it is linked. Others see the name of the account where their money goes, or from which it comes, and never one from another bank. Two banks can't tell us that two people are the same, so the accounts of a couple with one phone number can end up in one Payzo account. Then the name goes with the money: if it arrives in her account, payers read her name. The person sees each name in Me, and before they choose where money arrives. `customers.name`, the name from somebody's first bank, is there only for the version of the server before this one. An account that this version linked has no name of its own, and can't be used until its owner links it again.

**A permission that Payzo doesn't use goes back to the bank** (RFC 7009), and nobody waits for a bank that is silent. There are three kinds, and all of them wait in `unused_permissions` until the bank has heard it:

- **Of an account that was removed.** The account is gone for the person at once, and in the same step its token moves there.
- **The one from before, when an account is linked again.** It moves there in the step that saves the new one.
- **A new one.** It is there from the moment in which the bank gives it, and the step that links the account takes it out. So it goes back whatever happens in between: Payzo refuses the link, the bank says nothing more, or our server stops.

A waiting token is encrypted for its new place, and the row has no word about whose it was. The server's log says to the millisecond who removed which account, so the row has a random id and only the day. The two together can still tell whose it was if only one person gave up a permission at that bank on that day. And for the first two hours or so, the time of the next try gives the moment away to a few minutes.

Payzo tries again after one or two minutes, then waits a minute, two, four and so on, at most an hour. Once the bank has heard it, the token is deleted. If a bank stays silent for a year, the permission has ended by itself, and the token is deleted then.

**Which person of the bank the customer is, Payzo still remembers after a removal** (`bank_customers`), for two reasons: nobody else can link their account in this person's place, and a phone code alone never gives them a new PIN (ADR 0003).

**Exactly one account receives money,** and the database holds that with keys, so that no mistake in our code can leave somebody with two or none (the migration `AddReceivingAccounts`). An administrator can still change which one, but only to another account of the same person. The audit log says each time when the person themselves changed it (ADR 0006).

**That one can be of no use any more,** for example because its bank has left the settings, or because Payzo sends no money to that bank now (ADR 0008). Then nobody can pay this person, and the app says so on Home and in Me. They choose another account that can get money, or link one: money arrives in whatever they link while it arrives nowhere else, if it can arrive there. Payzo never chooses by itself among accounts that somebody has already, because the name that payers see goes with it. So whoever removes that account has to say which other one takes its place. If the bank comes back before they have chosen, money arrives where it did before.

**Only if none of the others can get money,** nobody has to say it. The database wants one of them in that place all the same, and notes that nobody has chosen it (`is_chosen`). So money arrives nowhere until the person chooses, also when the bank of one of them is back.

**An account at a bank that has left the settings isn't shown and can't be removed.** Payzo doesn't know the bank's name then, and has no way to tell it that the permission is over. So whoever takes a bank out of the settings for good first gives all its permissions back and deletes its accounts, while the bank can still be reached, and tells the people. The first ticket that takes a bank away builds that.

**For asking how a payment stands, Payzo has a token of its own.** The person's token would be the wrong one: they can end the link while a payment is on its way, and then nobody could ask any more whether the money has left. So the gateway gives Payzo a token that stands for no person (OAuth's client credentials, RFC 6749, section 4.4). It is kept narrow:

- It has one permission, `payment-status`, and opens one address. It reads no balance and no name, and moves no money. For names there is another one, and no token has both. A person's token doesn't open that address, and no person can give this permission.
- It answers only about payments that this partner has sent, and only if both references are right. So it names no account number that the partner didn't write itself. For everything else the answer is "I don't know it", the same for a reference that never was and for one of another partner.
- Like every token it is bound to Payzo's certificate and lasts for five minutes, and each question is signed as well.
- The gateway's log and Payzo's say each time which of the two kinds of token was used.

The recipient's bank answers in the same way what arrived. Our gateway knows a payment there only if it was sent through the same gateway, as with the two test banks. A bank with a gateway of its own never saw the order. What it needs to be sure who is asking comes with the first such bank (#59).

**Whose account a number is, Payzo asks with a second token of its own.** Somebody types the number of an account at any bank, and has to see the name before they pay. No token of a person fits: the payer's own bank is often another one, and the owner may never have heard of Payzo. So the gateway has one more permission, `account-name`, for a token that stands for no person either.

- It opens one address, `/account-name`, which says whose account it is, or that there is none, and nothing else about it. It never comes together with `payment-status`, no person can give it, and it is bound to Payzo's certificate and lasts for five minutes, like the others.
- **The question** is an `acmt.023` about exactly one account, with its number and its bank and nothing else. Whatever says more is refused, also a name: "true" in the answer means to ISO that all of the question is right, and whether a certain person has an account there is nobody's business. An IBAN is refused too, because no account in Syria has one.
- **The answer** is an `acmt.024` with three ways to end:

| The bank | `Vrfctn` | And |
|---|---|---|
| says the name | `true` | `UpdtdPtyAndAcctId/Pty/Nm` |
| has the account, and doesn't tell the name | `true` | nothing: no name, and no reason, because ISO has reasons only for what is wrong |
| has no such account | `false` | `Rsn/Cd` is `AC01` |

An example. Somebody types the number 402915837261 at the bank `jasmine`:

```xml
<Document xmlns="urn:iso:std:iso:20022:tech:xsd:acmt.023.001.04">
  <IdVrfctnReq>
    <Assgnmt>
      <MsgId>7d1f0a5c2b9e4c6fa1d3e5b7c9f02468</MsgId>
      <CreDtTm>2026-12-29T13:03:12Z</CreDtTm>
      <Assgnr><Pty /></Assgnr>
      <Assgne><Agt><FinInstnId><Othr><Id>jasmine</Id></Othr></FinInstnId></Agt></Assgne>
    </Assgnmt>
    <Vrfctn>
      <Id>1</Id>
      <PtyAndAcctId>
        <Acct><Id><Othr><Id>402915837261</Id></Othr></Id></Acct>
        <Agt><FinInstnId><Othr><Id>jasmine</Id></Othr></FinInstnId></Agt>
      </PtyAndAcctId>
    </Vrfctn>
  </IdVrfctnReq>
</Document>
```

And the bank tells the name:

```xml
<Document xmlns="urn:iso:std:iso:20022:tech:xsd:acmt.024.001.04">
  <IdVrfctnRpt>
    <Assgnmt>
      <MsgId>c05b8e1f3a7d4926b8e0f1a2d3c4b5a6</MsgId>
      <CreDtTm>2026-12-29T13:03:13Z</CreDtTm>
      <Assgnr><Agt><FinInstnId><Othr><Id>jasmine</Id></Othr></FinInstnId></Agt></Assgnr>
      <Assgne><Pty /></Assgne>
    </Assgnmt>
    <OrgnlAssgnmt><MsgId>7d1f0a5c2b9e4c6fa1d3e5b7c9f02468</MsgId></OrgnlAssgnmt>
    <Rpt>
      <OrgnlId>1</OrgnlId>
      <Vrfctn>true</Vrfctn>
      <OrgnlPtyAndAcctId>
        <Acct><Id><Othr><Id>402915837261</Id></Othr></Id></Acct>
        <Agt><FinInstnId><Othr><Id>jasmine</Id></Othr></FinInstnId></Agt>
      </OrgnlPtyAndAcctId>
      <UpdtdPtyAndAcctId><Pty><Nm>لمى حداد</Nm></Pty></UpdtdPtyAndAcctId>
    </Rpt>
  </IdVrfctnRpt>
</Document>
```

- **In the question,** the account stands in `Vrfctn/PtyAndAcctId/Acct/Id/Othr/Id`, and its bank in `Vrfctn/PtyAndAcctId/Agt/FinInstnId/Othr/Id`, as in our settings. The envelope says who asks, so `Assgnr` is empty.
- **The answer repeats what it is about:** the message in `OrgnlAssgnmt/MsgId`, the question in `Rpt/OrgnlId`, and the account and the bank in `OrgnlPtyAndAcctId`. A test sends the question above to our gateway and compares its answer with this one.
- **No answer is none of the three.** Whoever hears nothing doesn't know whether there is such an account. 400 means that the question doesn't count: it isn't signed as it should be, is too old, or asks for something else than here. 503 means that the gateway can't read the partner's keys now, so asking again makes sense. After 500, the bank's own system has a problem, or doesn't want to answer more questions today.
- `AC01` is from ISO's `ExternalVerificationReason1Code`, in the list of the third quarter of 2026. Both messages are in the version that ISO names there as the newest.
- The gateway has no limit for these questions. It tells the bank's own system which partner asks, and its README asks the bank for a limit.

**Only the bank's side is built,** with the test bank. Payzo doesn't ask yet: that comes with #38, and so do Payzo's own limits.

**Approving again at the bank** (forgotten PIN, lifting a freeze) is a new request with `max_age=0`. `auth_time` can't be earlier than the moment Payzo started the request (10 seconds for clocks that differ), and `sub` has to be the same person. So an old approval proves nothing.

**The gateway's side is OpenIddict** 7.10.1, so we don't write an OAuth server. Four of its defaults don't fit FAPI 2.0: a code lasts 5 minutes (set 60 seconds), a pushed request an hour (set 9 minutes, because FAPI wants less than 10 and a person may have to look for a password), refresh tokens change on every use (switch it off), and PKCE also takes the secret itself, which it calls `plain` (switch it off). And a refresh token lasts 14 days, and longer with each use. An unused link would die before the monthly fee, and one in use would never end. So it is a year from the day the person agreed, and then they link again.

**The gateway writes an order down before it does anything with it,** encrypted, and keeps it for good. That is rule 2. What the core system has booked decides, and not what the gateway remembers. So if it stops in the middle, the answer is still right: booked, still open, or, a minute after the last message ran out, refused. The time limit goes along to the core system, which looks at it right before it books (rule 3).

**A core system can be slow, and an order can wait in it long after everybody has given up on the call.** So the gateway writes down how long an order counts before it calls the core system, and has no transaction open while it waits. A repeat makes that time longer, also if its own call never comes back. "Not enough money" is final only if no other call for the same payment is still open, because the same order may be waiting there a second time. And if something is booked although it was refused, the answer shows the line beside the refusal. The gateway also notes that a payment was in the books. So it never says "refused" about it later, when the core system may have forgotten it, and never sends it there again.

**The gateway says only what the core system knows.** If the money is in the other account, that is `ACCC`, and it stays so, also when the money comes back later. If the core system only knows that it has left, that is `ACSC`. If all of it came back without ever having arrived, that is `RJCT`, and the line that brought it back says why. That stays so just as well: the gateway writes down which of the two it was, whichever came first, and goes on saying it when the core system has forgotten the payment. So `ICoreSystem` answers with each booking whether it has arrived, and what came back of it.

**References belong to a partner,** also in the core system: two partners can use the same one for two payments. What the core system finds under a reference counts only if it is exactly the payment that was ordered.

**The gateway's own tokens don't depend on the key that signs messages.** OpenIddict would make them as JWTs, signed with it. Then every link would end a week after that key was changed, and whoever stole it could make tokens. So ASP.NET Core Data Protection makes them, with keys in the gateway's database that live for ten years, as in ADR 0002, and the gateway accepts no token that is a JWT. A certificate of the bank locks those keys and signs them, so one that somebody adds to the database isn't used. OpenIddict also gives out a new refresh token at every use, even when the old one stays. The gateway doesn't, because each look at a balance would leave a row for a year.

## The approval goes to the bank as proof

- **Face ID or fingerprint:** the phone signs a challenge that ends with a hash of the payment: account, recipient, amount and fee. So the signature shows later that this person's phone has checked them and signed exactly this. What stood on the screen at that moment, only Payzo can say (see "What the public key is good for"). Payzo sends it beside the `pain.001`, in the same JWT, with everything needed to check it.
- **PIN:** there is no such proof. The message only says that Payzo checked the PIN, and when.

**The challenge** has 64 bytes: 32 random ones, new each time ([Web Authentication](https://www.w3.org/TR/webauthn-3/#sctn-cryptographic-challenges) wants at least 16), and the SHA-256 of a text. The server makes that from the intent that it has saved, never from a request. It is JSON as in RFC 8785: the names are sorted, nothing stands between them, every value is a text, and amounts are written as in `pain.001`. An example, all on one line:

```json
{"amount":"750.00","currency":"SYP","fee":"0.00","from":{"account":"402915837261","bank":"jasmine"},"salt":"AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8","to":{"account":"718304925560","bank":"cloud"},"type":"payment-approval-1","uetr":"0c5a4a3e-6a1f-4f0e-9b52-3d2f7c1e8a90","until":"2026-12-29T13:05:12Z"}
```

Its hash is `b8b48f80731ac8e7925293289b98c4c0871beca868df0c7583481c3523769c6a`. `PaymentTerms` makes the text, and this example is one of its tests. It never changes, because banks work it out for themselves, also for old payments. If something has to be added, it gets another `type`.

- **`salt` is a secret random number.** The payer's browser gets the challenge. Without the salt, a program could try all account numbers until one gives the same hash, because there are few enough of them. Then the payer would know the recipient's account, which is nobody's business. So the salt stays on the server and goes only to the bank. [SD-JWT](https://www.rfc-editor.org/rfc/rfc9901) hides values in the same way.
- **`uetr` makes it one certain payment.** A bank knows each payment by it and moves no money a second time, so nobody can use one signature for two payments, and the bank needn't remember any challenge. It has to be certain before there is a payment, so the server makes it from the intent's id with a key of its own (`Seals`).
- **`until` says how old it can be:** after that moment nobody could approve the payment any more, and an order goes out for five minutes after the approval. If one comes much later, a bank has a reason to ask, also if it never heard of the payment before. Without it, a signature whose order never arrived would look new for ever.
- **The number of an account has only plain letters** (ASCII, without line breaks), or Payzo doesn't link the account. For others, programs write JSON in different ways, and the bank would get another hash.
- **The name that the person saw isn't in it.** The bank gets the recipient's account and no name from us, so it couldn't work out the hash. The name stands in the intent, under its seal.

**What the bank gets** is one more claim in the JWT, `approval`, beside `message`. A bank that doesn't know it reads the order as before.

| In `approval` | What it is |
|---|---|
| `id`, `publicKey` | What the phone calls its key, and the key itself (COSE, RFC 9052) |
| `clientDataJSON`, `authenticatorData`, `signature` | What the phone signed, and how. The names are the W3C's, and the values are base64url, like the two above |
| `salt`, `until`, `fee` | What belongs into the text and stands nowhere in `pain.001` |

Each value goes into the text exactly as it stands in the message, also the salt, which nobody decodes. All base64url is without `=` at the end.

| In the text | Where the bank finds it |
|---|---|
| `amount`, `currency` | `InstdAmt` and its `Ccy` |
| `from` | `account` is `DbtrAcct/Id/Othr/Id`, and `bank` is `DbtrAgt/FinInstnId/Othr/Id`, the name that Payzo has for the bank |
| `to` | The same under `CdtrAcct` and `CdtrAgt` |
| `uetr` | `PmtId/UETR` |
| `fee`, `salt`, `until` | In `approval` |
| `type` | Always `payment-approval-1` |

To check it, the bank puts the text together, and compares its hash with the end of the challenge in `clientDataJSON`. Then it takes the steps of Web Authentication, section 7.2, with Payzo's domain, and wants to see that the phone has checked the person. `BankCheck` in the tests does this with nothing but the message and the public key.

**What the public key is good for, and what not:**

- With it, a kept order can be checked years later, also when the person has long turned Face ID off (ADR 0010).
- **A bank can check it before it pays,** if it kept the key when the person linked the account. No bank gets it then yet, and our gateway passes over the claim (#59). A key that comes with the payment proves nothing against a Payzo that was taken over (BANK-9). A key from the day of linking helps, but it doesn't stop that one either: such a Payzo could put the hash of a payment into the challenge when somebody only unlocks the app, and the phone shows nobody what they sign. Then it needs a person who uses Face ID at that moment. Only a confirmation by the bank itself is out of its reach.
- It is the same key at each of the person's banks. So two banks that compare their messages see that it is one phone. They know the person's name anyway.

**Payzo keeps it only as long as the order may have to go out,** encrypted in the row of the payment (`signed_approval`). It is emptied as soon as the bank shows that it has the order, or the payment ends. Otherwise it goes when Payzo next looks after the payment, six minutes after the approval or later: an order goes out for five, and two servers never have exactly the same time. A payment that was approved with a passkey isn't sent without it, and people have to look at it (`BadSeal`). The bank must never read that a passkey was checked, without the proof.

**`fido2-net-lib` checks the signature,** and Identity everything else that somebody does with a passkey: Microsoft made Identity's passkeys only for finding out who somebody is, and it writes its own challenges. The library doesn't know our challenges, whose phone it is or how the key was before, so `PaymentSignatures` keeps each challenge for one try, takes only the passkey of this phone, keeps its counter, and compares whether the key can be shared. It also compares the domain once more: version 4.3.3 leaves that out if the sender says that the key is of the kind from before this standard (`appid`), which nobody signs.

## Signatures

Every message, in both directions, travels inside a signed JWT (RFC 7519, signed as in RFC 7515 with ES256). It says who sent it (`iss`), for whom (`aud`), when (`iat`), until when it counts (`exp`, 5 minutes later), its own number (`jti`, up to 64 characters) and what it is (`typ`, RFC 8725), and it carries the ISO message as text. An answer also names the `jti` of its question (`in_reply_to`), and counts for no other one. The receiver refuses what doesn't fit or ran out. A `jti` it has seen gets the first answer again, and never with other content.

**Both sides use the same small library for this,** `src/BankMessages`, which knows neither of them. It has the envelopes, the keys of the other side and ISO's schemas. What a message says about money, each side writes and reads for itself. The tests put envelopes together by hand, so that a mistake in the library can't hide on both sides.

**A bank can only speak about its own accounts.** The payer's bank says what left and what came back, and the recipient's bank says what arrived. Payzo compares the connection, the bank, both references, the amount and the currency with the payment. If one of them differs, nothing changes and a case opens.

Payzo keeps every message about a payment as it came, encrypted, with the public key that checked it, as proof of who said what. ADR 0010 says how, who can open one, and for how long.

## When a bank speaks first

A bank that has news of a payment tells Payzo, so that nobody has to wait for Payzo's next question: money left, arrived or came back (`camt.054`), or the payment has another status now (`pain.002`). **The message ends nothing and books nothing. It only makes Payzo ask,** and only the answer to that question counts (ADR 0005). So a message that is false, late, twice, never there or in the wrong order can't lead to an ending or to an entry in the books. One thing stays of it: a bank knows this payment. So nobody believes any more that the payer's bank never had it, and Payzo doesn't say "not sent" because of that (ADR 0005).

It is the same signed JWT as every other message, sent with `POST` to `/api/v1/bank-messages/{connection}` as `application/jwt`. Nobody signs in there: the signature is the proof. The people's address of the app doesn't lead there. **The door has a port of its own** in `web/Caddyfile`, with this one path and nothing else. On a developer's computer and in the demo nothing publishes it, and besides Payzo's own containers only the test bank's network has a way there. #58 decides what stands in front of it in the cloud. `TRUSTED_PROXIES` has to name that, or every message seems to come from our own network, and false ones count for nobody.

**Each message is about one payment** and names its UETR and its `EndToEndId`. A `camt.054` also names the account, the bank that has it (`Acct/Svcr/FinInstnId/Othr/Id`, as in our settings) and a reference of the bank for each line.

| Payzo answers | When | The bank then |
|---|---|---|
| 204 | Payzo has it. Also if it is about a payment that we don't know, doesn't fit or makes no sense: sending it again wouldn't help, so people look at it here | is done |
| 400 | This bank hasn't signed it for Payzo, its time is wrong, or its number belongs to another message. Not if its key may be a new one that nobody has looked for yet | signs it anew, with the same number, or looks for the mistake |
| 404, 413, 415 | The connection's name is wrong, it has more than 64 KiB, or isn't `application/jwt` | looks for the mistake |
| 429, 503 | Too many in this minute, or Payzo can't check it now (perhaps its key is new) or can't keep it. `Retry-After` says when to come again | sends it again later |

**The answer never says whether a payment exists.** 400 and not 401 for a wrong signature: 401 has to say how to sign in, and there is no such way here. The standard for sending signed JWTs to somebody's address uses 400 too (RFC 8935).

**The order of the checks,** because anybody can knock at this door:

1. Is there such a connection, and hasn't this address on the internet sent too much that was false, or that nobody could check? Up to here nothing has been read.
2. The kind, the key, the signature, the sender, the receiver and the time. Up to here nothing touches the database, and nothing goes into the log.
3. Only now the limit of the bank, 600 messages a minute (`Banks:MostMessagesAMinute`). If strangers counted too, they could use it up.
4. Has the bank used this number before? The same message gets 204 again, and nothing happens. Another one gets 400.
5. Which payment is it, and does everything fit? The bank has to be one of this connection, and speaks only about its own account.
6. The payment is woken, and then the message is kept, together with the fingerprint of its key if that one is new (ADR 0010). In this order, because if the server stops in between, the bank sends it again, and waking twice does no harm.

**Strangers and the bank's keys.** A stranger can write any key id into a message, and Payzo then looks whether the bank has a new key. That happens at most once in 5 minutes, for all strangers together. **The door has a list of keys of its own** (`PublishedKeys`, twice), so nothing that happens there touches the answers to our own questions, and a payment never waits because of strangers. At the door itself, they can delay a key that is really new by 5 minutes. The bank gets 503 meanwhile, with the time that is left, and its message is taken when it comes again.

**Every look for keys ends after 5 seconds,** also if the connection dies in the middle of the answer. Whoever needs keys of the same bank meanwhile waits behind it, and shares what it brings, also if that is nothing. A set with more than 20 keys doesn't count, as if the bank had said nothing.

### What the bank's side does

Our gateway does all of this, so a bank that uses it has nothing to write (`src/BankGateway/README.md`).

**It writes a message down before it sends it** (`gateway.news`, a so-called outbox). So none is lost if the program stops or Payzo is away. It is sent until Payzo says 204, each time with a new signature and the same number and text, a little later each time and for a week at most. Each copy of the gateway takes what is due with one statement that also reserves it, so two copies never send the same message at the same moment. If one stops before it has heard the answer, the message comes a second time, which does no harm.

**No order waits for this.** The gateway doesn't write a message down in the request that brings an order, but looks beside it what has become of each payment, with the same code that answers Payzo's questions. So a message never says more than an answer. That finds a slow order too, for which nobody is waiting any more, and an order that was booked right before the program stopped. The looks end in the same transaction that writes the last message down, so one doesn't happen without the other.

- **At first it looks every second,** and then less and less often: never sooner than after a sixtieth of the time that the order has waited in the bank, or a tenth once the money has left. It stops after the last answer, once the recipient's bank shows the money too if it has the same gateway, or after an hour in which nothing more came.
- **What comes later** stands in the bank's list of the day (`ListDayAsync`), which it reads every five minutes. Money that comes back after days is found there, and so is an arrival that the payer's bank learns of hours later. What was booked before a gateway began to speak is no news.
- **429 and 503 with `Retry-After` hold for everything that waits for Payzo,** and not only for the message that got it. A copy never has more than ten messages on their way. So when a bank changes its key at once and Payzo may not look for it yet, two copies cause at most 20 messages at once that Payzo can't check. That is below the 30 in a minute that one address may send. The others wait, and none is lost.
- **What is new goes first.** After a day on which Payzo was away, thousands of messages can wait, about payments that nobody watches any more. Those come at most four in a second from each copy, so 5,000 take about 20 minutes. That stays below the 600 in a minute that Payzo takes from a bank, and a payment that was approved just now is told at once.
- **After 400 a message isn't sent again,** except after `wrong-time`, which the clock of a server can cause. Somebody at the bank has to look, and the log says so.

It uses what the gateway has already: PostgreSQL, and Quartz for the looks. **CAP**, which Payzo's own servers use for events (ADR 0011), brings its messages to a broker such as Kafka, and every bank would have to run one. **Wolverine** can bring messages over HTTP from an outbox, but in its own format or as CloudEvents. The signed text that never changes, the number and `Retry-After` would still be ours to write, and it brings a framework for the whole program and 11 tables (ADR 0011).

**The bank shows Payzo no certificate here,** because the signature says who it is. #58 and #59 look at that again for real banks.

### The keys of whoever speaks

**Which keys a bank has signed with** goes into the audit log (ADR 0006): the fingerprint of each (RFC 7638), together with the first message that it has checked. Then a bank can't say years later that a key was never its own.

## Keys

**Our code uses keys only through a small interface of our own:** sign this, and give me the public key. Behind it is Google Cloud KMS during the test. For real money it is a hardware module (HSM) in a data centre in Syria; the central bank's [security rules](https://cb.gov.sy/guides/2/22) name such devices as an example (article 19). Neither ever hands a key out. On a developer's computer keys are marked `local-only`, and the server refuses such a key anywhere else.

**Each side publishes its public keys** as a key set (RFC 7517) at an HTTPS address that is in the other side's settings. An address inside a message is never followed. Our side fetches the set every 15 minutes, and at once for a key id it doesn't know, but at most once in 5 minutes. A set older than an hour doesn't count. A bank that can't publish an address hands its key over in person (ADR 0008).

**Changing one:** the new key is there a day before it is used, and the old one stays for 7 days after its last use. **A stolen one** is taken out at once, and the other side stops believing it within an hour at most. Links go on in both cases.

**What a thief of the gateway's signing key can and can't do:** they can sign answers in the bank's name until partners stop believing the key, but they still have to get between the two sides, where both show a certificate. They can't make a token, so they read no account and move no money with it.

## Considered

- **HTTP Message Signatures** (RFC 9421). In December 2026 the .NET libraries for it are small. Microsoft's JWT library is already in ASP.NET Core.
- **Google's load balancer** for mutual TLS. It [can check certificates](https://docs.cloud.google.com/load-balancing/docs/mtls), but its rule alone [costs](https://cloud.google.com/load-balancing/pricing) about $18 a month.
- **DPoP** (RFC 9449) instead of mutual TLS. FAPI allows both, OpenIddict has only the second.
- **Keycloak in the gateway.** Its own pages would be Java inside Keycloak.
- **Refusing to remove an account while its bank is silent,** or letting the person wait. Whoever wants Payzo out of their account would have to come back for it.
- **Direct debit** (`pain.008`) for the shop fee. A second kind of payment, for one bill a month.

## Consequences

**Mutual TLS needs something in front of the gateway that checks certificates.** That is Caddy, on a developer's computer and in the cloud. #58 decides where it runs. It throws away a certificate header that comes from outside, and the gateway can't be reached around it.
