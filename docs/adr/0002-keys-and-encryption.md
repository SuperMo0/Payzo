# Personal data is encrypted by the server, with keys the database can't open

Whoever steals the database, or a backup of it, must not be able to read who our customers are. So the server encrypts names, phone numbers and the hashes of PINs with **ASP.NET Core Data Protection** before it stores them. Every value is bound to its table, column and row, so one that somebody moved can't be read.

Data Protection makes its own keys and changes them every 90 days. All copies of the server share them in the database (schema `security`), where they are encrypted with a certificate that only the server has.

An encrypted number can't be searched for, because Data Protection never gives the same text twice. Beside it we store a keyed hash (HMAC-SHA-256), with a key of its own.

| Setting | What it does |
|---|---|
| `Keys:DataProtection` | Certificates that open the keys of Data Protection |
| `Keys:Signing` | Certificates that sign access tokens |
| `Keys:Encryption` | Certificates that encrypt what OpenIddict keeps in the database |
| `Keys:Lookup` | 32 random bytes for the keyed hashes |

The server doesn't start when one is missing, no longer valid, or public because it is for a developer's own computer.

## Consequences

- **Losing `DataProtection` or `Lookup` loses the accounts.** Keep a backup of both, and not beside the backup of the database.
- **Nobody may delete a row in `security`.** Microsoft says that Data Protection isn't mainly made for data that is kept for years, but can do it, because it never deletes a key.
- **A new certificate** goes to every copy of the server first. For `DataProtection` it then moves to the first place, and the old ones stay for good, because older keys need them. For the other two, OpenIddict takes the one that is valid the longest, so give a new one a first day that lies ahead.
- **A new `Lookup` key** means making every customer's hash again from their number, in one go.
- **A thief still sees** how many customers there are, when each signed up, and how long a name is.

## Considered

- **Our own AES-256-GCM with keys from settings**, which this replaces. Keys, versions and changing them were ours to get right.
- **Identity's `ProtectPersonalData`.** It doesn't know which row a value belongs to, so a moved value would still be readable.
- **Encrypting in PostgreSQL** (`pgcrypto`). The key would travel to the database with every query.
- **A key service that opens the keys**, instead of a certificate. Google's can, once #58 has put Payzo in its cloud.
