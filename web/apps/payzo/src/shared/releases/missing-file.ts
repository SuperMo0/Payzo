/*
 * The code of a screen is a file of its own, fetched when somebody opens the screen. It can fail to
 * arrive: the connection is gone, or a newer release has replaced the file.
 *
 * TanStack Router would then load the whole page again without asking. That loses what somebody has
 * typed, and without a connection it loses the app. It knows this error by its message, so the error
 * gets another one here, and the app shows `ScreenProblem` instead.
 */

const NAME = "MissingFileError"

export const isMissingFile = (error: unknown) =>
  error instanceof Error && error.name === NAME

window.addEventListener("vite:preloadError", ({ payload }) => {
  payload.name = NAME
  payload.message = `A file of the app didn't arrive (${payload.message})`
})
