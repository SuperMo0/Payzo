# The database decides whose rows a request may see

One query that forgets its filter would show somebody else's data. So PostgreSQL checks every row itself. Each transaction says which customer it is for (`payzo.customer_id`, which ends with the transaction), and a policy on each table with customer data shows only that customer's rows. Our role, `payzo_app`, owns no table and can't get around a policy, and `FORCE ROW LEVEL SECURITY` holds the tables' owner to it too. With no customer set there are no rows.

EF Core sets the customer when a transaction starts, and refuses a query outside one, because that query would see nothing and nobody would know why.

## The one other door

Signing in has to find somebody before anybody is signed in. A second policy, `sign_in`, shows the row whose keyed hash of the phone number (`payzo.phone_lookup`) the transaction already knows, for reading only. It can't list customers.

## Considered

- **Filters in the code only**, such as EF Core's global query filters. Raw SQL and one forgotten line get past them.
- **Setting the customer on the connection** instead of the transaction. Connections are shared, so the next request could inherit it.
- **A database role for each customer.** The pool would need a connection for each.
- **A function with more rights** (`security definer`) for signing in. `FORCE` applies to its owner too, so it would need a role that can get around every policy.

## Consequences

- Every query needs a transaction, which costs two more trips to the database: one to say who the customer is, and one to end it.
- Work for more than one customer, such as a payment that touches two, or a nightly job, needs a policy of its own. `RowLevelSecurityTests` lists every such door and every table without a policy, and fails when there is a new one.
- A migration that changes customers' rows sees none of them. It has to say `alter table … no force row level security` before and `force` after, in the same transaction.
- `pg_dump` refuses tables whose rows it can't all see. Backups need a role with `BYPASSRLS`, used for nothing else.
