# Personal data is encrypted by the server, with keys the database can't open

Whoever steals the database, or a backup of it, must not be able to read who our customers are. So the server encrypts names, phone numbers and the hashes of PINs with **ASP.NET Core Data Protection** before it stores them. Every value is bound to its table, column and row, so one that somebody moved can't be read.

Data Protection makes its own keys and changes them every 90 days. The `migrate` command makes the first one. All copies of the server share them in the database (schema `security`), where they are encrypted with a certificate that only the server has.

But Data Protection uses any key it finds there, also one that somebody added. So the server puts a seal on each key it makes, a keyed hash of the whole key, and uses no key without one (`SealedKeys`). It logs each refusal as an error. .NET has nothing for this.

An encrypted number can't be searched for, because Data Protection never gives the same text twice. Beside it we store a keyed hash (HMAC-SHA-256). Keyed hashes find numbers, check sign-in codes and seal keys, and each purpose has a key of its own, which HKDF (RFC 5869) makes from one secret.

| Setting | What it does |
|---|---|
| `Keys:DataProtection:0`, `:1` … | Certificates with their private keys, in PEM. The first one locks new keys, and all of them open older ones |
| `Keys:Hashing` | 32 random bytes in base64, the secret behind all keyed hashes |

The server doesn't start when one is missing or broken, or public because it is for a developer's own computer. It also stops when it can use none of the keys in the database. Data Protection would only make new ones, and that would hide that every account has become unreadable. To make the secrets:

```sh
openssl req -x509 -newkey rsa:3072 -nodes -days 3650 -subj "/CN=payzo data protection" -keyout - -out -
openssl rand -base64 32
```

## Consequences

- **Losing `DataProtection` or `Hashing` loses the accounts.** Keep a backup of both, and not beside the backup of the database.
- **Nobody may delete a row in `security`.** Microsoft says that Data Protection isn't mainly made for data that is kept for years, but can do it, because it never deletes a key.
- **A new certificate** goes into the last place first, on every copy of the server, and then into the first. The old ones stay for good, because older keys need them. That is also why the server doesn't mind when one has expired: no browser ever sees it.
- **A new `Hashing` secret** means making every customer's hash again from their number, and every seal, in one go.
- **A thief still sees** how many customers there are, when each signed up, and how long a name is.
- **Whoever can write to the database**, such as its administrator, can't sign in as somebody else by changing it, because sessions, PINs, numbers and keys are tied to secrets that aren't in it. They can still bring back what was there before, such as the session of a phone that signed out, until its 30 or 90 days end. And they can read and change everything that isn't encrypted.

## Considered

- **Our own AES-256-GCM with keys from settings**, which this replaces. Keys, versions and changing them were ours to get right.
- **Identity's `ProtectPersonalData`.** It doesn't know which row a value belongs to, so a moved value would still be readable.
- **Encrypting in PostgreSQL** (`pgcrypto`). The key would travel to the database with every query.
- **A key service that opens the keys**, instead of a certificate. Google's can, once #58 has put Payzo in its cloud.
