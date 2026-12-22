# Payzo (بايزو)

An app that sends lira straight from one Syrian bank account to another. Payzo never holds anyone's money. It is being built ticket by ticket, on test banks with test money.

## Run it

You need [Docker](https://docs.docker.com/get-started/get-docker/), and no accounts anywhere:

```sh
docker compose up --build --wait
```

Then open the app at <http://localhost:8080>, and its traces at <http://localhost:3000>. To stop it, run `docker compose down`.

## Read more

- [What each finished ticket does, in plain words](docs/learn/)
- [The logo and the colours, and how to use them](docs/brand/README.md)
- [How we work in this repository](AGENTS.md)
- [How to report a security problem](SECURITY.md)
