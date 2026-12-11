# Whisparr "Afterglow" brand

The visual style of this Whisparr fork: a dark-first interface with a rose to violet
accent, introduced in December 2026. Everything needed to keep the look consistent
lives in this folder.

| File | What it is |
| --- | --- |
| `whisparr-mark.svg` | The app icon / logo (master artwork, 512 x 512) |
| `whisparr-mark-mono.svg` | One-colour version for masks and pinned tabs |
| `tokens.json` | Design tokens: colours, type, radii, shadows, motion |

## Logo

A rounded square ("squircle", radius 25%) filled with the brand gradient, carrying a
white geometric **W** drawn as one continuous rounded stroke. The dot above the middle
peak and the small arc next to it are the "whisper": a voice, softly.

* Minimum size: 16 px. Below 24 px drop nothing, the mark is built to survive.
* Keep clear space of at least 1/8 of the mark's width on every side.
* Never recolour the W, never put the mark on a busy photo without a dark scrim.
* Next to the mark the word **Whisparr** is set in Inter Bold, tracking -3%.

All raster versions are generated from `whisparr-mark.svg`:

* `Logo/*.png` (16 to 1024 px) and `Logo/Whisparr.svg`
* `frontend/src/Content/Images/logo.svg`, `logo.png` and `Icons/*` (favicons, touch icons, tiles)
* `src/NzbDrone.Host/Whisparr.ico` and `src/NzbDrone.Console/Whisparr.ico`

## Colour

| Token | Value | Use |
| --- | --- | --- |
| Rose | `#FF4F9A` | Active navigation, highlights, hover on icon buttons |
| Orchid | `#C13CF0` | Middle stop of the gradient, glow |
| Violet | `#8B5CF6` | Primary buttons, focus rings, sliders |
| Ink | `#0B0B12` | Page background (dark) |
| Surface 1 to 4 | `#101019` `#15151F` `#1C1C29` `#252536` | Sidebar/header, cards/modals, inputs/menus, hover |
| Text / muted / dim | `#E6E6F0` `#A1A1B5` `#6B6B80` | Body text, secondary text, disabled |

The gradient (`135deg, rose 0%, orchid 55%, #6D3BFF 100%`) is reserved for the logo,
the active-item marker in the sidebar and the login button. Don't use it for large areas.

Status colours: success `#22C55E`, warning `#F59E0B`, danger `#F43F5E`, info `#38BDF8`.

## Type

[Inter](https://rsms.me/inter/) (variable, OFL licence, bundled in
`frontend/src/Content/Fonts`). Body 14 px, section titles 19 px semibold with
-1.5% tracking, table headers 11 px uppercase with +6% tracking.

## Shape and depth

* Radii: 6 px controls, 10 px navigation items, 14 px cards, 16 px modals, pills for labels.
* Borders are hairlines (`rgba(255,255,255,0.07)`) rather than heavy shadows.
* The header and page toolbars are translucent with a background blur.

## Navigation

The menu is on the left and split into three groups:

* **Library**: Sites (add, browse, library import, duplicates), Followed Performers, JAV, Calendar
* **Downloads**: Activity (queue, history, auto import, blocklist), Wanted
* **Manage**: Health Dashboard, Settings, System

## Where it lives in code

* Theme values: `frontend/src/Styles/Themes/dark.js` (default) and `light.js`.
  They are applied as CSS variables (`var(--brandRose)`, `var(--radiusLarge)` and so on).
* Fonts: `frontend/src/Styles/Variables/fonts.js` and `Content/Fonts/fonts.css`.
* The server default theme is `dark` (`ConfigFileProvider.Theme`); users can still
  pick Auto or Light under Settings > UI.
