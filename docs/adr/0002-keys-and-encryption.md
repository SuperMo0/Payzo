# Personal data is encrypted by the server, with keys the database can't open

Whoever steals the database, or a backup of it, must not be able to read who our customers are. So the server encrypts names, phone numbers and the hashes of PINs with **ASP.NET Core Data Protection** before it stores them. Every value is bound to its table, column and row, so one that somebody moved can't be read.

Each of Data Protection's keys is meant for 90 days, and only the `migrate` command makes them, which runs with every release: the first one, and the next when the last has expired or will within two days. The server itself never makes one (`DisableAutomaticKeyGeneration`). With a wrong certificate it would otherwise make a key that only it can open, and every account from then on would be lost with that certificate. All copies of the server share the keys in the database (schema `security`), where they are encrypted with a certificate that only the server has.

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
- **Without a release for 90 days,** the server goes on with the last key and logs a warning. Nothing becomes unreadable, because an expired key still opens everything ([Microsoft's description](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/implementation/key-management), and `KeysTests` tries it). The next release then makes a key that counts at once. Copies of the old version can't open what the new ones encrypt with it, so while both run, somebody who has just signed in can be asked to do it again.
- **A new certificate** goes into the last place first, on every copy of the server, and then into the first. The old ones stay for good, because older keys need them. That is also why the server doesn't mind when one has expired: no browser ever sees it.
- **A new `Hashing` secret** means making every customer's hash again from their number, and every seal, in one go.
- **A thief still sees** how many customers there are, when each signed up, and how long a name is.
- **Whoever can write to the database**, such as its administrator, can't sign in as somebody else by changing only that, because sessions, PINs, numbers and keys are tied to secrets that aren't in it. They can still bring back what was there before, such as the session of a phone that signed out, until its 30 or 90 days end. And they can read and change everything that isn't encrypted.
- **Whoever can write to Redis too** gets further. Whether somebody has proven a number stands there in plain text. So they can open an account for a number that isn't theirs, and get as far as the PIN of anybody who has one. The count of wrong PINs is a plain column in the database. If they set it back again and again, they can try all PINs: about 14 hours on average, at 9 a second. Each wrong one leaves a line in the log that names the customer, and #56 raises an alarm when there are many.

## Considered

- **Our own AES-256-GCM with keys from settings**, which this replaces. Keys, versions and changing them were ours to get right.
- **Identity's `ProtectPersonalData`.** It doesn't know which row a value belongs to, so a moved value would still be readable.
- **Encrypting in PostgreSQL** (`pgcrypto`). The key would travel to the database with every query.
- **A key service that opens the keys**, instead of a certificate. Google's can, once #58 has put Payzo in its cloud.
