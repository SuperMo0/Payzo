import i18next from "i18next"
import { initReactI18next } from "react-i18next"
import ar from "./ar.json"

declare module "i18next" {
  interface CustomTypeOptions {
    resources: { translation: typeof ar }
  }
}

void i18next.use(initReactI18next).init({
  lng: "ar",
  resources: { ar: { translation: ar } },
  interpolation: { escapeValue: false }, // React escapes text already
})
