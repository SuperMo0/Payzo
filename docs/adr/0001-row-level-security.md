# The database decides whose rows a request may see

One query that forgets its filter would show somebody else's data. So PostgreSQL checks every row itself. Each transaction says which customer it is for (`payzo.customer_id`, which ends with the transaction), and a policy on each table with customer data shows only that customer's rows. The servers' role, `payzo_app`, owns no table and can't get around a policy, and `FORCE ROW LEVEL SECURITY` holds the tables' owner to it too. With no customer set there are no rows.

EF Core sets the customer when a transaction starts, and refuses a query outside one, because that query would see nothing and nobody would know why.

## The five other doors

Three questions come before anybody knows who the customer is, and a fourth is about somebody else. Each has a policy that shows one row, for reading only, to a transaction that already knows a secret about it. None of them can list anything.

- **Who has this number?** `sign_in` on `customers` shows the row with the keyed hash in `payzo.phone_lookup`.
- **Whose cookie is this?** `session_key` on `sessions` shows the row with the hash in `payzo.session_key_hash`.
- **Whose payment does this bank mean?** `by_reference` on `payments` shows the row whose UETR is in `payzo.payment_uetr`. A bank that speaks first names it (ADR 0004), and nobody can guess it: the server makes its 122 bits from the payment with a secret key (ADR 0004), and only Payzo and the banks of this payment know them. `ToldPayments` is the only place that uses it, and takes only the payment's id and its payer. Everything else is done as the payer.
- **Whose QR code is this?** `shown_code` on `qr_codes` shows the row whose id is in `payzo.shown_code`. Whoever scans a code belongs to another customer, and the id is 128 random bits that only stand in the code (ADR 0012). `QrCodeStore` is the only place that uses it.

The fifth one can list, because somebody has to take care of payments that have no ending yet, whoever they belong to. `unfinished` on `payments` shows those, and one that has ended as long as the banks still have something to say about it (`told_at`), for reading only, to a transaction that says so (`payzo.looks_for_unfinished`). It is used in one place (`CarryPayments`), which takes only their ids, their payers and their banks from it, and how many there are. Everything else is done as the payer.

## The worker has a user of its own

The servers answer the internet, and the worker doesn't. It tells people what became of a payment (ADR 0011), and for that it has to find out whose payment an event is about. No server needs to. So the worker signs in as `payzo_worker`, and the sixth door is only for that user: **`announced` on `payments` shows the one payment whose id the transaction names,** for reading only, and of it nothing but the ids of the two people. This door can't list anything either. But the worker also reads `events.published`, where the ids of all payments of the last days stand: see "What stays" below. Then it goes on in a transaction for each of the two, like everybody else.

This is all that `payzo_worker` can do. `RowLevelSecurityTests` compares it with the database, table by table and column by column, and turns red if there is more:

| Table | It can |
|---|---|
| `payments.payments` | Read `id`, `customer_id` and `recipient_id` of that one payment |
| `payments.records` | Read those of the customer that its transaction is for: what this person sees of a payment. Names, note and the end of the account number are encrypted, and it needs the whole row to check the seal |
| `payments.money_back` | Read those of the customer that its transaction is for: how much of a completed payment went back, when, and for the payer why |
| `accounts.sessions` | Read `id`, `customer_id`, `signed_in_at` and `last_used_at` of that customer's |
| `notifications.choices` | Read that customer's |
| `notifications.phones`, `phone_addresses` | Read and delete, of phones only that customer's |
| `notifications.emails` | Read that customer's, and change `refused_at` |
| `notifications.new_emails` | Read that customer's, change `state`, `code_hash` and `code_ends_at`, and delete. Of all other customers, it can delete the rows that are older than a day, and see none |
| `notifications.notices` | Read, add and delete that customer's |
| `notifications.messages` | Read and add that customer's, and change `tries`, `not_before`, `sent_at` and `dropped_at` |
| `events.published` | Read and delete, and change `Content`, `Retries`, `ExpiresAt` and `StatusName`: CAP writes into these what became of an event |
| `events.received` | The same, and add |
| `security.data_protection_keys` | Read. They are encrypted with a certificate |

So it reaches no PIN, no cookie, no phone number, no ledger, and of a bank account only the last digits in a record, and changes nothing about a payment. The servers, for their part, can only add events, and can't read them or see whom the worker told what.

**The seventh door is only for deleting.** An email address that nobody has confirmed goes after a day, whoever it belongs to. `unconfirmed_for_a_day` on `new_emails` lets the worker delete those, and counts by the database's own clock. PostgreSQL asks for the right to see a row as soon as a `delete` names one of its columns, and the worker has none for these. So `ForgetNewEmails` says only `delete from notifications.new_emails`, which looks like all of them and deletes the old ones.

**What stays: whoever takes the worker over can read a lot.** The events of the last 7 days have the ids of their payments, each of these leads to two people, and the worker can name any customer. So one after the other they can read all records of everybody who paid or was paid in that week: who, how much, when, the note and the last digits of the account. The worker has the certificate that opens these names and notes, because it writes the messages. It can also read the email address of anybody who has added one, and send notifications and emails to those people. A server that was taken over reads as much of anybody who uses it. What protects the worker is that nobody can talk to it: it has no endpoints and takes only events and the short answers of four push services and of the provider that sends our emails. And it gets no key for banks, so it can neither pay nor speak in Payzo's name to a bank (`Keys.Validator`).

## Considered

- **Filters in the code only**, such as EF Core's global query filters. Raw SQL and one forgotten line get past them.
- **Setting the customer on the connection** instead of the transaction. Connections are shared, so the next request could inherit it.
- **A database role for each customer.** The pool would need a connection for each.
- **A function with more rights** (`security definer`) for these two. `FORCE` applies to its owner too, so it would need a role that can get around every policy.

## Consequences

- Every query needs a transaction, which costs two more trips to the database: one to say who the customer is, and one to end it.
- **Doing something for somebody else than the one who asks,** such as finding the account where a recipient gets money, needs no policy: the server opens a scope for that customer (`CreateScopeFor`), whose transactions see only their rows. What it finds goes to the one who asked only if they may know it.
- **Saving something for two people at once,** such as a payment that arrives, needs no policy either. The transaction changes its customer in the middle (`AsCustomerAsync`) and changes back. So each half sees and writes only the rows of one person, and both are saved together.
- Work that has to find rows of many customers, such as a nightly job, needs a policy of its own. `RowLevelSecurityTests` lists every such door and every table without a policy, and fails when there is a new one.
- A migration that changes customers' rows sees none of them. It has to say `alter table … no force row level security` before and `force` after, in the same transaction.
- `pg_dump` refuses tables whose rows it can't all see. So only an export with it would need a role with `BYPASSRLS`. We have none, because Google Cloud SQL makes its own backups without one.
