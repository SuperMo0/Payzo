# Personal data is encrypted by the server, with keys the database can't open

Whoever steals the database, or a backup of it, must not be able to read who our customers are. So the server encrypts names, phone numbers, email addresses, passkeys, the hashes of PINs, what a phone signed for a payment and the addresses where phones get their notifications with **ASP.NET Core Data Protection** before it stores them. Every value is bound to its table, column and row, so one that somebody moved can't be read.

Only the `migrate` command makes keys, and it runs with every release:

- **The first key** counts at once, because nothing works without one.
- **The next one** comes with the first release after the newest key is 90 days old. It counts two days later. A copy of the server that is in use has loaded it by then, because .NET loads the keys again within a day. But it does so only when a request needs them, and answers that request with the old keys. So a copy that nobody used for those two days can refuse one person who is signed in, once. A release restarts all copies, and then they have the new key from the start. Two releases at the same moment make one key.
- **Each key can be used for 10 years.** Don't shorten this. .NET refuses to work once the only key has expired: it leaves that key out on purpose when it looks for another (`DefaultKeyResolver`), and then the server can't encrypt or read anything, sessions included. We tried it with .NET 11.0.1. [Microsoft's page](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/implementation/key-management) says that it goes on with the expired key, but it goes on only with an older one, if there is one. With .NET's usual 90 days, everything could have stopped three months after we went live.

The server itself never makes a key (`DisableAutomaticKeyGeneration`), and its database user can only read them. With a wrong certificate it would otherwise make one that only this certificate opens, and every account from then on would be lost with it. All copies of the server share the keys in the database (schema `security`), where they are encrypted with a certificate that only the server has.

But Data Protection uses any key it finds there, also one that somebody added. So the server puts a seal on each key it makes, a keyed hash of the whole key, and uses no key without one (`SealedKeys`). It logs each refusal as an error. .NET has nothing for this.

An encrypted number can't be searched for, because Data Protection never gives the same text twice. Beside it we store a keyed hash (HMAC-SHA-256). Keyed hashes find numbers, check codes for signing in and for email addresses, count how many emails go to an address, and seal keys, and each purpose has a key of its own, which HKDF (RFC 5869) makes from one secret.

| Setting | What it does |
|---|---|
| `Keys:DataProtection:0`, `:1` … | Certificates with their private keys, in PEM. The first one locks new keys, and all of them open older ones |
| `Keys:Hashing` | 32 random bytes in base64, the secret behind all keyed hashes |
| `Keys:BankConnection` | A certificate with its private RSA key, in PEM, signed by itself. It shows banks that it is Payzo that connects (ADR 0004) |
| `Keys:BankMessages:0`, `:1` … | Certificates with their private elliptic keys (P-256), in PEM. The first one signs Payzo's messages to banks. The public halves of all are at `/api/v1/bank-keys` |
| `Keys:BankArchive` | A certificate **without** its private RSA key, in PEM. It locks the messages between Payzo and banks that are kept, and no server can open them again (ADR 0010) |
| `Keys:Push:0`, `:1` … | Certificates with their private elliptic keys (P-256), in PEM. They show those who carry notifications to phones that it is Payzo that sends them (RFC 8292). Browsers get the public half of the first one, and each takes notifications only with the key that it was given |

The worker (ADR 0011) needs only `DataProtection`, `Hashing` and `Push`, and shouldn't get the others. It also needs `Email:Server:Password`, which the provider of our emails gives us. No server should get that one.

The server doesn't start when one is missing or broken, or public because it is for a developer's own computer. It also stops when it can use none of the keys in the database, because then every account is unreadable. To make the secrets:

```sh
openssl req -x509 -newkey rsa:3072 -nodes -days 3650 -subj "/CN=payzo data protection" -keyout - -out -
openssl rand -base64 32
openssl req -x509 -newkey rsa:3072 -nodes -days 730 -subj "/CN=payzo to banks" -addext "keyUsage=critical,digitalSignature" -addext "extendedKeyUsage=clientAuth" -keyout - -out -
openssl req -x509 -newkey ec -pkeyopt ec_paramgen_curve:P-256 -nodes -days 730 -subj "/CN=payzo messages" -keyout - -out -
openssl req -x509 -newkey ec -pkeyopt ec_paramgen_curve:P-256 -nodes -days 3650 -subj "/CN=payzo push" -keyout - -out -
```

Banks get the certificate that the third line makes, without its private key. A bank's gateway takes two at a time, so the next one is there before the old one ends.

The one for `BankArchive` is made on a computer without internet, and only the certificate leaves it. `openssl` wants a new passphrase, and asks for it again in the second line. It has to be long and random, for example seven words chosen with dice, and stands on paper, apart from the file. `scrypt` makes each guess expensive; without that word, openssl's own way lets a thief of the file try very many in a second. LibreSSL, which a Mac has by itself, doesn't know it, so there it has to be OpenSSL.

```sh
openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:3072 | openssl pkcs8 -topk8 -scrypt -out archive-key.pem
openssl req -x509 -key archive-key.pem -days 3650 -subj "/CN=payzo bank archive" -out archive.pem
```

`node scripts/open-bank-message.mjs archive.pem` says the fingerprint of that key. The server names the one it uses when it starts, and they have to be the same (ADR 0010).

## Consequences

- **Losing `DataProtection` or `Hashing` loses the accounts.** Keep a backup of both, and not beside the backup of the database.
- **Nobody may delete a row in `security`.** Microsoft says that Data Protection isn't mainly made for data that is kept for years, but can do it, because it never deletes a key.
- **Without a release** the keys stay the same, and everything goes on.
- **A new certificate for `DataProtection`** goes into the last place first, on every copy of the server, and then into the first. The old ones stay for good, because older keys need them. That is also why the server doesn't mind when one has expired: no browser ever sees it.
- **A new key for `BankMessages`** stands in the second place for a day, so that banks have read it, and then moves to the first. The old one stays behind it for a week. A stolen one goes at once.
- **A new key for `Push`** stands in the second place for one release, everywhere, and then moves to the first, with the old one behind it. Otherwise new servers would already give it to phones while the old worker can't use it yet. Each app switches over the next time somebody opens it. Whoever takes the old one away before that switches notifications off for all others, until they open the app. A stolen one goes at once: with it and the address of a phone, somebody could send that phone notifications in our name.
- **A new `Hashing` secret** means making every customer's hash again from their number, and every seal, in one go. The fingerprints of kept messages can't be made again (ADR 0010).
- **What a phone signed for a payment** stands beside it until the bank has the order, some minutes at most (ADR 0004). If somebody has changed the payment in the database, it can stay for a day. After that only the kept order has it, which no server can open (ADR 0010).
- **A thief still sees** how many customers there are, when each signed up, and how long a name is.
- **Whoever can write to the database**, such as its administrator, can't sign in as somebody else by changing only that, because sessions, PINs, numbers, passkeys and keys are tied to secrets that aren't in it. Nor can they open a locked phone, because the time of its last use is tied in the same way. They can still bring back what was there before, such as the session of a phone that signed out, until its 30 or 90 days end, a passkey that its owner turned off, or the PIN from before the last change. So after somebody has seen a PIN, changing it doesn't help against them if they also run the database. And they can read and change everything that isn't encrypted.
- **Whoever can write to Redis too** gets further. Whether somebody has proven a number stands there in plain text. So they can open an account for a number that isn't theirs, and get as far as the PIN of anybody who has one. The count of wrong PINs is a plain column in the database, and so is the lock on payments. If they set them back again and again, they can try all PINs: about 14 hours on average, at 9 a second. Each wrong one leaves a line in the log that names the customer, and #56 raises an alarm when there are many.

## Considered

- **Our own AES-256-GCM with keys from settings**, which this replaces. Keys, versions and changing them were ours to get right.
- **Identity's `ProtectPersonalData`.** It doesn't know which row a value belongs to, so a moved value would still be readable.
- **Encrypting in PostgreSQL** (`pgcrypto`). The key would travel to the database with every query.
- **.NET's own change of keys every 90 days,** in the server or in `migrate`. In the server it brings back the danger of the wrong certificate. In `migrate` it makes the next key only in the last three days of the old one, so without a release in those days, the first key would have stopped everything.
- **A daily job for the keys.** It would need an alarm of its own, because nobody would notice that it fails until everything stops.
- **A key service that opens the keys**, instead of a certificate. Google's can, once #58 has put Payzo in its cloud.
