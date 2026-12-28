import css from "@eslint/css"
import js from "@eslint/js"
import tailwind from "eslint-plugin-better-tailwindcss"
import { getDefaultSelectors } from "eslint-plugin-better-tailwindcss/defaults"
import { defineConfig, globalIgnores } from "eslint/config"
import reactHooks from "eslint-plugin-react-hooks"
import reactRefresh from "eslint-plugin-react-refresh"
import globals from "globals"
import { tailwind4 } from "tailwind-csstree"
import tseslint from "typescript-eslint"

const CODE = "**/*.{js,ts,tsx}"
const UI = "{apps,packages,gallery}/**"

/** Tailwind classes for the left or the right. After `ltr:` or `rtl:` they are fine. */
const LEFT_OR_RIGHT = [
  "[mp][lr]-",
  "scroll-[mp][lr]-",
  "(left|right)-[\\d[(afp]",
  "(border|rounded)-(l|r|tl|tr|bl|br)\\b",
  "(text|float|clear|touch-pan)-(left|right)\\b",
  "(bg|object|origin|perspective-origin|mask)-((top|bottom|center)-)?(left|right)\\b",
  "(bg|mask)-(linear|gradient)-to-(l|r|tl|tr|bl|br)\\b",
  "mask-[lr]-",
  "translate-x-",
].join("|")
const LEFT_OR_RIGHT_IN_TEXT = `/(^|[\\s:!])(?<!(ltr|rtl):)-?(${LEFT_OR_RIGHT})/`
const RIGHT_TO_LEFT =
  "Arabic runs from right to left. Use the start and the end of a line, such as `ms-4`."

/** Tailwind classes that make up a value instead of taking one from tokens.css. */
const INVENTED = [
  {
    pattern:
      "^(?:.*:)?(?:bg|text|border|outline|decoration|accent|caret|fill|stroke|from|via|to|rounded|shadow|font|leading|tracking|duration|delay|ease|animate)-[[(].*$",
    message: "Take the value from tokens.css, or add it there.",
  },
  {
    pattern: "^(?:.*:)?(?:duration|delay)-[1-9].*$",
    message: "Things move for `duration-quick` or `duration-smooth`.",
  },
  {
    // The notch and the home bar of a phone, and what adds a named space to them, are the exception.
    pattern:
      "^(?:.*:)?-?(?:[mp][xytbse]?|gap(?:-[xy])?|space-[xy])-(?!(?:0|1|2|3|4|5|6|8|12|px|auto)$|[xy]-|\\[env\\(|\\[calc\\(--spacing\\().*$",
    message:
      "Payzo's spaces are 4, 8, 12, 16, 20, 24, 32 and 48 px: 1, 2, 3, 4, 5, 6, 8 and 12.",
  },
  {
    pattern: "^.*-\\[[^\\]]*\\d(?:px|rem)\\b.*$",
    message:
      "Use a step, such as `size-11`. For a part of the text's size or the screen, use `em` or `%`.",
  },
  {
    pattern: "^(?:.*:)?\\[[a-z-]+:.*$",
    message: "Use a Tailwind class, or add one with `@utility` in styles.css.",
  },
]

/** Where a browser keeps things after the app is closed. */
const STORAGE = [
  "localStorage",
  "sessionStorage",
  "indexedDB",
  "caches",
  "cookieStore",
]
const NOTHING_KEPT =
  "Somebody else may use this phone next, so no personal data and no answer of the API stays on it. See “Nothing personal stays on the phone” in docs/agents/engineering.md."

const ONLY_TO_SCAN =
  "The camera is only for the page that scans codes. `openCamera` in features/payments/scan/camera.ts turns it on, and off again."

const TAILWIND = {
  plugins: { tailwind },
  settings: {
    "better-tailwindcss": {
      cwd: "packages/ui",
      entryPoint: "src/styles.css",
      selectors: [
        ...getDefaultSelectors(),
        {
          // Classes kept in a list, one for each kind of a component.
          kind: "variable",
          name: "^(VARIANTS|TONES)$",
          match: [{ type: "objectValues" }, { type: "strings" }],
        },
      ],
    },
  },
}

