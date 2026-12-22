## Agent skills

### Issue tracker

Issues and specs live in GitHub Issues on SuperMo0/Payzo. See `docs/agents/issue-tracker.md`.

### Triage labels

The five default roles, each label named after its role. See `docs/agents/triage-labels.md`.

### Domain docs

Single-context: one `GLOSSARY.md` and `docs/adr/` at the root. See `docs/agents/domain.md`.

## Rules

- Commits use Conventional Commits, and the repository owner is the only author of every commit, pull request and issue: use the owner's git identity from `git log`, with no co-author, "Generated with" or session lines.
- Before any UI work, load the `vercel-react-best-practices` skill and follow it.
- Audit every UI pull request against Google's `modern-web-guidance` skill, and fix or explain each finding before asking for review.
- The frontend shows what the API returns: when a screen needs combined, totalled or reshaped data, build a proper API endpoint for it instead of aggregating or working around it in the client.
