# 1. The first working slice

Ticket [#25](https://github.com/SuperMo0/Payzo/issues/25)

## What it does

You run one command, open a web address and read "أهلاً بك في بايزو" (welcome to Payzo). That sentence is stored in a database. A server reads it and sends it to the app, which shows it.

It looks tiny, but every part of the real product is in place and connected. This is called a **walking skeleton**: each later ticket adds muscle to something that already walks, instead of joining big pieces together at the end.

## What starts when you run the command

`docker compose up --build --wait` starts these programs, each in its own container, which is like a small separate computer:

| Program | Its job |
| --- | --- |
| **web** (Caddy) | Gives your browser the app. Passes the app's questions on to one of the two servers. |
| **server-1** and **server-2** | Two identical copies of our own program. |
| **postgres** | The database, where records are kept. |
| **redis** | A very fast store for things that expire, such as sign-up codes later on. |
| **collector** and **traces** | Record what happened, so we can look at it. |

There is also **migrate**, which creates the database tables and then stops.

**Why two servers?** If one stops, the other carries on, and more can be added when it gets busy. That only works if neither remembers anything by itself, so everything worth remembering goes into the database or Redis. Running two from the first day shows us at once if we break that rule.

## What happens when the app opens

1. Your browser asks **web** for the app and gets it. The page is Arabic and runs right to left.
2. The app asks for `/api/v1/welcome`.
3. **web** gives that question to whichever server is next in turn.
4. The server reads the sentence from the database and sends it back.
5. The app shows it.

If no server answers, the app says that it can't reach Payzo and shows a button to try again. Try it: run `docker compose stop server-1 server-2`, reload the page, run `docker compose start server-1 server-2`, and press the button.

## Ideas worth knowing

**A contract between the app and the server.** The server writes a description of everything it can be asked, in `openapi/payzo.json`. A tool called Orval turns that description into code for the app. If someone renames a field on the server and forgets the app, a check fails before the change can be merged.

**Modules with walls.** The server is one program with six parts: Accounts, Banks, Payments, Ledger, Shops and Admin. Each part has a front door (its `Contracts`), and the others may only use that door. A test looks at the finished program and fails if one part climbs through another's window or touches its tables. This keeps the code easy to change, without the cost of running six separate programs.

**One shape for every error.** Whatever goes wrong, the server answers in the same format, a public standard called RFC 9457. The app needs to understand only one kind of error, and the details stay private.

**A trace.** Each request gets a number that travels with it from the app to the server and to the database. All the steps with that number, put in order with their times, are a trace. When something is slow, the trace shows which step was slow. Personal data is masked before a trace is saved. When a screen of the app breaks, that is recorded the same way: what kind of error it was and where in the code, never its message.

To see one, open the app, then go to <http://localhost:3000>. Choose **Explore**, then **Tempo**, then **Search**, and pick a trace from `payzo-app`.

**Two database users.** One user creates the tables, and the server signs in as another that may do only what it was allowed. Today it can read the welcome message and not change it. The same idea will later stop anyone, even our own server, from editing the payment records.

## How we know it works

- **Server tests** start the real server with a real database and Redis, and ask it questions as the app would.
- **Browser tests** open the app in a phone-sized browser, switch the servers off and on, and follow a trace.
- **Checks on every pull request** run all of these, and also look at types, style and formatting.

## Try it yourself

- Which server answered? Open two traces and compare `service.instance.id` on the server's steps.
- Rename `Message` in `src/Payzo.Server/Modules/Accounts/Welcome/GetWelcome.cs`, then run `scripts/api-client.sh --check`. What does it tell you?
