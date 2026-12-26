# Codes come by Telegram, with limits that strangers can't turn against the owner of a number

A code proves that somebody holds a phone. Sending one costs money, tells a stranger a little about a number, and fills somebody's Telegram. So the server decides who gets one (`Modules/Accounts/Codes`).

## How codes are sent

**Telegram Gateway** carries them. Payzo first asks whether the number can get messages. If it can't, the person hears that codes only come by Telegram for now. The question costs as much as the message, and the message is then free, so each code is paid for once.

- **Each call may take 2.5 seconds,** because the app waits ten for the whole answer. Only the message itself is repeated after a lost answer: one request id is good for one message, so nobody gets two. The question is never repeated, because it could cost money twice. After many failures nobody asks Telegram for 15 seconds, then twice as long each time, up to five minutes. Until then people hear at once that it doesn't work.
- **Reports** from Telegram count only with its signature and a time within five minutes. They say whether a message arrived and whether the money came back. They can come twice or in any order.
- **What certainly never reached them is free:** no connection, no such address, or the wrong server behind it. We know it because .NET hasn't taken the question yet, so an outage of the network costs nothing.
- **Of the rest, only a clear no is free.** If a page of somebody in between comes back, or nothing, we may have paid. So it counts for the day's money. After ten such questions within half a minute, a server asks less and less, down to 12 an hour. But 16 of them are all that sign-up may cost in a day of 20 cents. So if Telegram answers with nonsense for a while, sign-up is paused until the next day, also if Telegram is back sooner.
- **Telegram writes the message.** We can only give it the code. So the warning not to pass it on, and to type it only at Payzo's address, stands on the screen where people type it, and in our SMS.
- **Telegram has no list of its errors.** Those that start with `PHONE_NUMBER_` count as "this number has no Telegram". All others are ours to fix, such as an empty account, and stand in the log as errors. #57 has to try this with a real number that has no Telegram.

**In the demo nothing is sent** (`deploy/demo`): the page shows the code to whoever asked for it, because its visitors are anywhere in the world and make a Syrian number up. That is `SignIn:CodeSender` = `Screen`, and a server that runs as production refuses to start with it. WhatsApp was no way around that: its business messages can't go to Syrian numbers (looked at in December 2026).

**SMS** goes through Infobip, after Telegram, for numbers it can't reach and for when it is down. It is off. The description of `SignIn:Sms:IsOn` says what has to happen before anybody switches it on, and the server doesn't start with SMS alone.

**Both are called by hand,** with .NET's own `HttpClient`. For Telegram Gateway we found only small libraries by single people. Infobip has a package of its own, but it covers all their products, and we need one call.

**An email can never prove a number.** What sends codes gets a phone number and nothing else, and there are only these two channels.

Every message is a row in `accounts.sent_messages`: channel, result, cost, and the number with only its last three digits. It is written before the message goes out.

## Who gets one

| Limit | Value | Why this much |
|---|---|---|
| Codes for a number | 5 an hour, 10 a day | Enough for somebody who mistypes and waits. Nobody's Telegram fills up |
| Wrong codes for a number | 5 an hour, 10 a day, over all its codes | A stranger who tries every day finds a code about once in 50,000 days |
| Codes for one phone | 10 an hour, 20 a day, for all numbers | A family can sign up together |
| Codes for one internet address | 120 an hour | See below |
| Money | 20 US cents a day, for now | About 20 codes by Telegram, enough for trying Payzo out. See below |

Hours and days are those of the clock, so twice as many can come close together where two meet. All are settings.

**A stranger can't use up what the owner needs.** Three things see to that:

