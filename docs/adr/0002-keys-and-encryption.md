# Personal data is encrypted by the server, with keys the database never sees

Whoever steals the database, or a backup of it, must not be able to read who our customers are. So the server encrypts names and phone numbers before it stores them, with AES-256-GCM from .NET. Every value starts with the version of its key, so keys can change, and is bound to its table, column and row, so a value that somebody moved can't be read.

An encrypted number can't be searched for. Beside it we store a keyed hash (HMAC-SHA-256) of its one international form, made with another key. A plain hash would not do: there are so few Syrian numbers that all of them can be tried in seconds. For the same reason a PIN is hashed with Argon2id **and** then encrypted, and a code's hash has a key.

Each purpose has its own key: `PersonalData`, `PhoneLookup`, `Pins`, `Codes` and `AccessTokens`. They are settings, so any secret store can provide them. The server doesn't start when one is missing, is used twice, or is one of the public keys for a developer's own computer.

## Changing a key

- `PersonalData`, `Pins` and `AccessTokens` have versions. Give the new version to every copy of the server first, and only then make it the current one. Older data stays readable, so its key has to stay as well, until something has encrypted that data again. Nothing does that yet.
- `Codes` can simply be replaced. Codes on their way stop working.
- `PhoneLookup` has no versions, because a search needs one hash. A new key means making every customer's hash again from their number, in one go.

**Losing `PersonalData`, `PhoneLookup` or `Pins` loses the accounts.** A backup of the database is worth nothing without a backup of the keys, kept somewhere else.

## Considered

- **Encrypting in PostgreSQL** (`pgcrypto`). The key would travel to the database with every query.
- **ASP.NET Core Data Protection.** It is made for data that lives for days, and its keys would need a store of their own.
- **The same encrypted value for the same number**, to search without a hash. It ties searching and reading to one key.
- **A key service that encrypts for us.** Better one day, and it can keep the same format. It needs a cloud we haven't chosen.

## What a thief still sees

How many customers there are, when each signed up and was last here, and how long a name is.
