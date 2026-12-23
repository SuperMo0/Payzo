# The Payzo brand

How to use the logo and the colours. Every picture here is made from the drawing and the colours the app itself uses. How screens are built is under "Look" in [`engineering.md`](../agents/engineering.md), and why it looks like this in "Brand and design" of the [spec](../spec.md).

## The logo

|  |  |
| --- | --- |
| <img src="guide/space.svg" width="240" alt="The mark with an empty space around it, as wide as its dot"> | **The mark is زو,** the last two letters of بايزو: two people, and the dot that goes from one to the other. The letters are night blue on a light ground and nearly white on a dark one. The dot is orange.<br><br>**Keep the space around it empty,** as wide as the dot.<br><br>**The name** is drawn by hand in both scripts, with lines as thick as those of the mark. In Arabic it has the orange dot too. English has no letter for it. |

| On a light ground | On a dark ground |
| --- | --- |
| <img src="guide/on-light.svg" width="400" alt="The mark and both names in night blue on light blue"> | <img src="guide/on-dark.svg" width="400" alt="The mark and both names in light letters on night blue"> |
| <img src="guide/one-colour-dark.svg" width="400" alt="The mark and both names in one dark colour on orange"> | <img src="guide/one-colour-white.svg" width="400" alt="The mark and both names in white on night blue"> |

- **Which name?** بايزو in Arabic, Payzo in English. Beside each other only where both languages stand side by side.
- **How small?** The mark: 16 pixels. The names: 20 pixels high.
- **On orange** the logo is dark and in one colour. The app's icon is the exception, with a light dot: <img src="app-icon.svg" width="28" alt="The app icon: the dark mark with a light dot on orange">
- **In 3D** it stands on the first screen and on Home, once, and nothing else is in 3D: `LogoObject` from `@payzo/ui/logo-object`. Here the ز is orange and the dot is cream. Its pictures were made with Blender, not from this drawing: see [`new-look/build/object`](new-look/build/object).

## Don't

|  |  |  |  |
| --- | --- | --- | --- |
| <img src="guide/wrong-stretched.svg" width="190" alt="The mark, stretched"> | <img src="guide/wrong-tilted.svg" width="190" alt="The mark, tilted"> | <img src="guide/wrong-mirrored.svg" width="190" alt="The mark in a mirror"> | <img src="guide/wrong-colour.svg" width="190" alt="The letters in orange and the dot in blue"> |
| Stretch it | Tilt it | Turn it around | Swap its colours |
| <img src="guide/wrong-ground.svg" width="190" alt="The mark on yellow"> | <img src="guide/wrong-crowded.svg" width="190" alt="The word Bank close to the mark"> | <img src="guide/wrong-typed.svg" width="190" alt="The mark, typed in another font"> |  |
| Put it on another colour | Crowd it | Type it |  |

## The colours

Light blue leads, night blue carries words and structure, and orange marks one thing on a screen.

<img src="guide/colours.svg" width="700" alt="The seven colours of the table, on a light and on a dark screen">

| Name | Light screen | Dark screen | For |
| --- | --- | --- | --- |
| `paper` | `#d3deff` | `#141b4d` | The ground |
| `surface` | `#eff3ff` | `#212b6e` | Cards, panels and keys |
| `raised` | `#dce5ff` | `#2d3888` | Fields and small tiles on a card |
| `surface-strong` | `#bfcefc` | `#3b48a4` | Quiet buttons on the ground |
| `ink` | `#141b4d` | `#edf2ff` | Words |
| `structure` | `#141b4d` | `#252f7c` | The bar at the bottom |
| `brand` | `#f26a21` | `#f26a21` | The one signal: the main button, a digit of a PIN, Scan |

| Do | Don't |
| --- | --- |
| <img src="guide/right-words-on-orange.svg" width="190" alt="Night blue words on orange"> | <img src="guide/wrong-white-words.svg" width="190" alt="White words on orange"> |
| Night blue words on `brand`. | White words on `brand`: too faint to read. |
| <img src="guide/right-orange-words.svg" width="190" alt="Dark orange words on light blue"> | <img src="guide/wrong-orange-words.svg" width="190" alt="Bright orange words on light blue"> |
| Orange words, which are rare, in `brand-text`. | Words in `brand`: too faint to read. |

All colours, also those for success, warnings and errors, are in [`tokens.css`](../../web/packages/ui/src/tokens.css).

## The files

| For | File |
| --- | --- |
| A light ground | [mark](mark-on-light.svg) · [بايزو](wordmark-arabic-on-light.svg) · [Payzo](wordmark-latin-on-light.svg) |
| A dark ground | [mark](mark-on-dark.svg) · [بايزو](wordmark-arabic-on-dark.svg) · [Payzo](wordmark-latin-on-dark.svg) |
| One dark colour, such as on orange or in print | [mark](mark-one-colour-dark.svg) · [بايزو](wordmark-arabic-one-colour-dark.svg) · [Payzo](wordmark-latin-one-colour-dark.svg) |
| One white colour | [mark](mark-one-colour-white.svg) · [بايزو](wordmark-arabic-one-colour-white.svg) · [Payzo](wordmark-latin-one-colour-white.svg) |
| The app's icon | [`app-icon.svg`](app-icon.svg), and in every size a phone asks for: [`src/icons`](../../web/apps/payzo/src/icons) |
| The name on a screen of our apps | `Wordmark` from `@payzo/ui/logo` |

**To change the logo,** edit [`drawing.ts`](../../web/packages/ui/src/logo/drawing.ts) and run `pnpm brand` in `web/`. It makes all of these files again. A test fails when one of them, or a colour in the table above, is old.
