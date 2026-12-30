# The gateway

A program that a bank runs beside its own system, so that its customers can use their accounts in apps they trust. The app is called a **partner** here. The gateway speaks open standards with it: OpenID Connect with the FAPI 2.0 Security Profile, certificates on both sides, and ISO 20022 messages in signed JWTs. The bank writes two small parts, and this page is all it needs for them.

```text
customer ──▶ the bank's own page ──▶ core system      notes a link to the chosen account
    │                                    ▲
    └──────▶ gateway: "I agree" ─────────┘            can use a link and end it, never make one
                  ▲
partner ──────────┘                                   asks through the gateway, with its certificate
```

## What the bank writes

**1. An adapter to the core system.** It is one class with seven methods, `ICoreSystem`. How it reaches the core system is up to the bank: a database, a web service, a queue.

| Method | What it does | What it must never do |
|---|---|---|
| `FindPersonAsync(link)` | Name, phone number, birthday if the bank shares it, account number | Find somebody without a link |
| `ReadBalanceAsync(link)` | What can be spent now | Read an account without a link |
| `FindNameAsync(partner, account number)` | Whose account it is: the full name, or the part of it that the bank wants to show. Or that you don't say the name, or that there is no such account. It needs no link | Say anything else about the account. Say "no such account" when your system didn't answer |
| `BookAsync(order)` | Moves money once, to an account at this bank or another one, and stores the partner and its reference in the same step | Move it again for a reference of this partner that it knows, or after the time that the order names. Give an answer that isn't certain |
| `FindBookingAsync(partner, reference)` | What left or arrived at this bank for this partner with this reference, whether you know that it has arrived, and what has come back of it. Remembers it for at least 90 days, also after the link has ended | Say "nothing" when your system didn't answer. Say that it has arrived when you only know that it left |
| `ListDayAsync(day)` | Everything booked through the gateway that day, and each earlier payment of which something came back that day. The gateway asks for it every five minutes if a partner has a `MessagesAddress` (below) | Leave out what came back |
| `EndLinkAsync(link)` | Ends a link. Twice does no harm | Leave the account open to the gateway |

Amounts are decimals with two places, with their currency.

**Your system may be slow.** If it doesn't answer in time, throw. The order may stay in its queue: the gateway remembers that, sends it again if the partner does, and calls nothing refused before the time in the last order is over. What it needs from your system is only that it looks at that time right before it books. Give up on a call after some seconds, so that partners aren't left waiting.

**2. A page where the customer signs in and chooses an account.** It is an ordinary ASP.NET Core authentication scheme. When the gateway asks it to sign somebody in, it gets a `SignInRequest` with the bank and the phone number that the partner knows. When the customer has chosen an account, the page tells the core system to note a link under a random reference, and signs in with that reference in the claim `link`. A customer who doesn't want to, or can't, is signed in with the claim `declined` instead. The gateway then sends them back to the partner, which reads that they didn't agree.

The page notes the link before the customer reads what the partner will be able to do, and agrees. If they cancel there, the gateway ends the link. If they just close the page, nobody does, so the core system should forget links that are older than a year: that is how long an agreement counts.

The whole program is then as follows. Here the page is a part of it, which is good for trying things out. For real accounts, the page is a program of its own (below), and the scheme is one that asks another program, such as OpenID Connect.

```csharp
builder.AddBankGateway(signInScheme: "our-page");
builder.Services.AddKeyedScoped<ICoreSystem, OurCoreSystem>("our-bank");   // the bank's Id in the settings
builder.Services.AddAuthentication().AddCookie("our-page", …);

app.UseBankGateway();
```

Before the first start, after every new version and after changing a partner, run `MigrateBankGatewayAsync()`. It makes the tables, saves the partners, and makes the next key for the tokens when the newest is 90 days old. A key can be used for ten years, so nothing stops if you don't come to it. `src/TestBank` is a complete example with two pretend banks.

## Why the core system doesn't trust the gateway

The gateway can be reached from outside, so think of the day when somebody breaks into it. Three things keep the rest of the bank safe, and the gateway can't change any of them:

- **Only linked accounts.** Give the gateway a user of its own that sees nothing else. In the test bank, PostgreSQL does this with row-level security: `Core/Migrations` shows how.
- **A daily limit** for each account and for all together. `BookAsync` answers `OverLimit`. Let the database keep to it, by its own clock, so that it holds also against a gateway that somebody has changed. `Core/Migrations` in the test bank shows how. If you copy it, keep the line `update core.daily_limits set for_all = for_all`, although it changes nothing. Whoever books writes to that row first, so bookings at the same moment come one after the other. With `select … for update` instead, a gateway that runs its transactions in `repeatable read` would get around the limit: it waits too, and then still counts what was booked when it began. We tried both.
- **The bank's page runs apart from the gateway,** with a user of its own. Whoever takes over the one doesn't have the other. In the test bank both are one program for now, because its money isn't real.

