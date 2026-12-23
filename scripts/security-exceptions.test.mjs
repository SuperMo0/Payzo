import assert from "node:assert/strict"
import { test } from "node:test"
import { problemsIn } from "./security-exceptions.mjs"

const reason = "Only our own server is behind it."
const grype = (rest, name = "golang.org/x/net") => `# Accepted findings.
ignore:
  - vulnerability: GO-2026-1
    package: { name: ${name}, type: go-module, location: /usr/bin/caddy }
${rest}
`

const zapAddress = "10062\tOUTOFSCOPE\t^http://web:8080/api/v1/thing$"

const accepted = [
  ["deploy/zap/rules.tsv", `# A comment\n\n10049\tIGNORE\t(Name)\t${reason}\n`],
  ["deploy/zap/rules.tsv", `# A comment\n# 10062: ${reason}\n${zapAddress}\n`],
  [".grype.yaml", grype(`    reason: ${reason}`)],
  [
    ".github/workflows/ci.yml",
    `on: push # zizmor: ignore[some-rule] ${reason}`,
  ],
  [
    ".github/dependency-review.yml",
    `allow-licenses:\n  - MIT\nallow-ghsas:\n  - GHSA-1 # ${reason}\n`,
  ],
  [
    "Directory.Build.props",
    `<NuGetAudit>true</NuGetAudit><NuGetAuditSuppress Include="GHSA-1" Reason="${reason}" />`,
  ],
]

const refused = {
  "ZAP: no reason": ["deploy/zap/rules.tsv", "10049\tIGNORE\t(Name)"],
  "ZAP: a blank reason": ["deploy/zap/rules.tsv", "10049\tIGNORE\t(Name)\t "],
  "ZAP: the whole scan is off": [
    "deploy/zap/rules.tsv",
    `*\tOUTOFSCOPE\t.*\t${reason}`,
  ],
  "ZAP: one rule is off": [
    "deploy/zap/rules.tsv",
    `10049\tOUTOFSCOPE\t.*\t${reason}`,
  ],
  "ZAP: one address, no reason": ["deploy/zap/rules.tsv", zapAddress],
  "ZAP: one address, a blank reason": [
    "deploy/zap/rules.tsv",
    `# 10062: \n${zapAddress}`,
  ],
  "ZAP: one address, below the reason of another rule": [
    "deploy/zap/rules.tsv",
    `# 10049: ${reason}\n${zapAddress}`,
  ],
  "ZAP: one address, with the reason as a part of it": [
    "deploy/zap/rules.tsv",
    `# 10062: ${reason}\n${zapAddress}\t${reason}`,
  ],
  "ZAP: many addresses": [
    "deploy/zap/rules.tsv",
    `# 10062: ${reason}\n10062\tOUTOFSCOPE\t^http://web:8080/api/.*$`,
  ],
  "ZAP: every address that begins like this": [
    "deploy/zap/rules.tsv",
    `# 10062: ${reason}\n10062\tOUTOFSCOPE\t^http://web:8080/api/v1/thing`,
  ],
  "ZAP: many rules for one address": [
    "deploy/zap/rules.tsv",
    `# 10062: ${reason}\n10049,${zapAddress}`,
  ],
  "ZAP: a finding doesn't count": [
    "deploy/zap/rules.tsv",
    `10049\tINFO\t(Name)\t${reason}`,
  ],
  "Grype: no reason": [".grype.yaml", grype("")],
  "Grype: a blank reason": [".grype.yaml", grype('    reason: " "')],
  "Grype: only a comment": [
    ".grype.yaml",
    grype("    reason: # we should look at this"),
  ],
  "Grype: not a reason": [".grype.yaml", grype("    reason: TODO")],
  "Grype: every package": [".grype.yaml", grype(`    reason: ${reason}`, ".*")],
  "Grype: every finding": [
    ".grype.yaml",
    `ignore:\n  - package: { type: deb }\n    reason: ${reason}`,
  ],
  "Grype: another setting": [
    ".grype.yaml",
    `${grype(`    reason: ${reason}`)}only-fixed: true\n`,
  ],
  "zizmor: no reason": [
    ".github/workflows/ci.yml",
    "on: push # zizmor: ignore[some-rule]",
  ],
  "zizmor: a file of exceptions": [".github/zizmor.yml", "rules: {}"],
  "packages: no reason": [
    ".github/dependency-review.yml",
    "allow-ghsas:\n  - GHSA-1\n",
  ],
  "packages: all on one line": [
    ".github/dependency-review.yml",
    "allow-ghsas: [GHSA-1]\n",
  ],
  "packages: a licence without a reason": [
    ".github/dependency-review.yml",
    "allow-dependencies-licenses:\n  - pkg:npm/thing #\n",
  ],
  "packages: nothing fails": [
    ".github/dependency-review.yml",
    "warn-only: true\n",
  ],
  "packages: in the workflow": [
    ".github/workflows/security.yml",
    "          allow-ghsas: GHSA-1",
  ],
  "packages: in the workflow, in braces": [
    ".github/workflows/security.yml",
    "with: { allow-ghsas: GHSA-1 }",
  ],
  "packages: indented": [
    ".github/dependency-review.yml",
    "  allow-ghsas:\n    - GHSA-1\n",
  ],
  "CodeQL: a rule is off": [
    ".github/codeql/config.yml",
    "query-filters:\n  - exclude: {}",
  ],
  "NuGet: no reason": [
    "src/A.csproj",
    '<NuGetAuditSuppress Include="GHSA-1" />',
  ],
  "NuGet: a blank reason": [
    "src/A.csproj",
    '<NuGetAuditSuppress Include="GHSA-1" Reason=" " />',
  ],
  "NuGet: a warning is off": [
    "src/A.csproj",
    "<NoWarn>$(NoWarn);NU1903</NoWarn>",
  ],
  "NuGet: a warning is off, in small letters": [
    "src/A.csproj",
    "<nowarn>nu1903</nowarn>",
  ],
  "NuGet: off under a condition": [
    "src/A.csproj",
    "<nugetaudit Condition=\"'$(CI)' == ''\">false</nugetaudit>",
  ],
  "NuGet: off in a project": ["src/A.csproj", "<NuGetAudit>false</NuGetAudit>"],
  "NuGet: off in an image": [
    "src/Dockerfile",
    "RUN dotnet restore -p:NuGetAudit=false",
  ],
  "NuGet: off in a workflow": [
    ".github/workflows/ci.yml",
    '  NuGetAudit: "false"',
  ],
  "NuGet: off between two comments": [
    ".github/workflows/ci.yml",
    '# <!--\n  NuGetAudit: "false"\n# -->',
  ],
  "NuGet: only direct packages": [
    "src/A.csproj",
    "<NuGetAuditMode>direct</NuGetAuditMode>",
  ],
}

for (const [file, text] of accepted) {
  test(`accepts a written reason in ${file}`, () =>
    assert.deepEqual(problemsIn(file, text), []))
}

for (const [name, [file, text]] of Object.entries(refused)) {
  test(`refuses ${name}`, () => assert.notDeepEqual(problemsIn(file, text), []))
}

test("reads a file that is one long line in no time", () => {
  const started = performance.now()
  assert.deepEqual(problemsIn("fonts.json", '"a font", '.repeat(20_000)), [])
  assert.ok(performance.now() - started < 2_000)
})
