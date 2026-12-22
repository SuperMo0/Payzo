/** What Home says once about the link that has just ended. */
export type News = "linked" | "unsure"

let news: News | undefined

export const tellHome = (latest: News) => {
  news = latest
}

export function takeNews() {
  const latest = news
  news = undefined
  return latest
}
