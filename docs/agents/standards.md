# Standards and tools

We follow public standards and use the tools most teams use, instead of inventing our own. This page says which, and where.

## Choosing a tool

Before writing a part yourself, look for the standard one: first in the framework, the browser, PostgreSQL or Redis, then in the library most teams use. It has to be widely used, maintained, free and allowed by `.github/dependency-review.yml`. A small project with few users doesn't count.

Write it yourself only if nothing fits, and say in the pull request what you looked at and why it doesn't fit.

Chosen so far:

- **Customers' sign-in:** ASP.NET Core Identity, with its cookie and sessions in PostgreSQL. **Staff:** Keycloak.
- **Face ID and fingerprint:** the passkeys of ASP.NET Core Identity on the server, and `@simplewebauthn/browser` in the app, because browsers from before 2025 can't read the server's options by themselves. What a phone signs for a payment, `fido2-net-lib` checks, because there the challenge is ours (ADR 0004).
- **The lock and its refusal:** ASP.NET Core's authorization, with one requirement in the default policy.
- **Encryption of personal data:** ASP.NET Core Data Protection. **Keyed hashes:** HMAC-SHA-256, with a key for each purpose from HKDF (RFC 5869).
- **Work at fixed times:** Quartz.NET. A payment that waits for a bank keeps its state in PostgreSQL, so no workflow engine such as Temporal is needed.
- **Codes for sign-up:** Telegram Gateway, and Infobip for SMS, which is off. **Bot check:** ALTCHA, with its libraries for .NET and the browser. ADR 0009 has the comparison.
- **Events:** CAP, on PostgreSQL and Kafka, with Confluent's client. ADR 0011 compares it with Wolverine.
- **Notifications to phones:** `Lib.Net.Http.WebPush`. **Emails:** MailKit and MimeKit, over SMTP to any provider, and ASP.NET Core's `HtmlRenderer` for the page, from a `.razor` file. **The inbox of a developer's computer:** Mailpit, reached in the same way.
- **QR codes:** EMVCo's format, `uqr` to draw them, and to read them the browser's own Barcode Detection API, or `barcode-detector` (ZXing-C++) where there is none. ADR 0012 has the comparison.
- **Random tests:** FsCheck, in ordinary xUnit tests.
- **Calls to others:** `Microsoft.Extensions.Http.Resilience`, on Polly.
- **Installing the app and opening it offline:** Workbox, through `vite-plugin-pwa`. The icons come from our own `pnpm brand` and not from `@vite-pwa/assets-generator`: that one needs `sharp`, which brings a library under the LGPL, a licence that isn't on our list. It also can't make our SVG files or the pictures of the brand guide.
- **Limits for the app's downloads:** `size-limit`. **Compressed copies of its files:** `vite-plugin-compression2`.
- **Components:** shadcn/ui on Base UI.
- **Forms:** Base UI's `Form` with a Zod schema, and React Hook Form as soon as a form needs it.
- **React hooks:** React's own first, then those of the libraries we already have (TanStack, Zustand, Base UI), then `@mantine/hooks`, for example for a media query, a timer or the page's title. Only what none of them has is written here.

## The API