- **A phone that has proven a number is counted for itself,** with a cookie that stays after signing out ([OWASP's device cookies](https://owasp.org/www-community/Slow_Down_Online_Guessing_Attacks_with_Device_Cookies)). ASP.NET Core Identity can also remember a browser, but only for an account, and here nobody has one yet. Ours holds a random id and, for each number, a keyed hash that nobody can read. Whatever strangers do with the number, this phone still gets its codes. The cookie opens nothing.
- **On a new phone, the strangers' messages are the proof.** Whoever types a code from one that arrived gets another, whatever the limit of the number or of the address says. That code only sends a message to the same phone, so guessing one is worth little: about ten of a million are good at a time, so it takes some hundred thousand tries, each with a sum, for one more message and five tries at its code. Wrong ones count for the phone and the address, but not any more once the limit of the address is full. A new code still works only in the browser that asked for it.
- **What never arrived doesn't count.** If the owner's phone was off, they have no code to type. Telegram reports such a message as expired after five minutes, and then the number gets that code back. The code itself is forgotten, because it proves nothing: otherwise a stranger could collect hundreds while the phone is off, and guess one of them.

What stays: with ten wrong guesses at codes that never arrived, a stranger can still keep a new phone out until the next day. And the third rule has a price: a stranger who uses up the five codes and gets a sixth a few minutes later knows that the owner's Telegram was off, and can go on asking while it is. Telegram gives the money back, and the limits of the stranger's phone, of their address and of the day still hold. Whether an expired message can still arrive later, #57 tries.

**The first try at a code always counts,** also after strangers have used up the tries they share. Otherwise they could spoil the code that the owner is just typing. No more codes are sent then, so strangers get at most one more guess for each code that is already out: about 19 a day, all in all.

**Whoever proves a number takes what they used out of the strangers' count.** Otherwise a stranger would get one code less than for other numbers, and know that somebody here uses Payzo. That holds for everything within one sign-in, also when the person goes back and types the same number again. What stays: strangers can notice that somebody asked for a code and never typed it.

**An internet address isn't a person.** In Syria a mobile network may put a whole city behind one. So this limit only slows a flood from one place. It doesn't protect the money of a day, as long as that is 20 cents: one address can use it up within minutes, and even one phone within two hours. It ends with the hour, doesn't count phones that have proven the number, and ignores addresses that aren't on the internet. But it can be held full: questions about numbers without Telegram cost nobody anything and still count, because each answer tells a stranger something. Somebody who asks 120 of them every hour keeps every new phone behind the same address from getting a first code. Only a received code gets past that.

**A day has 20 cents** (`SignIn:DailyBudgetUsd`), which is what the owner chose for the start. In Telegram that is 20 codes: 16 for everybody, and the last fifth, four, for phones that have signed in before, three a day for each number. So a day has room for about 16 new people, and one stranger who wants to can take it all within minutes. Then nobody new gets in until the next day. That is fine while a few people try Payzo out. **Raise it before inviting many people:** `PAYZO_CODES_USD_A_DAY` in `.env`, and a restart. It needs no new release.

**When the money of the day is used up,** sign-up pauses until the next day, at three at night in Damascus. The log says so once, as critical, and the metric `payzo.codes.paused` counts each request. Bots that spend it all keep out everybody whose phone hasn't proven its number until then: new people, and customers with a new phone or deleted cookies. And somebody with many numbers of their own could use up the last fifth too. The budget counts money and not messages, because an SMS may cost 35 times as much. At 20 cents a day no SMS fits in, so the server doesn't start if SMS is on and one costs more than sign-up may. Telegram's account is prepaid, so what is on it is the last limit of all.

## The bot check

[ALTCHA](https://altcha.org) asks the phone for a sum before each code. The person sees nothing. It proves nothing about being human: it makes a flood cost computing time.

- **Everything comes from our own server,** so it works in Syria, needs no change to our browser rules and tells nobody about the person.
- **A solution counts once,** for all copies of the server together, for ten minutes, and only for a sign-in code. The question is signed, and what it is for stands in it.
- **250 tries of 5,000 rounds on average** (`SignIn:BotCheck`). In Chromium on our test machine that takes 0.3 seconds, with the processor held back to a quarter 1.3, to a sixth 1.9, and to an eighth 2.7. So a cheap phone should need one to two seconds, while the person types. Nobody has measured a real one yet.
- **The browser calculates (Web Crypto), without a worker of ours.** If it can't, the person hears what to do.
- **A computer with a graphics card is thousands of times faster than a phone.** Whoever wants to spend our 20 cents can. That is why the limits and the budget are what really holds.

## Considered

- **Cloudflare Turnstile, hCaptcha and reCAPTCHA.** They need a script and a frame from abroad, which our browser rules refuse, and send data about people there. We found nothing that says they work in Syria.
- **ALTCHA's own widget.** It is 30 kB or more for a box that nobody has to see. We use its library, 1.5 kB.
- **Twilio and AWS for SMS.** Twilio has blocked Syria since September 2025, and AWS doesn't list it. Infobip lists it, with a sender name that has to be registered.
- **One limit for each number, whoever asks.** Then a stranger, or somebody who once held the phone, uses it up every day.
- **Letting any browser use the last code that was sent.** Then a code that somebody overheard would work anywhere.

## Consequences

- **If Redis loses its data,** all limits and the money of the day start again.
- **A family member who once proved the number on their own phone** can go on asking for ten codes a day. That bothers the owner and stops nobody.
- **Caddy tells the server who is asking.** Behind a load balancer it needs `trusted_proxies`, or everybody seems to come from one address (#58).
