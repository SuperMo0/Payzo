# 9. Three small repairs

Ticket [#86](https://github.com/SuperMo0/Payzo/issues/86)

## What it does

- The filter that hides phone numbers in our logs now leaves customers' ids alone.
<<<<<<< HEAD
- A pull request turns red when somebody forgot to clean up after a merge.
=======
- A forgotten merge turns a pull request red.
>>>>>>> planted
- When your phone says that it is offline, the app no longer lets one lucky answer convince it of the opposite.

## Ids that look like phone numbers

Every customer has an id, such as `01a2b3c4-9876-7654-9876-543210987654`. When something goes wrong, we look for that id in the log to see what happened to this person. The log never says their name or number.

In case a phone number gets into the log by mistake, a filter replaces it with `****`. People write numbers in many ways, also with dashes, so the filter accepts dashes between the digits. But an id has digits and dashes too. In the example, `9876-7654-9` could be a phone number: it starts with a 9 and has nine digits. About one id in 107 has such a piece in it, and the filter hid that piece. Then nobody could find this customer in the log.

**Set aside, mask, put back.** The filter now works in three steps:

1. It looks for whole ids and writes an `x` for each dash, and one in front: `x01a2b3c4x9876x7654x9876x543210987654`. No phone number has an `x` in it.
2. It hides the phone numbers, exactly as before.
3. It turns those ids back into what they were.

**Why not simply say "a phone number that isn't inside an id"?** Some kinds of search pattern can look at what stands around a match. The kind we use can't. In return, no text can slow it down, however odd it is.

**When in doubt, hide.** A readable id is useful, but a phone number in a log is a mistake that we can't take back. So the filter spares only ids that look exactly like the ones our server makes.

The filter runs in two places: in the server, for what it prints, and in the collector, for what we store. Both read the same patterns, from `deploy/telemetry/personal-data`, so they look for the same things.

## Leftovers of a merge

When two people change the same line, git can't know who is right. It writes both versions into the file, between lines that begin with `<<<<<<<` and `>>>>>>>`, and a person has to choose. In a program, forgotten markers are noticed at once, because it no longer builds. In a document nobody noticed.

Git itself can find them, with `git diff --check`. It normally looks only at what changed. We let it compare everything with an empty folder, so it reads every file.

## One lucky answer

A phone can be wrong about its connection. So when it says "offline", the app asks our server for the smallest answer there is, and believes that instead.

But the last moment of a connection is messy. The phone already says "offline", and one question still gets through. The app heard an answer, was satisfied and never asked again. So it said nothing about the missing connection until something else failed.

Now an answer doesn't end the asking while the phone says "offline". The app asks again after one second, then two, then four, and at last every half minute. If the connection is really gone, the second question shows it. If the phone is wrong, each question gets its answer, and the app never calls itself offline. When the phone says "online" again, the asking ends.

A mistake like this is called a **race**: two things happen at almost the same time, and the result depends on which one is first. It showed itself in a test that failed once and passed the next time. It is tempting to run such a test again and forget about it, but this one had found a real mistake.

## How we know it works

- A test tries 10,000 ids in the server's filter, and another one sends 2,000 through the real collector, each with a phone number right beside it.
- A test lets exactly one answer through after the phone said "offline", so it doesn't depend on luck. Another one plays a phone that is wrong about it.
- Each of them was seen failing before the repair, and the search for markers found a planted one.

## Try it yourself

- Ask git to look: `git diff --check "$(git hash-object -t tree /dev/null)" HEAD`. It also complains about spaces at the end of lines. The step in `.github/workflows/ci.yml` switches that off. Can you see how?
- Remove the line with `Id.Replace` from `src/Payzo.Server/Operations/PersonalData.cs` and run `dotnet test`. Which tests notice?
