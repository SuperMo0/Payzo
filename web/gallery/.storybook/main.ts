import { classTables } from "@payzo/ui/vite"
import type { StorybookConfig } from "@storybook/react-vite"
import tailwindcss from "@tailwindcss/vite"
import type { InlineConfig } from "vite"

export default {
  framework: "@storybook/react-vite",
  stories: ["../stories/*.stories.tsx"],
  addons: ["@storybook/addon-a11y"],
  core: { disableTelemetry: true },
  viteFinal: (config: InlineConfig) => ({
    ...config,
    plugins: [...(config.plugins ?? []), tailwindcss(), classTables()],
  }),
} satisfies StorybookConfig
