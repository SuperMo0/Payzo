import "./preview.css"
import { LookProvider } from "@payzo/ui/look-provider"
import { changeLook, startLook, useLook } from "@payzo/ui/lib/look"
import type { Preferences } from "@payzo/ui/lib/preferences"
import type { Decorator, Preview } from "@storybook/react-vite"
import { useEffect } from "react"

/** The buttons at the top of the gallery change the look the same way the Me tab does. */
const WithLook: Decorator = (Story, { globals }) => {
  const { language, digits, theme } = globals as Preferences
  const look = useLook()
  useEffect(() => {
    void changeLook({ language, digits, theme })
  }, [language, digits, theme])

  const ready =
    look.language === language && look.digits === digits && look.theme === theme
  return (
    <LookProvider>
      <div data-ready={ready || undefined} className="contents">
        <Story />
      </div>
    </LookProvider>
  )
}

export default {
  decorators: [WithLook],
  loaders: [() => started],
  globalTypes: {
    language: {
      toolbar: {
        icon: "globe",
        dynamicTitle: true,
        items: [
          { value: "ar", title: "العربية" },
          { value: "en", title: "English" },
        ],
      },
    },
    theme: {
      toolbar: {
        icon: "contrast",
        dynamicTitle: true,
        items: [
          { value: "light", title: "Light" },
          { value: "dark", title: "Dark" },
        ],
      },
    },
    digits: {
      toolbar: {
        icon: "calendar",
        dynamicTitle: true,
        items: [
          { value: "western", title: "123" },
          { value: "arabic", title: "١٢٣" },
        ],
      },
    },
  },
  initialGlobals: {
    language: "ar",
    theme: "light",
    digits: "western",
    viewport: { value: "phone" },
  },
  parameters: {
    layout: "fullscreen",
    viewport: {
      options: {
        phone: {
          name: "Small phone",
          styles: { width: "360px", height: "640px" },
        },
      },
    },
    a11y: { test: "error" },
  },
} satisfies Preview

const started = startLook()
