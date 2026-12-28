# QR codes say who gets the money, and nothing about them

Everybody has one code of their own. Somebody scans it, sees the full name that the bank has, and pays as with a phone number (`Modules/Payments/QrCodes`). A code gets printed, photographed and sent on, so it has to be good for years, and harmless in anybody's hands.

## The format

**EMVCo's,** as the payment codes of most countries: EMV® QR Code Specification for Payment Systems, Merchant-Presented Mode, version 1.1. A network or a bank that reads such codes can learn to read ours, and shops (#51) can use the same one with an amount.

| Field | What stands there | Why |
|---|---|---|
| 00, 01 | `01`, `11` | The version, and that the code can be used many times |
| 26 | Our name `7efcdaee36324305b71a3990ab027820`, and the id | See below |
| 52, 53, 58 | `0000`, `760`, `SY` | No kind of shop, Syrian pounds, Syria |
| 59, 60 | `Payzo`, `SY` | The name and the city of the shop. They have to be there |
| 63 | The checksum | It finds what was read wrong. It has no key, so anybody can make a good one |

- **The id is 128 random bits.** It says nothing about the person, and nobody can guess one. A new code gets a new id, and the old one leads to nobody.
- **No name of a person.** Anybody could write another one into a code and make the checksum again. So a payer reads only the name that the server says, before anything else (ABUSE-4). A picture that somebody shares has their name below the code, for people. No program reads it.
- **Our own name is a random number** (a UUID, which 4.7.11.2 allows) and not a web address: Payzo can move to another address, and printed codes stay.
- **Everything else has to be exactly as we write it.** A code with a good checksum and an amount, another currency or another name counts as damaged. If a server doesn't know what something means, it must not take money as if it weren't there.

**The checksum and the fields are our own code,** about 60 lines: .NET has only CRC-32 and CRC-64, and none of the packages for this format has 25,000 downloads. EMVCo's own example is the test.

## Whose code it is

`payments.qr_codes` has one row for each person: the id, whose it is, and a keyed hash over both. Without that hash, whoever can write to the database could give somebody else's code to themselves. Scanning needs a door of its own in PostgreSQL, because the code belongs to somebody else (ADR 0001).

**Scanning doesn't use up the twenty new people a day.** That limit keeps somebody from typing phone numbers one after the other to collect names. Nobody can try 128 random bits, and whoever has a code got it from its owner. So scanning has a limit of its own, 100 new codes a day, which only keeps somebody from trying for long.

## How it is drawn

**45 squares on each side, dark on white, in both themes, with nothing in the middle.** We measured that in December 2026, with 414 bad pictures of each (small, blurred, pale, tilted, with glare) and six readers:

| | ZXing-C++ | jsQR | OpenCV |
|---|---|---|---|
| **Level M, 45 squares, as we have it** | 358 | 320 | 266 |
| Level M, 49 squares, with `Syria` for the city | 339 | 299 | 248 |
| Level L, 41 squares | 370 | 326 | 287 |

- Level L reads a little better from far away, but loses more to a strong glare, and a printed code gets dirty.
- **A logo in the middle, or round dots, cost readers.** Both need a higher level and so smaller squares. In 180 such pictures ZXing-C++ found 153 codes without a logo and 142 with one, OpenCV 106 and 79. With dots, ZXing for JavaScript went from 122 to 95.
- **Capitals would make it smaller,** because QR has a shorter way to write them. EMVCo forbids it (4.12.1.1): byte mode only. `uqr` does that by itself with a text like ours, and is small (3.5 kB). The `qrcode` package, which more people know, does it only when it is told to.

**We couldn't try it with real cheap phones.** The first person who holds one should.

## What reads it

**The browser's own `BarcodeDetector`** where there is one that knows QR codes: Chrome on Android with Google's services. **Everywhere else `barcode-detector`,** which has the same functions and is ZXing-C++ inside. That is every iPhone, and Android phones without Google.

| | Read of 180 | Download | Last release |
|---|---|---|---|
| **`barcode-detector`** (MIT, and Apache 2.0 for ZXing-C++) | 153 | 337 kB | December 2026 |
| jsQR | 139 | 27 kB | April 2021 |
| ZXing for JavaScript | 122 | 21 kB | April 2026, only repairs |
| `qr` | 120 | 15 kB | September 2026 |

- **It is WebAssembly,** which our content policy refuses. We didn't open that for the whole app. The reader runs in a worker, and a worker has the policy that comes with its own file: `web/Caddyfile` lets this one file run WebAssembly and fetch it from our address, and nothing else. Safari does the same (`Worker::didReceiveResponse` in WebKit, also in the version of Safari 16.4), and `journeys.spec.ts` shows it in WebKit.
- **By itself the library fetches its other half from a public address.** Ours comes from our own, and `scan.spec.ts` looks at every address that Scan asks.
- **A picture from the phone is made smaller first,** to 3,000 pixels on its longer side. An older iPhone can't give the reader more, and nobody needs more to read a code.
- **It comes only with Scan,** and only for a phone that needs it. The phone doesn't keep it for later without a connection, because then nobody can say whose code it is.

**A text that isn't a code of Payzo never leaves the phone.** The app only looks whether our name stands in it. A code for a Wi-Fi network has its password in it, and a link can lead anywhere, so the app opens nothing, shows nothing of it, and asks nobody. The server decides everything else.

## Consequences

- Linux has no `BarcodeDetector`. So the tests show that the app asks it rightly and what happens when it fails, and not how well it reads.
- The camera is on only while somebody aims it. `camera.ts` is the only place that may ask for it, and lint refuses it everywhere else.
- #51 adds codes with an amount and for shops: another kind in `QrCodeText`, beside the one for a person. Codes from today stay as they are.
- #44 has to delete the row when somebody closes their account.