- **HTTP:** RFC 9110 and 9111. RFC 9205 is the advice for designing an API on it.
- **Errors:** problem documents, RFC 9457.
- **Dates and times:** RFC 3339. **Ids:** UUIDs of version 7, RFC 9562. **Languages:** RFC 5646.
- **Doing something twice:** the `Idempotency-Key` header, [draft 09](https://datatracker.ietf.org/doc/draft-ietf-httpapi-idempotency-key-header/09/). `money.md` says how.
- **Limits:** a refused request gets status 429 (RFC 6585) with `Retry-After`. Signed-in people also get the `RateLimit` and `RateLimit-Policy` headers, [draft 12](https://datatracker.ietf.org/doc/draft-ietf-httpapi-ratelimit-headers/12/). Never send those two before a phone number is proven, because they would tell a stranger whether somebody uses Payzo.

The two drafts aren't RFCs yet, so they can still change. When a new version comes out, read what changed and update the number here.

## Signing in

- **Customers:** a session on the server and a cookie, without OAuth, as RFC 10017 describes in section 7.1 for an app that talks only to its own server. `docs/adr/0003-signing-in.md` has the reasons.
- **Cookies:** RFC 6265, with the settings of RFC 10017, section 6.1.3.2, and its protection from other sites in section 6.1.3.3.
- **Codes by SMS:** the last line follows [origin-bound one-time codes](https://wicg.github.io/sms-one-time-codes/), so a phone fills the code in only at our address.
- **PINs:** Argon2id, RFC 9106, and the hash encrypted as NIST SP 800-63B-4 advises.
- **OAuth 2.0,** only where Payzo talks to banks and to Keycloak: the security advice in RFC 9700. The flow is authorization code with PKCE (RFC 7636), and tokens that are JWTs follow RFC 8725.
- **Face ID and fingerprint:** passkeys, the W3C's [Web Authentication](https://www.w3.org/TR/webauthn-3/).
- **Codes from staff's authenticator apps:** RFC 6238.

## Banks

This is what Payzo and our gateway speak (ADR 0004). A bank's own interface may do less, and ADR 0008 says what then happens.

- **Messages:** ISO 20022.
- **Signatures on messages:** each message travels in a signed JWT (RFC 7519, RFC 7515, ES256), and public keys come as a key set (RFC 7517) or are handed over in person, with their fingerprint (RFC 7638). What is kept of them is a nested JWT: the signed one inside an encrypted one (RFC 7516, ADR 0010).
- **Linking an account:** the [FAPI 2.0 Security Profile](https://openid.net/specs/fapi-security-profile-2_0-final.html), with OpenIddict on both sides: its server in the gateway, and its client in Payzo. **Giving the permission back:** RFC 7009.
- **Asking how a payment stands, and whose account a number is:** a token that stands for no person, from OAuth's client credentials (RFC 6749, section 4.4), bound to Payzo's certificate like the others. There is one for each of the two.
- **What a bank says by itself:** the same signed JWTs, brought with `POST`. RFC 8935 is the standard for that way of sending them, and we follow it in what is refused with 400. We answer 204 where it has 202, and in problem documents like everywhere else.
- **What a phone signs for a payment:** a hash of JSON in its canonical form (RFC 8785), with a salt as in SD-JWT (RFC 9901). The bank gets the key as COSE (RFC 9052), as the phone has made it.
- **References:** the payment's id as `EndToEndId`, and a `UETR`, which is a UUID of version 4 (RFC 9562).

## QR codes

- **What stands in one:** EMV® QR Code Specification for Payment Systems, Merchant-Presented Mode, [version 1.1](https://www.emvco.com/emv-technologies/qr-codes/). Its checksum is CRC-16 with the polynomial 1021 (ISO/IEC 13239).
- **How it is drawn:** ISO/IEC 18004, level M, with four free squares on each side.
- **Reading them in a browser:** the [Barcode Detection API](https://wicg.github.io/shape-detection-api/#barcode-detection-api), a draft that Chrome on Android has. **Keeping the screen on:** the W3C's [Screen Wake Lock](https://www.w3.org/TR/screen-wake-lock/).

## Notifications and email

- **Push:** RFC 8030, encrypted as in RFC 8291, with our key as in RFC 8292. What is inside is the W3C's [declarative push message](https://www.w3.org/TR/push-api/), a draft of 21 November 2026: look again when a new version comes out.
- **What an email looks like:** RFC 5322, with plain text and HTML side by side as MIME wants it (RFC 2045, 2046 and 2047). It says that a program wrote it (`Auto-Submitted`, RFC 3834), in which language (`Content-Language`, RFC 3282), and has the same `Message-ID` if it goes out twice. The HTML has the language and the direction at its first element.
- **How it is sent:** SMTP (RFC 5321) with a password (RFC 4954), over TLS from the start or after STARTTLS (RFC 8314, 3207). Why somebody refuses it stands in the enhanced status codes (RFC 3463, with [IANA's list](https://www.iana.org/assignments/smtp-enhanced-status-codes/)).
- **Who it is from:** SPF (RFC 7208), DKIM (RFC 6376) and DMARC (RFC 9989), so nobody can send email in Payzo's name. They come with the provider (#58).

## Online

- **Encrypted connections:** TLS as RFC 9325 advises, and HSTS (RFC 6797).
- **Tokens and cookies never travel unencrypted:** RFC 10095. The API refuses plain HTTP instead of redirecting it.
- **Reporting a weakness:** `/.well-known/security.txt`, RFC 9116.
