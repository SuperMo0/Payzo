import coinLight from "./things/coin-light.avif?no-inline"
import coinLightOld from "./things/coin-light.webp?no-inline"
import coinNight from "./things/coin-night.avif?no-inline"
import coinNightOld from "./things/coin-night.webp?no-inline"
import coinOrange from "./things/coin-orange.avif?no-inline"
import coinOrangeOld from "./things/coin-orange.webp?no-inline"
import coinSky from "./things/coin-sky.avif?no-inline"
import coinSkyOld from "./things/coin-sky.webp?no-inline"
import note from "./things/note.avif?no-inline"
import noteOld from "./things/note.webp?no-inline"

/** In the order in which they fall. Their places are in stage.css. */
const THINGS = [
  { name: "note", picture: note, old: noteOld, size: [320, 256] },
  {
    name: "coin-orange",
    picture: coinOrange,
    old: coinOrangeOld,
    size: [240, 251],
  },
  { name: "coin-sky", picture: coinSky, old: coinSkyOld, size: [190, 207] },
  { name: "coin-light", picture: coinLight, old: coinLightOld, size: [90, 64] },
  {
    name: "coin-night",
    picture: coinNight,
    old: coinNightOld,
    size: [100, 151],
  },
] as const

/** A note and four coins: Payzo moves money. They are only there to look at, and one that doesn't arrive isn't missed. */
export const Things = ({
  onArrive,
}: {
  onArrive: (thing: Element, place: number) => void
}) =>
  THINGS.map(({ name, picture, old, size: [width, height] }, place) => (
    <div key={name} data-thing={name}>
      <picture>
        <source type="image/avif" srcSet={picture} />
        <img
          src={old}
          alt=""
          width={width}
          height={height}
          decoding="async"
          fetchPriority="low"
          className="w-full"
          onLoad={({ currentTarget }) => {
            const arrive = () => {
              onArrive(currentTarget.closest("[data-thing]")!, place)
            }
            currentTarget.decode().then(arrive, arrive)
          }}
        />
      </picture>
    </div>
  ))