## Paying, and asking how it stands

A partner orders a payment with the token of the person who pays. For asking afterwards it has a token of its own, which it gets with its certificate and which stands for no person, because a person can end the link at any time. That token opens nothing else, and only payments that this partner has sent.

**Whose account a number is,** a partner asks with `acmt.023` at `/account-name`, for somebody who wants to pay into it. `docs/adr/0004-bank-connection.md` has an example of the question and of the answer. You answer with `FindNameAsync`, and the gateway says it with `acmt.024`. The owner may never have heard of the partner, so you decide what a payer may see. If you don't tell the name, the payer reads that nobody has checked it. For this the partner has another token of its own, which opens nothing but this question.

**Count these questions in your core system, and stop at a number that is normal for you.** Whoever breaks into a partner, or into this gateway, could otherwise go through your account numbers one after the other and collect the names. So you hear each time which partner asks, and can count for each of them. A partner should have limits of its own, but don't rely on them. The gateway has none. Once the number is reached, throw: the partner then reads that you don't answer, and its customers try again later. Never say "no such account" or "not told" about a number that you haven't looked up. If you don't want to tell a partner any name, answer "not told".

An order can also bring what the person's phone signed when they approved it, in the claim `approval` beside the message. The gateway doesn't look at that yet, and doesn't keep it. How you check it, with an example to try your own program on, is in `docs/adr/0004-bank-connection.md` under "The approval goes to the bank as proof".

The gateway writes down each order before it calls `BookAsync`. After that the books decide: what `FindBookingAsync` finds has left, if it is exactly the payment that was ordered. The partner hears `ACCC` if you know that the money is in the other account, and `ACSC` if you know only that it left. Often another bank tells you nothing more, and that is fine.

**When money comes back,** put it beside the payment, with a reference of its own for the line, the amount and the reason from ISO's list of return reasons. The partner gets that line with its own references on it, so it knows which payment came back. If all of it is back and it had never arrived, the gateway says `RJCT`. It remembers that, as it remembers `ACCC`: whichever of the two came first stays, also when your system has forgotten the payment.

**If nothing is in the books** a minute after the last message about the payment ran out, the gateway says "refused", for good. So your system must not book an order after its time. If it does, the gateway shows the line beside the refusal and writes an error into its log. What was in your books once stays paid for the gateway, also when your system has forgotten it after 90 days, and it never sends you that order again.

## Telling the partner by itself

If a partner has a `MessagesAddress`, the gateway tells it what happens to its payments, so that people needn't wait for the partner's next question. **You write nothing for this.** It only needs a way out: your servers have to be allowed to reach that address over HTTPS, and to trust its certificate. If they reach the internet through a proxy, name it in the environment variable `HTTPS_PROXY`, and what needs none in `NO_PROXY`.

For payments that were ordered through this gateway, there is a `camt.054` for each line in an account at your bank, for money that left, arrived or came back, and a `pain.002` once a payment has its last answer (`ACCC` or `RJCT`). It says nothing yet about money that arrives from a bank with a gateway of its own, because it never saw that order. Each is signed like every answer and sent with `POST` as `application/jwt`.

**How the gateway finds out.** It asks `FindBookingAsync` about each new payment every second at first, and then less and less often. It stops when the payment has its last answer, which is nearly always after the first question. If you know only that the money has left, it asks about 70 times in all, and stops after an hour. No order waits for this. What happens later stands in `ListDayAsync`: money that comes back after days, or that has arrived, if you learn that only then. Every five minutes the gateway reads the lists of yesterday, today and tomorrow, because it doesn't know when your day begins, and those of all days on which it wasn't running, up to a week. So if you learn more than a day or two after the booking that the money has arrived, the partner hears it only when it asks.

**What that costs you.** Your system makes these lists again and again, and with 100,000 payments a day that is up to 200,000 bookings every five minutes. It has a minute for each list. About single payments, each copy of the gateway asks at most ten questions at the same moment. If this is too much, tell us. What would help is a method that gives only what you have booked since a certain moment. The gateway doesn't have it yet.

**It writes each message down before it sends it,** so none is lost when the program stops or the partner is away. It signs it anew for every try, and keeps its number and its text:

