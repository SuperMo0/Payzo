// A security finding may be accepted instead of fixed, but only with a written reason next to it.
//
//   node scripts/security-exceptions.mjs                 checks every exception in the repository
//   node --test scripts/security-exceptions.test.mjs     checks this script
//
// Each tool has one place for its exceptions. Its other ways to silence a finding are refused, because
// a reason could be left out there. Two things stay with the person who reviews: whether a reason is a
// good one, and whether a change to a check itself makes it weaker.
import { execFileSync } from "node:child_process"
import { existsSync, readFileSync } from "node:fs"
import { fileURLToPath } from "node:url"

// At least three words, so not "none" or "TODO".
const isReason = (text) => (text?.match(/\p{L}+/gu) ?? []).length >= 3

const saysNothing = (line) => /^\s*(#|$)/.test(line)

const linesOf = (text) =>
  text.split(/\r?\n/).filter((line) => !saysNothing(line))

/**
 * deploy/zap/rules.tsv, with tabs between: the number of a rule, IGNORE, its name and the reason. Or the number,
 * OUTOFSCOPE and one address, where alone the rule doesn't count. There the reason is in the comment right above,
 * "# 10062: the reason", because ZAP takes the rest of the line for the address.
 */
const zap = (text) =>
  text.split(/\r?\n/).flatMap((line, index, lines) => {
    if (saysNothing(line)) return []
    const [rule, level, , reason] = line.split("\t")
    if (/^\d+$/.test(rule) && level === "IGNORE")
      return isReason(reason) ? [] : [`write a reason: ${line}`]
    // ZAP reads the address as a pattern, which could fit every address. So no sign with a special meaning is
    // allowed in it. And "*" instead of a rule would switch ZAP off completely.
    if (!/^\d+\tOUTOFSCOPE\t\^http:\/\/[\w:/-]+\$$/.test(line))
      return [
        `only one rule is allowed, with IGNORE, or with OUTOFSCOPE and one whole address: ${line}`,
      ]
    const [, about, why] = lines[index - 1]?.match(/^# (\d+):(.*)/) ?? []
    return about === rule && isReason(why)
      ? []
      : [`write "# ${rule}: " and a reason right above: ${line}`]
  })

/** .grype.yaml: only rules that name one finding in one package, each with its reason. */
const grype = (text) => {
  const rule =
    / {2}- vulnerability: ([\w-]+)\n {4}package: \{ name: [\w./@-]+, type: [\w-]+, location: [\w./-]+ \}\n {4}reason:(.*)\n/g
  const rules = `${linesOf(text).join("\n")}\n`
  const rest = rules
    .replace(rule, "")
    .replace(/^ignore:\n/, "")
    .trim()
  return [
    ...[...rules.matchAll(rule)]
      .filter(([, , reason]) => !isReason(reason.replace(/\s#.*/, "")))
      .map(([, finding]) => `write a reason: ${finding}`),
    ...(rest ? [`write each rule like the others in this file: ${rest}`] : []),
  ]
}

/** .github/dependency-review.yml: each accepted package on a line of its own, with the reason after a #. */
const packages = (text) => {
  let setting
  return linesOf(text).flatMap((line) => {
    const [, name, value] = line.match(/^([\w-]+):(.*)/) ?? []
    setting = name ?? setting
    const accepts = ["allow-ghsas", "allow-dependencies-licenses"].includes(
      setting,
    )
    if (name && accepts)
      return value.trim() ? [`write each on a line of its own: ${line}`] : []
    if (
      name &&
      ["fail-on-severity", "fail-on-scopes", "allow-licenses"].includes(name)
    )
      return []
    if (name || !setting || !/^\s+- /.test(line))
      return [`this could hide a finding: ${line}`]
    return accepts && !isReason(line.split(" #")[1])
      ? [`write a reason: ${line.trim()}`]
      : []
  })
}

/** Workflows: zizmor's exceptions are comments, with the reason behind them. */
const workflows = (text) => [
  ...[...text.matchAll(/zizmor:\s*ignore\[[^\]]*\](.*)/g)]
    .filter(([, reason]) => !isReason(reason))
    .map(([comment]) => `write a reason: ${comment}`),
  // Dependency review and Grype have files of their own, and CodeQL's exceptions are made on GitHub.
  ...[
    ...text.matchAll(
      /\b(allow-(ghsas|licenses|dependencies-licenses)|warn-only|(license|vulnerability)-check|only-fixed|vex|query-filters|paths-ignore)["']?\s*:.*/g,
    ),
  ].map(([setting]) => `this could hide a finding: ${setting}`),
]

/** zizmor can also read a file of exceptions. It isn't needed. */
const zizmorFile = () => [
  "write the exception next to its line: # zizmor: ignore[rule] reason",
]

/** NuGet refuses a package with a known weakness. MSBuild settings can change that from many files, and
 * their comments are read too, so that nothing can hide in one. */
const nuget = (text) => [
  ...[...text.matchAll(/<NuGetAuditSuppress\b[^>]*>/gi)]
    .filter(([item]) => !isReason(item.match(/\bReason="([^"]*)"/i)?.[1]))
    .map(([item]) => `write a Reason: ${item}`),
  // Line by line: one pattern for the whole text takes minutes when a file is a single long line.
  ...text
    .split(/\r?\n/)
    .filter((line) => /\bNU190\d/i.test(line))
    .map(
      (line) =>
        `accept one finding with NuGetAuditSuppress instead: ${line.trim()}`,
    ),
  ...[
    ...text.matchAll(
      /(?<!\/)\bNuGetAudit(Mode|Level)?(\s[^>\n]*>|["'\s]*[>:=])["'\s]*(\w*)/gi,
    ),
  ]
    .filter(
      ([, part, , value]) =>
        value.toLowerCase() !==
        (part?.toLowerCase() === "mode" ? "all" : "true"),
    )
    .map(([setting]) => `this could hide a finding: ${setting}`),
]

const checks = [
  [/^deploy\/zap\/rules\.tsv$/, zap],
  [/^\.grype\.yaml$/, grype],
  [/^\.github\/dependency-review\.yml$/, packages],
  [
    /^\.github\/(?!dependency-review\.yml$).*\.ya?ml$|(^|\/)action\.ya?ml$/,
    workflows,
  ],
  [/(^|\/)zizmor\.ya?ml$/, zizmorFile],
  [/^(?!scripts\/security-exceptions\.).*(?<!\.md)$/, nuget],
]

export const problemsIn = (file, text) =>
  checks
    .filter(([files]) => files.test(file))
    .flatMap(([, check]) => check(text))

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  process.chdir(fileURLToPath(new URL("..", import.meta.url)))
  const problems = execFileSync(
    "git",
    ["ls-files", "-z", "--cached", "--others", "--exclude-standard"],
    { encoding: "utf8" },
  )
    .split("\0")
    .filter((file) => file && existsSync(file))
    .flatMap((file) =>
      problemsIn(file, readFileSync(file, "utf8")).map(
        (problem) => `${file}: ${problem}`,
      ),
    )
  console.log(
    problems.join("\n") ||
      "Every accepted security finding has a written reason.",
  )
  process.exitCode = problems.length ? 1 : 0
}