export default defineConfig([
  globalIgnores(["**/dist", "**/generated", "**/*.gen.ts", "**/cn-tables.ts"]),
  { files: [CODE], extends: [js.configs.recommended] },
  { files: [CODE], extends: [tseslint.configs.strictTypeChecked] },
  {
    files: [CODE],
    languageOptions: {
      parserOptions: {
        projectService: true,
        tsconfigRootDir: import.meta.dirname,
      },
    },
    rules: {
      "@typescript-eslint/no-unused-vars": [
        "error",
        { argsIgnorePattern: "^_", varsIgnorePattern: "^_" },
      ],
      "@typescript-eslint/no-non-null-assertion": "off",
      "@typescript-eslint/only-throw-error": [
        "error",
        {
          // How a route sends somebody to another one.
          allow: [
            {
              from: "package",
              package: "@tanstack/router-core",
              name: "Redirect",
            },
          ],
        },
      ],
      "@typescript-eslint/restrict-template-expressions": [
        "error",
        { allowNumber: true },
      ],
    },
  },
  { files: ["**/*.js"], extends: [tseslint.configs.disableTypeChecked] },
  {
    files: [`${UI}/*.{ts,tsx}`],
    extends: [reactHooks.configs.flat.recommended],
    languageOptions: { globals: globals.browser },
  },
  { files: ["apps/**/*.tsx"], extends: [reactRefresh.configs.vite] },
  {
    files: ["{apps,packages}/*/src/**"],
    // The language and theme, which offers on Home somebody has put away, whether anybody is signed
    // in here (not who, so that the app opens without a connection), and the app's own files.
    ignores: [
      "packages/ui/src/lib/preferences.ts",
      "apps/payzo/src/shared/seen-offer.ts",
      "apps/payzo/src/shared/api/session.ts",
      "apps/payzo/src/service-worker/sw.ts",
    ],
    rules: {
      "no-restricted-globals": [
        "error",
        ...STORAGE.map((name) => ({
          name,
          message: NOTHING_KEPT,
        })),
      ],
      "no-restricted-properties": [
        "error",
        ...STORAGE.flatMap((property) =>
          ["window", "globalThis", "self"].map((object) => ({
            object,
            property,
            message: NOTHING_KEPT,
          })),
        ),
        { object: "document", property: "cookie", message: NOTHING_KEPT },
        { object: "navigator", property: "storage", message: NOTHING_KEPT },
        { property: "getUserMedia", message: ONLY_TO_SCAN },
      ],
      "no-restricted-imports": [
        "error",
        {
          name: "zustand/middleware",
          importNames: ["persist"],
          message: NOTHING_KEPT,
        },
        {
          name: "@mantine/hooks",
          importNames: [
            "useLocalStorage",
            "useSessionStorage",
            "readLocalStorageValue",
            "readSessionStorageValue",
          ],
          message: NOTHING_KEPT,
        },
      ],
    },
  },
  {
    files: [`${UI}/*.{ts,tsx}`],
    rules: {
      "no-restricted-syntax": [
        "error",
        // Styles that would be wrong in Arabic, in any text. In CSS files: see below.
        {
          selector: `Literal[value=${LEFT_OR_RIGHT_IN_TEXT}]`,
          message: RIGHT_TO_LEFT,
        },
        {
          selector: `TemplateElement[value.raw=${LEFT_OR_RIGHT_IN_TEXT}]`,
          message: RIGHT_TO_LEFT,
        },
        // The checks below read classes only where they know to look for them.
        {
          selector: "JSXAttribute[name.name=style]",
          message:
            "Use classes, whose values come from tokens.css and work in both directions.",
        },
        {
          selector:
            ":matches(CallExpression[callee.name=cn], JSXAttribute[name.name=className]) MemberExpression[computed=true] > Identifier.object:not([name=/^(VARIANTS|TONES)$/])",
          message:
            "Keep classes to choose from in a list named VARIANTS or TONES, so lint checks them too.",
        },
      ],
    },
  },
  {
    // Only classes that exist, so nobody can use a colour or a size that isn't in tokens.css.
    files: [`${UI}/*.tsx`],
    ...TAILWIND,
    rules: {
      "tailwind/no-unknown-classes": "error",
      "tailwind/no-conflicting-classes": "error",
      "tailwind/no-restricted-classes": ["error", { restrict: INVENTED }],
    },
  },
  {
    files: ["**/*.css"],
    plugins: { css, ...TAILWIND.plugins },
    settings: TAILWIND.settings,
    language: "css/css",
    languageOptions: { customSyntax: tailwind4 },
    rules: {
      // Only left and right matter here: up and down are the same in every language.
      "css/prefer-logical-properties": [
        "error",
        {
          allowProperties: css.rules[
            "prefer-logical-properties"
          ].meta.schema[0].properties.allowProperties.items.enum.filter(
            (property) => !/left|right/.test(property),
          ),
        },
      ],
      // The same for the classes after `@apply`.
      "tailwind/no-restricted-classes": [
        "error",
        {
          restrict: [
            {
              pattern: `^(?!.*(?:ltr|rtl):)(?:.*:)?-?(?:${LEFT_OR_RIGHT}).*$`,
              message: RIGHT_TO_LEFT,
            },
            ...INVENTED,
          ],
        },
      ],
    },
  },
  {
    // A route file exports its settings, and its component stays inside.
    files: ["apps/*/src/routes/**"],
    rules: { "react-refresh/only-export-components": "off" },
  },
])
