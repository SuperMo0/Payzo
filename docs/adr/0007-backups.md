# Backups go where the app can't reach them, and coming back is practised

The ledger and the audit log can't be made again. So copies are kept apart from the database, the keys apart from both, and we practise putting them back. A backup that was never restored is only a hope.

**This page is for the test in Google's cloud.** With real money, the backups and the second site have to be in Syria too (`docs/spec.md`). What stays the same then: the copies apart, the order when coming back, and the drill.

## What is copied

| What | Where the copy is | How often | Kept |
|---|---|---|---|
| PostgreSQL, every change | Google's storage in the same region ([point-in-time recovery](https://docs.cloud.google.com/sql/docs/postgres/backup-recovery/pitr)) | Usually within 5 minutes | 7 days |
| PostgreSQL, whole | A [backup vault](https://docs.cloud.google.com/sql/docs/postgres/backup-recovery/backup-options) in a second Google project and another region | Every 6 hours | 30 days |
| Keys and secrets | Secret Manager, and a copy the owner keeps offline | At every change | As long as data needs them |
| Audit checkpoints | A locked bucket in the second project (ADR 0006) | Every 5 minutes | A year |
| Ids of closed accounts | A bucket in the second project | At every closing | 40 days |

- PostgreSQL also holds Keycloak's data and the outbox, so they come along.
- Once the vault is [locked](https://docs.cloud.google.com/backup-disaster-recovery/docs/concepts/backup-vault), nobody can shorten its 30 days, and its copies outlive the project they came from. But the second project's owner could still [lift the block](https://docs.cloud.google.com/resource-manager/docs/project-liens) on deleting it and delete it whole. So it belongs to a separate Google account that is rarely used (#57), and one stolen account can't end both.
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

**Losing `Keys:DataProtection` or `Keys:Hashing` loses every account,** however good the backup is. ADR 0002 says what they do. So:

- **The owner keeps a copy offline,** encrypted, in two places, and never beside a copy of the database. Together they would open everything.
- Secret Manager keeps every old version. We switch on that destroying one [waits 30 days](https://docs.cloud.google.com/secret-manager/docs/delay-destruction-of-secret-versions). That doesn't help when somebody deletes the whole secret: then every version is gone at once, and only the offline copy is left.
- Keys that only sign, for banks and checkpoints, aren't copied. They are replaced.
- **The private key of `Keys:BankArchive` is only in the owner's two places,** and never in Secret Manager or on a server. If it is lost, the kept messages of banks can't be read any more, and everything else goes on (ADR 0010).

## Coming back

Putting a backup back turns time back, and the banks don't turn with it. In this order, before anybody gets in:

1. **Restore into a new database.** Nothing is sent to banks or people yet.
2. **Start a new audit chain,** and confirm it outside the database (ADR 0006). Everything below writes records, and they belong in the new chain.
3. **Check the staff.** Everybody is signed out. The owner compares the list of staff, roles and cashiers with who should be on it, because a removed one may be back. Only then can staff sign in.
4. **Close again** every account on the list of closed ones. That is how deleted customers stay deleted. After 30 days no copy of them is left, and the privacy page says so.
5. **Fetch the banks' reports** since the backup, also for today (ADR 0004). A payment that the database doesn't know becomes a case, and two staff members add it back from the report.
6. **Ask about every open payment.** Nothing from before the backup is sent.
7. **Limit everybody to 5,000 lira for 24 hours.** Freezes, new PINs and removed phones since the backup are forgotten, so a thief could be back in. So is where money arrives.
8. **Ask each bank about each linked account,** whether its permission still counts. An account that was removed since the backup is there again, and money can arrive in it again, although its owner wanted Payzo out of it. Its bank has ended the permission, so that is how we find it. Delete each such account, and give nothing back for it. If money arrived there, the person has to choose another account, and until then nobody can pay them. What was linked since the backup is missing, and its permission is still open at the bank: ask the banks to end all that they gave after the time of the backup.
9. **Send the kept events again** (see below), **and open.** Tell people that payments from the lost minutes may be missing, and that they should look at their bank before paying again. Tell them also to look in Me whether all accounts there are still theirs, under which name, and where money arrives: a bank that was silent when somebody removed an account can't tell us about it.

## Events

Kafka runs as a single server until real money. It can lose an event it already took, because it writes to memory first and [counts on other servers](https://kafka.apache.org/43/operations/hardware-and-os/) to have a copy. So the outbox in PostgreSQL **keeps sent events for 7 days** after Kafka took them (`Events:KeepFor`), and one command sends them all again:

```sh
docker compose run --rm worker events send-again
```

Everything that reads events ignores one it has seen, so sending too many again does no harm. ADR 0011 has the details. After a restore, the database has also forgotten whom it told since the backup, so these people can hear of a payment a second time.

## The drill

Before the launch, and then every three months: restore the newest copy from the vault into an empty project, start the server on it, open one encrypted value and the newest kept message of a bank **with the offline keys** (an old one would open also if the server has had the wrong key since), run `audit-check` and the ledger check, and write down how long it took. Then delete the project. A drill that misses a goal is a bug.

## Considered

- **Cloud SQL's ordinary backups.** Whoever can delete the project can delete them too.
- **`pg_dump` to a bucket.** It needs a role that sees every customer's rows (ADR 0001). Google's backups don't, so we don't make that role.
- **Google's key service (KMS) instead of Data Protection's certificate.** No certificate would be left to copy, so every new key would need a way into the offline copy. Not now: look at it again before real money.
- **Keeping backups for a year.** Deleted customers would stay in them for a year.
