# The demo

Payzo on the internet for anybody who wants to look at it: test banks, test money, and a made-up phone number for each visitor. Nothing is sent. The page itself shows the code for signing up.

It is the whole stack of `compose.yaml` on one small machine. Payzo for real people gets a proper home with ticket [#58](https://github.com/SuperMo0/Payzo/issues/58).

## Make it

You need a Google account with a [billing account](https://console.cloud.google.com/billing). Open [Cloud Shell](https://shell.cloud.google.com) and paste:

```sh
curl -fsSL https://raw.githubusercontent.com/SuperMo0/Payzo/main/deploy/demo/create.sh | bash
```

It makes a project of its own with one machine (2 GB, in Belgium), and says the address at the end. After about ten minutes the demo is there. Google charges for the machine, its disk and its address as long as they exist: look at the first days in [Billing](https://console.cloud.google.com/billing).

**With a web address of your own:** put it at the end, `… | bash -s payzo.your-name.example`. At your registrar, let that name and `bank.payzo.your-name.example` lead to the address that it says (an A record for each). Use a name below your own one: browsers remember for a year that everything below it needs HTTPS. This also works later. But Face ID and linked accounts belong to the old address, so whoever has signed up by then starts again.

## Look after it

Every change on `main` reaches the demo by itself: `.github/workflows/demo.yml` builds the images, starts them, visits them as two people, and offers them. The machine looks for them every five minutes.

In Cloud Shell, with the project that `create.sh` named (`gcloud config set project payzo-demo-…`):

| | |
| --- | --- |
| See how the machine got ready | `gcloud compute instances get-serial-port-output payzo-demo --zone europe-west1-b \| tail -50` |
| See what the demo does | `gcloud compute ssh payzo-demo --zone europe-west1-b --tunnel-through-iap --command "sudo journalctl -u payzo-demo -n 50"` |
| Stop it for a while | `gcloud compute instances stop payzo-demo --zone europe-west1-b`, and `start` to go on. The disk and the address still cost a little |
| Make it larger | Stop it, `gcloud compute instances set-machine-type payzo-demo --zone europe-west1-b --machine-type e2-medium`, start it |
| Delete everything | `gcloud projects delete payzo-demo-…` |

## What is in here

| File | What it does |
| --- | --- |
| `create.sh` | Makes the project, the machine and its address in Google Cloud |
| `machine.sh` | Runs on the machine when it starts: installs Docker and the timer |
| `update.sh` | Runs there every five minutes: gets new images, if there are any |
| `make-settings.sh` | Makes the keys and passwords, once, on the machine. Nobody else has them, and there is no copy |
| `start.sh`, `compose.yaml`, `Caddyfile`, `server.json` | The stack itself |

There are no backups. If the machine is lost, so are the made-up people on it.

## Try it on your computer

```sh
echo "127.0.0.1 payzo.test bank.payzo.test" | sudo tee -a /etc/hosts
PAYZO_CERTIFICATES=local_certs PAYZO_SETTINGS=/tmp/payzo-demo deploy/demo/start.sh payzo.test
```

Then open <https://payzo.test>. Your browser warns you, because the certificate is made up too.
