# 21. The same app, on the internet

Payzo runs on a developer's computer with one command. So why not copy that to a machine on the internet, and be done? Because a developer's computer is friendly, and the internet isn't.

## What it does

Anybody can open the demo, make up a phone number, and send test money around. The page shows them the code that a real person would get in Telegram.

## Where things are

| Place | What is in it |
| --- | --- |
| `deploy/demo/README.md` | How to make such a machine, and how to stop it. |
| `deploy/demo/compose.yaml` | What is different from a developer's computer. |
| `deploy/demo/make-settings.sh` | Makes the keys and passwords. |
| `.github/workflows/demo.yml` | Builds the demo, visits it, and offers it to the machine. |
| `src/Payzo.Server/Modules/Accounts/Codes/ScreenCodes.cs` | The code that isn't sent. |

## Ideas worth knowing

**A key that everybody has.** The keys for developers stand in our repository, and everybody can read them there. With them, somebody could sign in as anybody. So each has "local-only" written into it, and the server looks for that word when it starts. On the internet it says no and stops. The machine makes its own keys, once, and nobody else ever sees them. A lock is worth something only if you didn't publish the key.

**One door.** The stack has more than ten programs: a database, two banks, a program for messages. On the internet only one of them has a door to the street, Caddy. All others hear only each other. You can't break into a door that isn't there.

**The name on the door.** `https` needs a certificate: a paper that says "this machine really is payzo.example". Caddy asks for it by itself, at a free office called Let's Encrypt. The office looks whether the name really leads to our machine, and signs. A few seconds later the lock appears in your browser.

**Who is asking?** Caddy passes each visit on to the program behind it. From there, everybody seems to come from Caddy. So Caddy writes the visitor's address on a note. But anybody can write such a note, also the visitor, with a false address. So the program behind believes the note only if it comes from Caddy's side.

**Build once.** GitHub builds the images, starts exactly these, and lets two made-up people send each other money. Only if that works does the machine get them, and it gets the same ones, not new ones built from the same code. Otherwise you test one thing and run another.

**A small machine.** We guessed that the demo needs 8 GB of memory. Then we measured: about 1 GB, once the screens for monitoring are left out. A guess costs you every month. Measuring costs five minutes.

## How we know it works

- **Two visitors.** A test signs up two people with the codes that the page shows. Each opens an account at the test bank, and one pays the other.
- **Closed doors.** The same test tries the addresses that nobody may reach.
- **Real people are safe from this.** Another test starts the server as production with codes on the screen. It has to refuse.

## Try it

1. Follow "Try it on your computer" in `deploy/demo/README.md`.
2. Look into `/tmp/payzo-demo/server.env`. Those are your keys. Start it a second time: they are still the same.
3. Now change `ASPNETCORE_ENVIRONMENT` from `Staging` to `Production` in `deploy/demo/compose.yaml` and start again. Read what `docker compose logs server-1` says.
