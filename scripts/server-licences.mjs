// Checks the licence of every server package, including the ones that other packages bring along,
// against .github/dependency-review.yml. GitHub's own check sees only the ones we chose ourselves.
//
//   dotnet restore && node scripts/server-licences.mjs
//   node --test scripts/server-licences.test.mjs            checks this script
import { execFileSync } from "node:child_process"
import { readFileSync } from "node:fs"
import { homedir } from "node:os"
import { join } from "node:path"
import { fileURLToPath } from "node:url"

/** The packages in a packages.lock.json, as "name/version" in the small letters of NuGet's folder. */
export const packagesIn = (lock) =>
  Object.values(JSON.parse(lock).dependencies)
    .flatMap(Object.entries)
    .filter(([, { type }]) => type !== "Project")
    .map(([name, { resolved }]) => `${name}/${resolved}`.toLowerCase())

export const refusedLicences = (licences, rules) => {
  const listed = (setting) =>
    [
      ...(
        rules.match(
          new RegExp(`^${setting}:\\n((?:\\s+- .*\\n)*)`, "m"),
        )?.[1] ?? ""
      ).matchAll(/- (\S+)/g),
    ].map(([, entry]) => entry)
  const allowed = listed("allow-licenses")
  const exceptions = listed("allow-dependencies-licenses").map((entry) =>
    entry.toLowerCase(),
  )

  return Object.entries(licences)
    .filter(
      ([name, licence]) =>
        !allowed.includes(licence) &&
        !exceptions.includes(`pkg:nuget/${name.split("/")[0]}`),
    )
    .map(
      ([name, licence]) => `${name}: ${licence ?? "names no standard licence"}`,
    )
}

/** Every package says what its licence is in its .nuspec file, which the restore has put on this computer. */
const licenceOf = (name) => {
  const folder =
    process.env.NUGET_PACKAGES ?? join(homedir(), ".nuget", "packages")
  const about = readFileSync(
    join(folder, name, `${name.split("/")[0]}.nuspec`),
    "utf8",
  )
  return about.match(/<license type="expression"[^>]*>([^<]+)<\/license>/)?.[1]
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  process.chdir(fileURLToPath(new URL("..", import.meta.url)))
  const locks = execFileSync("git", ["ls-files", "*packages.lock.json"], {
    encoding: "utf8",
  })
    .trim()
    .split("\n")
  const packages = [
    ...new Set(locks.flatMap((lock) => packagesIn(readFileSync(lock, "utf8")))),
  ]
  const refused = refusedLicences(
    Object.fromEntries(packages.map((name) => [name, licenceOf(name)])),
    readFileSync(".github/dependency-review.yml", "utf8"),
  )
  if (refused.length) {
    console.log(
      `These need a decision, see .github/dependency-review.yml:\n${refused.join("\n")}`,
    )
    process.exitCode = 1
  } else {
    console.log(
      `The licences of all ${packages.length} server packages are allowed.`,
    )
  }
}
