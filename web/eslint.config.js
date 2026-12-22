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

/** Tailwind classes for the left or the right, except after `ltr:` or `rtl:`. */
const LEFT_OR_RIGHT_CLASS = [
  "[mp][lr]-",
  "scroll-[mp][lr]-",
  "(left|right)-[\\d[(afp]",
  "(border|rounded)-(l|r|tl|tr|bl|br)\\b",
  "(text|float|clear|object|origin)-(left|right)\\b",
  "bg-(linear|gradient)-to-(l|r|tl|tr|bl|br)\\b",
  "translate-x-",
].join("|")
const CLASSES = `/(^|[\\s:!])(?<!(ltr|rtl):)-?(${LEFT_OR_RIGHT_CLASS})/`
const RIGHT_TO_LEFT =
  "Arabic runs from right to left. Use the start and the end of a line, such as `ms-4` or `marginInlineStart`."

export default defineConfig([
  globalIgnores(["**/dist", "**/generated", "**/*.gen.ts"]),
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
    // Styles that would be wrong in Arabic, wherever they are written. In CSS files: see below.
    files: [`${UI}/*.{ts,tsx}`],
    rules: {
      "no-restricted-syntax": [
        "error",
        { selector: `Literal[value=${CLASSES}]`, message: RIGHT_TO_LEFT },
        {
          selector: `TemplateElement[value.raw=${CLASSES}]`,
          message: RIGHT_TO_LEFT,
        },
        {
          selector:
            "JSXAttribute[name.name=style] Property[key.name=/(Left|Right)|^(left|right)$/]",
          message: RIGHT_TO_LEFT,
        },
      ],
    },
  },
  {
    // Only classes that exist, so nobody can use a colour or a size that isn't in tokens.css.
    files: [`${UI}/*.tsx`],
    plugins: { tailwind },
    settings: {
      "better-tailwindcss": {
        cwd: "packages/ui",
        entryPoint: "src/styles.css",
        selectors: [
          ...getDefaultSelectors(),
          {
            // Classes kept in a list, one for each look of a component.
            kind: "variable",
            name: "^(LOOKS|TONES)$",
            match: [{ type: "objectValues" }, { type: "strings" }],
          },
        ],
      },
    },
    rules: {
      "tailwind/no-unknown-classes": "error",
      "tailwind/no-conflicting-classes": "error",
      "tailwind/no-restricted-classes": [
        "error",
        {
          restrict: [
            {
              pattern:
                "^(?:.*:)?(?:bg|text|border|outline|fill|stroke|rounded|shadow|font|duration|ease)-\\[.*$",
              message: "Take the value from tokens.css, or add it there.",
            },
            {
              pattern:
                "^(?:.*:)?-?(?:[mp][xytbse]?|gap(?:-[xy])?|space-[xy])-(?!(?:0|1|2|3|4|6|8|12|px|auto)$|[xy]-|[[(]).*$",
              message:
                "Payzo's spaces are 4, 8, 12, 16, 24, 32 and 48 px: 1, 2, 3, 4, 6, 8 and 12.",
            },
          ],
        },
      ],
    },
  },
  {
    files: ["**/*.css"],
    plugins: { css },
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
    },
  },
  {
    // A route file exports its settings, and its component stays inside.
    files: ["apps/*/src/routes/**"],
    rules: { "react-refresh/only-export-components": "off" },
  },
])
