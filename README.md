# Payzo (بايزو)

An app that sends lira straight from one Syrian bank account to another. Payzo never holds anyone's money. It is being built ticket by ticket, on test banks with test money.

**Try it: [payzo.mwafak.dev](https://payzo.mwafak.dev)**

Tap **English**, and make up a Syrian phone number: nothing is sent, and the page shows you the code. The test bank gives you 250,000 test lira. To send some to somebody, take `0944 100 200`. [How the demo runs](deploy/demo/README.md)

## Run it

You need [Docker](https://docs.docker.com/get-started/get-docker/), and no accounts anywhere:

```sh
docker compose up --build --wait
```

Then open the app at <http://localhost:8080>, and its traces at <http://localhost:3000>. What would go to people's phones and mailboxes waits at <http://localhost:8025>. To stop it, run `docker compose down`.

If `migrate` stops and says that PostgreSQL has no user `payzo_worker`, your database is older than the worker, which came in December 2026. Run `docker compose down --volumes` once. That deletes the accounts and the test money on this computer, and the next start makes a new database.

Sign up with any Syrian mobile number, such as `0944 123 456`. No message is sent: the codes wait at <http://localhost:8080/api/v1/developer/inbox>, which exists only on a developer's computer. To link a bank account, tap **Link my bank** on Home. It leads to our own test bank, at <http://test-bank.localhost:8090>, where an account with test money takes one tap. Some computers don't know names that end in `.localhost`: then add the line `127.0.0.1 test-bank.localhost` to the hosts file.

Safari signs in only over HTTPS: run `docker compose --profile https up --build --wait`, and open <https://localhost:8443>.

## Read more

- [What each finished ticket does, in plain words](docs/learn/)
- [The logo and the colours, and how to use them](docs/brand/README.md)
- [How we work in this repository](AGENTS.md)
- [How to report a security problem](SECURITY.md)
