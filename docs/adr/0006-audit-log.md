# The audit log is a chain, and its end is signed and kept outside the database

Every payment step and every staff action leaves a record. The database refuses to change one, but its administrator can switch that off. So each record is chained to the one before, and every few minutes the end of the chain is signed and put where nobody can replace it.

## The chain

1. **The record** is saved in the same transaction as what it describes, so there is never one without the other. It says who, what, about which ids, when, and why. `payzo_app` can add and read records, nothing else.
2. **A background worker** gives each new record the next position and a hash: SHA-256 of the hash before it and the record's text, exactly as stored. This goes into a table of its own, so payments never wait for the chain.

Change, remove or insert a record, and every hash after it is wrong.

**Records hold ids, never names or numbers,** so closing an account never needs a change here. Staff choose their reason from a list and add the case's number. Free text stays in the case, where it can be deleted.

The record of a payment step also repeats the lines of its ledger entry (ADR 0005). Somebody who changes the ledger would have to change the audit log too.

## The checkpoints

Whoever controls the database could still work out the whole chain again. So every 5 minutes, if something is new, and at least once a day, the worker signs a **checkpoint**: which environment, which position, that position's hash, and the time. It is a JWT signed as in ADR 0004, with a key used for nothing else.

| | In the cloud | On a developer's computer |
|---|---|---|
| Signing key | Google Cloud KMS. Only the worker may use it, and it never leaves | A `local-only` key |
| Where checkpoints go | A Cloud Storage bucket in a separate Google project | A folder in a Docker volume |
| What protects them | A [locked retention policy](https://docs.cloud.google.com/storage/docs/bucket-lock): for a year nobody can change or delete one, not even us. The worker may only add files | Nothing. This shows that the check works, not the lock |

A year is enough, because the newest checkpoint vouches for every record before it. The public key is in this repository, not in the bucket.

**A lock can't be undone,** and a project with a locked bucket can't be deleted until its files are old enough. So switch it on last, and on production only.

## How somebody checks it

`audit-check` is a command of the server, like `migrate`. It runs every night, and anybody with a copy of the database, the checkpoints and the public key can run it. It checks that:

1. each hash follows from the one before, with no position missing;
2. each checkpoint has a good signature and the same hash as the chain;
3. no record older than 10 minutes is still outside the chain, and the newest checkpoint isn't too old;
4. each payment step has its record, with the same lines as the ledger.

It names the first position that is wrong. The operator is told at once (#56).

A test changes one record as the tables' owner, and expects the check to name it. A second test works out the whole chain again after a change, and expects the checkpoint to give it away.

## What it doesn't catch

- **The last minutes.** A record changed before its checkpoint is signed leaves no trace: up to 5 minutes and a few seconds.
- **A lie written down properly.** Somebody who controls our server can add a false record. The chain proves that records weren't changed, not that they are true.
- **Reading.** An administrator who only looks changes nothing. The threat model says what is done about that.

## Considered

- **Database rights and triggers only.** They stop our server, not an administrator.
- **A chain without checkpoints.** It can be worked out again in seconds.
- **Chaining inside the payment's transaction.** Payments would queue for the end of the chain.
- **A public log with a Merkle tree** (RFC 9162). It lets strangers check one record without seeing the rest. Nobody needs that here.

## Consequences

- After a backup was put back, the checkpoints know more than the database. The chain then starts again under a new number, and its first record says which backup, and the last checkpoint before it (ADR 0007).
- How long records are kept is decided with the other retention times in #61. Removing old ones means keeping the hash at the cut.