| The partner answers | The gateway |
|---|---|
| 204, or anything else that begins with 2 | is done with it |
| 429 or 503 with `Retry-After` | sends this partner nothing more until then |
| 400 or 413 | never sends it again, and writes an error into its log. Only if the type of the problem (RFC 9457) ends with `wrong-time`, it goes on as below: look at your server's clock |
| Anything else, or nothing within 10 seconds | sends it again after one second, two, four and so on, at most an hour, or when `Retry-After` says |

New messages go first. If many have piled up while a partner was away, they follow at most four in a second from each copy of the gateway. After a week it gives up, with an error in the log. A partner has asked by itself long before that. **So look for errors of `BankGateway.News` in your log.** They name the message and the partner's reference of the payment, and nothing about a person. **And after you have set an address, look for the warning that messages didn't get to the partner.** A wrong address, a closed firewall or a certificate that your servers don't trust gives nothing else for a week.

Messages can come twice and in any order, and a partner has to live with that. If you have taken out a stolen signing key, a partner may need some minutes until it knows the new one. It says 503 meanwhile, and the messages wait.

## Settings

In the section `Gateway`. If something is missing or wrong, the program doesn't start and says what.

| Setting | What it is |
|---|---|
| `Database` | A PostgreSQL database for the gateway alone |
| `PublicAddress` | Where customers come with their browser. Partners also know the gateway by it |
| `ServerAddress` | Where the partners' servers come, each with its certificate |
| `Banks` | `Id`, `Name` in Arabic (`Ar`) and English (`En`), and if you like a `Notice` for the top of every page. Several banks can share one gateway |
| `Partners` | `Id`, `Name`, `ReturnAddresses`, `KeysAddress` (where the partner publishes the keys that check its signatures), `Certificates`: RSA, signed by themselves, for client authentication, and `MessagesAddress`, if the partner wants to hear by itself what happens to its payments. The partner sends you all of these, and never a private key |
| `Keys:Signing` | Certificates with their private keys, in PEM. The first one signs. Partners find the public half of each at `/.well-known/jwks` |
| `Keys:Encryption` | Certificates with their private RSA keys, in PEM. The first one locks the keys in the gateway's database. Those protect what only the gateway reads again, above all the tokens that partners keep for a year |
| `ClientCertificateHeader` | Only with a program in front (below) |

Make the keys on the gateway's server, and keep them there:

```sh
openssl req -x509 -newkey ec -pkeyopt ec_paramgen_curve:P-256 -nodes -days 730 -subj "/CN=our bank, signing" -keyout - -out -
openssl req -x509 -newkey rsa:3072 -nodes -days 730 -subj "/CN=our bank, encryption" -keyout - -out -
```

**To change a signing key,** add the new one as the second for a day, so that partners have seen it. Then move it to the first place, and keep the old one behind it for a week. A stolen key you take out at once, and put a new one in its place. Partners read the new one within minutes, and refuse the old one after an hour at most. In both cases every link goes on, and a thief can't make tokens with this key.

**To change the key for encryption,** put the new one first and keep the old ones behind it for good, because older keys in the database need them. If none of them fits the database, the gateway doesn't start. Keep a copy of them, but not beside the copies of the database: without them every link ends, and customers have to link again. That is also what you want after somebody has stolen this key together with the database. Then replace it, delete the rows of `gateway.data_protection_keys`, and run `MigrateBankGatewayAsync()`.

## The two doors

Customers and partners' servers come in through different addresses. The second one lets nobody in without a certificate. A program in front, such as Caddy, checks it and passes it on in the header that you name in `ClientCertificateHeader`. It has to throw away such a header from outside, and to refuse every path with `%2F` in it: a program in front can read that as a slash, and the gateway doesn't, so somebody could get from the customers' address to what is only for servers. And nobody may reach the gateway around it. `deploy/test-bank/Caddyfile` shows all of this.

## What it writes down

The gateway's database has the partners, what customers agreed to, the tokens it gave out, and the payments that partners ordered. Those stay for good, with both account numbers and the amount encrypted. An answer, for example with a balance or a name, stays for about ten minutes and encrypted, so that the same question gets the same answer when the first one got lost. Apart from that it never holds a name. What a partner asked for stays there for about a day, encrypted, and has the phone number in it. What the gateway tells partners by itself stays for two weeks, encrypted, because it has an account number and an amount in it. Its log says which partner ordered or asked about which payment, and that one asked for a name at a bank, and has none of these either, as long as the category `OpenIddict` stays at `Warning`: below that, it writes down what partners ask.
