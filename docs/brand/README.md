# The Payzo brand

How to use the logo and the colours. Every picture here is made from the drawing and the colours the app itself uses.

## The logo

|  |  |
| --- | --- |
| <img src="guide/grid.svg" width="240" alt="The mark on a grid of 32 by 32 units, with an empty space around it"> | **The mark** is a rounded lowercase p. Its bowl carries two arcs, like a signal that leaves a phone. It is flat, in one colour. The arcs, and the two bars around them, are 4 units thick, so it stays clear at 16 pixels.<br><br>**Keep the space around it empty:** 4 units on each side, as wide as an arc.<br><br>**The name** is drawn by hand on the shapes of Readex Pro, our font for headings. Its lines are 4 units thick in both scripts. |

| On a light ground | On a dark ground |
| --- | --- |
| <img src="guide/on-white.svg" width="400" alt="The mark and both names in orange on white"> | <img src="guide/on-dark.svg" width="400" alt="The mark and both names in a lighter orange on near-black"> |
| <img src="guide/black-on-white.svg" width="400" alt="The mark and both names in black on white"> | <img src="guide/white-on-dark.svg" width="400" alt="The mark and both names in white on near-black"> |

- **Which name?** بايزو in Arabic, payzo in English. Beside each other only where both languages stand side by side.
- **How small?** The mark: 16 pixels. The names: 20 pixels high.
- **On orange** the logo is black. White on orange is for the app's icon only: <img src="app-icon.svg" width="28" alt="The app icon: the white mark on orange">

## Don't

|  |  |  |  |
| --- | --- | --- | --- |
| <img src="guide/wrong-stretched.svg" width="190" alt="The mark, stretched"> | <img src="guide/wrong-tilted.svg" width="190" alt="The mark, tilted"> | <img src="guide/wrong-mirrored.svg" width="190" alt="The mark in a mirror, with its bowl on the left"> | <img src="guide/wrong-colour.svg" width="190" alt="The mark in blue"> |
| Stretch it. | Tilt it. | Turn it around, not even in Arabic. | Give it another colour. |
| <img src="guide/wrong-effects.svg" width="190" alt="The mark with a shadow and two colours running into each other"> | <img src="guide/wrong-ground.svg" width="190" alt="The orange mark on another orange"> | <img src="guide/wrong-crowded.svg" width="190" alt="The mark with another word right beside it"> | <img src="guide/wrong-typed.svg" width="190" alt="The word Payzo in an ordinary font"> |
| Add shadows or effects. | Put it where it is hard to see. | Put something close to it. | Type the name in a font. |

## The colours

White, near-black and one orange. The orange marks what matters most on a screen, so use little of it.

<img src="guide/colours.svg" width="700" alt="The seven colours of the table, on a light and on a dark screen">

| Name | Light screen | Dark screen | For |
| --- | --- | --- | --- |
| `brand` | `#f26a21` | `#ff8a3d` | The logo, the main button, the main card |
| `brand-strong` | `#c2510f` | `#c2510f` | An orange ground with white words |
| `brand-text` | `#a84310` | `#ff9550` | Orange words |
| `brand-soft` | `#fff4ec` | `#2c1b10` | A quiet orange ground |
| `ink` | `#111111` | `#f5f5f2` | Words |
| `surface` | `#f6f5f3` | `#1a1a1a` | Cards |
| `paper` | `#ffffff` | `#0b0b0b` | The screen |

| Do | Don't |
| --- | --- |
| <img src="guide/right-text-on-orange.svg" width="190" alt="Black words on orange"> <img src="guide/right-white-text.svg" width="190" alt="White words on the strong orange"> | <img src="guide/wrong-white-text.svg" width="190" alt="White words on the bright orange"> |
| Black words on `brand`. White words only on `brand-strong`. | White words on `brand`: too faint to read. |
| <img src="guide/right-orange-text.svg" width="190" alt="Dark orange words on white"> | <img src="guide/wrong-orange-text.svg" width="190" alt="Bright orange words on white"> |
| Orange words in `brand-text`. | Words in `brand`: too faint to read. |

All colours, also those for success, warnings and errors, are in [`tokens.css`](../../web/packages/ui/src/tokens.css).

## The files

| For | File |
| --- | --- |
| A light ground | mark: [orange](mark-orange.svg), [black](mark-black.svg) · بايزو: [orange](wordmark-arabic-orange.svg), [black](wordmark-arabic-black.svg) · payzo: [orange](wordmark-latin-orange.svg), [black](wordmark-latin-black.svg) |
| A dark ground | mark: [orange](mark-orange-on-dark.svg), [white](mark-white.svg) · بايزو: [orange](wordmark-arabic-orange-on-dark.svg), [white](wordmark-arabic-white.svg) · payzo: [orange](wordmark-latin-orange-on-dark.svg), [white](wordmark-latin-white.svg) |
| The app's icon | [`app-icon.svg`](app-icon.svg), and in every size a phone asks for: [`src/icons`](../../web/apps/payzo/src/icons) |
| The name on a screen of our apps | `Wordmark` from `@payzo/ui/logo` |

**To change the logo,** edit [`drawing.ts`](../../web/packages/ui/src/logo/drawing.ts) and run `pnpm brand` in `web/`. It makes all of these files again. A test fails when one of them, or a colour in the table above, is old.
