# Backups go where the app can't reach them, and coming back is practised

The ledger and the audit log can't be made again. So copies are kept apart from the database, the keys apart from both, and we practise putting them back. A backup that was never restored is only a hope.

## What is copied

| What | Where the copy is | How often | Kept |
|---|---|---|---|
| PostgreSQL, every change | Google's storage in the same region ([point-in-time recovery](https://docs.cloud.google.com/sql/docs/postgres/backup-recovery/pitr)) | Usually within 5 minutes | 7 days |
| PostgreSQL, whole | A [backup vault](https://docs.cloud.google.com/sql/docs/postgres/backup-recovery/backup-options) in a second Google project and another region | Every 6 hours | 30 days |
| Keys and secrets | Secret Manager, and a copy the owner keeps offline | At every change | As long as data needs them |
| Audit checkpoints | Their own locked bucket (ADR 0006) | Every 5 minutes | A year |
| Ids of closed accounts | A bucket in the second project | At every closing | 40 days |

- PostgreSQL also holds Keycloak's data and the outbox, so they come along.
- Once the vault is [locked](https://docs.cloud.google.com/backup-disaster-recovery/docs/concepts/backup-vault), nobody can shorten its 30 days, and its copies outlive the project they came from. So neither a mistake nor a stolen administrator's account ends both.
- The database's disk uses Google's own key. With a key of ours, a copy [couldn't be opened](https://docs.cloud.google.com/sql/docs/postgres/backup-recovery/restore) while our region is down.
- Not copied: Redis (everything in it runs out), Kafka (see below), traces and metrics.

## What we accept

| What happens | May be lost | Back within |
|---|---|---|
| One copy of the server, Redis or Kafka stops | No payment. Codes and messages come late | It restarts by itself |
| The database is broken, or a mistake ruined data | About 5 minutes | 4 hours |
| The region or our Google project is gone | 6 hours | 24 hours |

These are goals until a drill has measured them.

**What it costs.** Google's backups only store what changed since the last one. From the price list, we expect a few dollars a month, inside the $140. A standby database would save the 4 hours and doubles the price of the database, so the test period goes without. **Before real money, decide again** about the standby and about losing 6 hours.

## Keys

**Losing `Keys:DataProtection`, or the key that phone numbers are found with, loses every account,** however good the backup is. ADR 0002 lists both. So:

- Secret Manager keeps every old version. We switch on that destroying one [waits 30 days](https://docs.cloud.google.com/secret-manager/docs/delay-destruction-of-secret-versions). KMS does that by itself.
- The owner keeps a copy offline, encrypted, in two places, and never beside a copy of the database. Together they would open everything.
- If KMS opens the keys of Data Protection one day, no certificate is left to copy. Then each new key is also written out for the offline copy ([key escrow](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/extensibility/key-management), part of Data Protection).
- Keys that only sign, for banks and checkpoints, aren't copied. They are replaced.

## Coming back

Putting a backup back turns time back, and the banks don't turn with it. In this order, before anybody gets in:

1. **Restore into a new database.** Nothing is sent to banks or people yet.
2. **Close again** every account on the list of closed ones. That is how deleted customers stay deleted. After 30 days no copy of them is left, and the privacy page says so.
3. **Fetch the banks' statements** since the backup. A payment of ours that the database doesn't know becomes a case, and two staff members add it back from the statement.
4. **Ask about every open payment,** and only then send again, with the same reference.
5. **Sign everybody out, and limit everybody to 5,000 lira for 24 hours.** Freezes, new PINs and removed phones, staff and cashiers since the backup are forgotten, so a thief could be back in. The admin checks the staff list by hand.
6. **Start a new audit chain** (ADR 0006), and send the kept events again.
7. **Open,** and tell people that payments from the lost minutes may be missing and that they should look at their bank before paying again.

## Events

Kafka runs as a single server until real money. It can lose an event it already took, because it writes to memory first and [counts on other servers](https://kafka.apache.org/43/operations/hardware-and-os/) to have a copy. So the outbox in PostgreSQL **keeps sent events for 7 days**, and they can be sent again. Everything that reads events ignores one it has seen, so sending too many again does no harm.

## The drill

Before the launch, and then every three months: restore the newest copy from the vault into an empty project, start the server on it, open one encrypted value **with the offline keys**, run `audit-check` and the ledger check, and write down how long it took. Then delete the project. A drill that misses a goal is a bug.

## Considered

- **Cloud SQL's ordinary backups.** Whoever can delete the project can delete them too.
- **`pg_dump` to a bucket.** It needs a role that sees every customer's rows (ADR 0001). Google's backups don't, so we don't make that role.
- **Keeping backups for a year.** Deleted customers would stay in them for a year.
- **Trusting Kafka's copy of an event.** With one server there is none.
