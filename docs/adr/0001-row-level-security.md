# The database decides whose rows a request may see

One query that forgets its filter would show somebody else's data. So PostgreSQL checks every row itself. Each transaction says which customer it is for (`payzo.customer_id`, which ends with the transaction), and a policy on each table with customer data shows only that customer's rows. Our role, `payzo_app`, owns no table and can't get around a policy, and `FORCE ROW LEVEL SECURITY` holds the tables' owner to it too. With no customer set there are no rows.

EF Core sets the customer when a transaction starts, and refuses a query outside one, because that query would see nothing and nobody would know why.

## The three other doors

Two questions come before anybody knows who the customer is. Each has a policy that shows one row, for reading only, to a transaction that already knows a secret about it. Neither can list anything.

- **Who has this number?** `sign_in` on `customers` shows the row with the keyed hash in `payzo.phone_lookup`.
- **Whose cookie is this?** `session_key` on `sessions` shows the row with the hash in `payzo.session_key_hash`.

The third one can list, because somebody has to take care of payments that have no ending yet, whoever they belong to. `unfinished` on `payments` shows those, for reading only, to a transaction that says so (`payzo.looks_for_unfinished`). It is used in one place (`CarryPayments`), which takes only their ids, their payers and their banks from it, and how many there are. Everything else is done as the payer.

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
