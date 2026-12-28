# The audit log is a chain, and its end is signed and kept outside the database

Every payment step and every staff action leaves a record. So does what a customer decides about where their money goes: which account receives it, and that an account is removed. And so does each public key of a bank, with the first message that it has checked (ADR 0004). The database refuses to change one, but its administrator can switch that off. So each record is chained to the one before, and every few minutes the end of the chain is signed and put where the database's administrator can't reach it.

Google's key service and its locked bucket are for the test. With real money, both need something in Syria that does the same: hardware for the key, and storage that nobody can change for a year (`docs/spec.md`).

## The chain

1. **The record** is saved in the same transaction as what it describes, so there is never one without the other. It says who, what, about which ids, when, and why. `payzo_app` can add records and nothing else. It can't even read them, so whoever takes over the server doesn't learn there who paid whom. The worker gets a user that can (#45).
2. **A background worker** gives each new record the next position and a hash: SHA-256 of the hash before it and the record's text, exactly as stored. This goes into a table of its own, so payments never wait for the chain.

Change, remove or insert a record, and every hash after it is wrong.

**Records hold ids, never names or numbers,** so closing an account never needs a change here. The code has no place for a text in a record: each kind is a type of its own in `AuditDetails`, made of ids, amounts, choices from a list, hashes, a bank's codes and our own words. That is the protection. Our own words are also checked: numbers, spaces, capitals and Arabic don't get in, but a name in small letters would. Staff choose their reason from a list and add the case's number. Free text stays in the case, where it can be deleted.

**Every ledger entry has a record that repeats its lines,** and the hash of the bank's reference if it has one: payment steps, money that came back later, and corrections (ADR 0005). Somebody who changes the ledger would have to change the audit log too.

## The checkpoints

Whoever controls the database could still work out the whole chain again. So every 5 minutes, if something is new, and at least once a day, the worker signs a **checkpoint**: which environment, which position, that position's hash, and the time. It is a JWT signed as in ADR 0004, with a key used for nothing else.

| | In the cloud | On a developer's computer |
|---|---|---|
| Signing key | Google Cloud KMS. Only the worker may use it, and it never leaves | A `local-only` key |
| Where checkpoints go | A Cloud Storage bucket in a separate Google project | A folder in a Docker volume |
| What protects them | A [locked retention policy](https://docs.cloud.google.com/storage/docs/bucket-lock): for a year nobody can change or delete a file. The worker may only add some | Nothing. This shows that the check works, not the lock |

A year is enough, because the newest checkpoint vouches for every record before it. The public key is in this repository, not in the bucket. How long the records themselves are kept is decided in #61; removing old ones means keeping the hash at the cut.

**The lock is only as strong as the project's owner is honest.** Google blocks deleting a project with a locked bucket, but its owner [can lift that block](https://docs.cloud.google.com/storage/docs/bucket-lock) and delete the project with every checkpoint. So the second project belongs to a separate Google account that is used for nothing else (#57). The lock itself can't be undone: switch it on last, and on production only.

## How somebody checks it

`audit-check` is a command of the server, like `migrate`. It runs every night, and anybody with a copy of the database, the checkpoints and the public key can run it. It checks that:

1. each hash follows from the one before, with no position missing;
2. each checkpoint has a good signature and the same hash as the chain;
3. no record older than 10 minutes is still outside the chain, and the newest checkpoint isn't too old;
4. each ledger entry has its record, and each record that names an entry has that entry, both with the same lines;
5. each new chain was confirmed outside the database (below).

It names the first position that is wrong. The operator is told at once (#56).

## A new chain after a backup

After a backup was put back, the checkpoints know more than the database. So the chain starts again under a new number, and its first record names the backup and the last checkpoint before it (ADR 0007).

An administrator could use that to hide the newest records. So the owner confirms each new chain with a small file that says the same, in a second bucket beside the checkpoints, where our server can't write. Until then the check fails.

## What it doesn't catch

- **The last minutes.** A record changed before its checkpoint is signed leaves no trace: up to 5 minutes and a few seconds.
- **A lie written down properly.** Whoever controls our server or the database can add a false entry together with its record, and the worker signs it. The chain proves that records weren't changed, not that they are true. If the entry says that money moved and it didn't, the banks' reports give it away that night (#55). A planted payment that nobody approved isn't sent, because it has no seal (ADR 0005).
- **Reading.** An administrator who only looks changes nothing. The threat model says what is done about that.

## Considered

- **Database rights and triggers only.** They stop our server, not an administrator.
- **A chain without checkpoints.** It can be worked out again in seconds.
- **Chaining inside the payment's transaction.** Payments would queue for the end of the chain.
- **A public log with a Merkle tree** (RFC 9162), so that strangers can check one record. Nobody needs that here.
