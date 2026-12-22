import { Button } from "@payzo/ui/button"
import { ErrorState } from "@payzo/ui/error-state"
import { useState } from "react"
import { useTranslation } from "react-i18next"
import { problemOf } from "./api/problem-of"
import { askForConnection } from "./connection/connection"
import { isMissingFile } from "./releases/missing-file"
import { TopRow } from "./top-row"

/** Takes the place of a screen that broke, or whose code didn't arrive. */
export function ScreenProblem({ error }: { error: unknown }) {
  const { t } = useTranslation()
  const [loading, setLoading] = useState(false)

  const loadAgain = async () => {
    setLoading(true)
    // Without a connection, loading the page again could leave the person with no app at all.
    if (await askForConnection()) window.location.reload()
    else setLoading(false)
  }

  return (
    <>
      <TopRow />
      <ErrorState
        heading="h1"
        problem={problemOf(error)}
        retrying={loading}
        onRetry={() => void loadAgain()}
        {...(isMissingFile(error) && {
          title: t("missingFile.title"),
          children: t("missingFile.text"),
          action: (
            <Button wide busy={loading} onClick={() => void loadAgain()}>
              {t("missingFile.loadAgain")}
            </Button>
          ),
        })}
      />
    </>
  )
}
