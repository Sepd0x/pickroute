# Design: one system for the app, the site, the dashboard and the README

The app is the source. Its colors live in [`src/Theme.xaml`](../src/Theme.xaml); the site, the stats dashboard and the
README's pictures never type them by hand: they read them as CSS tokens (`--t-…`). The pictures of the app on the site,
in the README and on the dashboard all come from one script, from the app as it is now. Two sets of tests fail when
something is left behind (see [Checks](#checks)).

## Tokens

### Colors (from `src/Theme.xaml`)

`node tools/design-tokens.mjs` reads `Theme.xaml` and writes these between `/* tokens` and `/* /tokens */` in every file
listed in `FILES` there. The values now (a neutral black base and one accent, the
app blue; see [App layout](#app-layout)):

| Token | Theme.xaml key | Value | What for |
|---|---|---|---|
| `--t-bg` | `BgColor` | `#0b0b0c` | the window, the page |
| `--t-side` | `Side` | `#070708` | the app's sidebar and status bar |
| `--t-edge` | `Edge` | `#040405` | the dark rim of a dialog and a toast |
| `--t-surface` | `SurfaceColor` | `#131314` | cards, panels, a row under the mouse |
| `--t-surface2`, `--t-surface3` | `Surface2`, `Surface3` | `#1a1a1c`, `#242426` | the page picked, the filter picked, hover |
| `--t-line`, `--t-line-strong` | `Line`, `LineStrong` | `#1e1e20`, `#2e2e31` | the thin lines (white at 7 % on the page); pill outlines (14 %) |
| `--t-text`, `--t-muted`, `--t-faint` | `Text`, `Muted`, `Faint` | `#ededef`, `#a9abb1`, `#8d9096` | body text, secondary, hints |
| `--t-good`, `--t-warn`, `--t-bad` | `Good`, `Warn`, `Bad` | `#46c58a`, `#f0a948`, `#ef6461` | protected / attention / blocked, banned |
| `--t-accent` | `AccentColor` | `#5ba8f0` | the one accent: the filled button, links, ticks and switches, the allowed regions |
| `--t-accent-light`, `--t-accent-dark` | `AccentLightColor`, `AccentDarkColor` | `#74b6f3`, `#3e87d0` | hover |
| `--t-accent-deep` | `AccentDeepColor` | `#2b74c2` | web only: filled buttons with white text, the accent on light pages |
| `--t-top1`, `--t-top2`, `--t-top3` | `Top1`…`Top3` | `#3bb4e5`, `#c64fc6`, `#d8e03a` | the route's colours: blue, magenta, yellow |
| `--t-top` | | `linear-gradient(90deg, top1, top2 50%, top3)` | the web's top line, ready to use |
| `--t-accent-rgb` | `AccentColor` | `91,168,240` | `rgba(var(--t-accent-rgb), .1)` |

The app also has keys with alpha (`AccentSoft`, `GoodSoft`, `WarnSoft`, `BadSoft`, `BadDim`, …), the button fills (`BoxFill`,
`BtnFill`, `BtnFillHover`, flat neutral greys; no gradient but the top line) and keys of its own that the web doesn't take:

| Theme.xaml key | Value | What for |
|---|---|---|
| `Info` | `#cfd1d6` | IPs and numbers next to text, a plain word button (`LinkBtn`) |
| `AccentText` | `#06111d` | the text on the filled accent button |
| `Field` | `#161617` | a field (`FieldBox`, `FieldCombo`, `FieldPwd`), the mode picked on Connection, a note |
| `AccentLine` | `#595ba8f0` | the accent at 35 %: the outline of the mode picked and of the Servers bars |
| `FieldFocus` | `#b35ba8f0` | the accent at 70 %: the edge of a text box with the keyboard in it (4.1:1 on `Field`; `AccentDim`, 55 %, was 3.0:1) |
| `RouteMid`, `RouteOff`, `RouteDash` | `AccentColor`, `#6c6c72`, `#37373b` | the route on Connection: its middle dot; the grey rings and dashes while not protected (`RouteOff` also rings a tick or a switch that is off) |
| `Lift` | `#1d1d1f` | the row or card under the mouse or picked, the letter box, the tags, the Settings group in view |
| `LineSoft` | `#171719` | white at 4 %: the line between the rows of a table (Log, Profiles, Compare) |
| `TopLine` | `Top1`, `Top2` at 88 %, `Top3` | the window's 2 px top line, in full; the toast's strip |
| `NavMark` | `AccentColor` | the 3 x 14 px mark of the page picked in the sidebar |

The web makes its soft colors with `color-mix(in srgb, var(--t-good) 12%, transparent)` or `rgba(var(--t-accent-rgb), …)`.

### Each page's own names

Each page keeps short names of its own; the shared ones must be `var(--t-…)` (the table is `WEB` in `tools/design-tokens.mjs`).

| Token | Site (`site/index.html`, `404.html`, guides) | Dashboard `/data` (`style.css`, v4) | Dashboard `/dashboard` (v5, dark) | README card (`social-preview.css`) |
|---|---|---|---|---|
| `--t-bg` | `--bg` | `--bg` | `--bg` | `--bg` |
| `--t-surface` / `surface2` | `--bg2` / `--bg3` | `--panel` | `--card` / `--card2` | `--surface` / `--surface2` |
| `--t-line` / `line-strong` | `--line` / `--line2` | `--line` / `--line2` | `--line` / `--line2` | `--line` / `--line2` |
| `--t-muted` / `faint` | `--ink2` / `--ink3` | `--ink2` / `--ink3` | `--ink2` / `--ink3` | `--muted` / `--faint` |
| `--t-accent` | `--accent`, `--route` | `--acc` | `--acc`, `--acc-bar` | `--acc` |
| `--t-accent-deep` | `--sand` | `--acc-d` | `--acc` in the light palette | |
| `--t-good`, `warn`, `bad` | (used directly) | `--good`, `--warn` | `--good`, `--warn`, `--bad`, `--live` | `--good`, `--warn`, `--bad` |
| `--t-top` | the page's top line | `--gradient` | the logo square (`.mark`) | `--top1`…`--top3` |

Kept on purpose, page by page: the text white (site `#e8e8e8`, dashboards `#ededed` and `#e4e4e4`: neutral greys, as
the app's `#ededef` is; the README card takes the app's); the dashboard's charts, heat map and its other palettes (`quente`, `contraste`);
the v5 page's light "Papel" palette (its greys, green and red are made for a white page; only its blue is the app's
`accent-deep`); the README SVGs' greys (`docs/assets/src/components.mjs`, tuned for GitHub's light and dark pages; their
blue, green, red and top line come from `Theme.xaml`).

### Type

| | Text | Titles | Numbers, IPs, code |
|---|---|---|---|
| App | Segoe UI Variable Text, Segoe UI (`UiFont`); 13 px on the pages, the line under a title 12.5, hints 12, buttons 12 SemiBold | Segoe UI Variable Display (`DisplayFont`), SemiBold: the page 22 px, a Settings group or a Profiles step 16, a section 14 | Cascadia Mono, Consolas (`Mono`): IPs, pings, times, keys; the IP servers see 40 px |
| Site | Funnel Sans (`--sans`), then Segoe UI Variable | Funnel Display (`--disp`) | Fragment Mono (`--mono`); the copies of app text use Cascadia Mono |
| Dashboards | Segoe UI Variable Text, system-ui (`--font`) | Segoe UI Variable Display (`--font-d`) | tabular numbers |
| README pictures | Segoe UI Variable Text | Segoe UI Variable Display | Cascadia Mono |

Icons: our own font in the app (see [Icons](#icons)); the site and the dashboard draw their own SVGs. `Theme.xaml` also has `Numbers`
(Bahnschrift) for big figures; no page uses it yet. WPF has no letter spacing, so the app's small capitals ("IP SERVERS
SEE", "START AND CLOSE") have none.

### Shape and space

| | Corners | Borders | Spacing |
|---|---|---|---|
| App | buttons are 28 px pills (26 in the top bar), fields 28 px rounded 6, rows and the sidebar's pages 8, cards, panels and menus 10, tags 4; the window and its dialogs square | no boxes: a section is its title and a 1 px `Line` (`LineSoft` between table rows); 1 px `LineStrong` round a pill | the page frame 24,16,24,18; 22 to 28 px between sections; buttons 8 apart (`Btn`'s margin) |
| Site | 999px pills (buttons, chips), 8 to 16 px cards (16 on a phone), 2 to 6 px small parts | 1 px `--line` | `--gutter: clamp(1.25rem, .4rem + 4.2vw, 5rem)`, `--max: 88rem`, top bar `--top-h: 4rem` |
| Dashboard v5 | `--r: 14px` cards, 10 px tabs, 999px chips | 1 px `--line` | `--gap: 20px` (14 px on phones) |
| README pictures | 8 to 10 px frames around the captures, 8 px nodes | 1 px grey edge | |

One control, one look, in every page and window of the app (`tests/ConsistenciaVisualTests.cs`):

| Control | The one look | Style |
|---|---|---|
| A tick | a 14 px box rounded 3, a 1.5 px `RouteOff` ring (`Muted` under the mouse); on, the accent with a dark tick. On the first line of its name, 8 px to the text. The Regions list too: a round tick read as a choice of one, and the dial beside it already has the round points | `Check`, `Switch` (the same box) |
| One of many | a 14 px circle with the same ring; picked, the ring and a 6 px dot in the accent. Round everywhere: the notice, the questions in the app, the install | `Choice` |
| A switch | 32 x 18, the accent with a dark knob when on (lighter under the mouse), a `RouteOff` ring when off | `Toggle`, `SwitchRow` (Settings' `Switch`, Discord's `DcSwitch`) |
| A field | `Field`, 1 px `Line`, rounded 6, `LineStrong` under the mouse, `FieldFocus` (the accent at 70 %, 4.1:1) with the keyboard in a text box (a list that drops down takes the focus ring); one line is 28 px. A text box with no name of its own takes its grey hint (`Tag`) as its name for a screen reader. Every `TextBox`, `PasswordBox` and `ComboBox`, with no style or with `FieldBox`, `FieldPwd`, `FieldCombo` | the base styles |
| A menu, or what drops down | `Surface`, 1 px `LineStrong`, rounded 10, its rows rounded 6. A row with more under it has a 10 px `Faint` chevron on its right and opens its rows beside it in the same box (only Cooldown on Accounts) | `ContextMenu`, the `ComboBox`'s list, every `Popup` |
| A button | a pill on every page and window (`Look.Round`): the window's own, the notice, Sign in to Steam, the install, What's new, Edit pinned pages; a dialog's title inside its box (`DialogGroup`, `DialogTitle`) | `Btn`, `Pill`, `Primary`, `PrimaryFill` |
| A red button | a pill with the red at 45 % round it and a faint red wash under the mouse (stronger pressed); disabled, a grey button as any other | `Danger` |
| A small square action | 28 px, rounded 6, white at 6 % under the mouse | `SqBtn` (`CfgSq`, `XhSq`, `AchSq`); in a form's row the framed `SetSq`, `TplSq` |
| A pick of one or a filter | a `Side` capsule with a 1 px `Line`, 24 px tabs rounded 12, the one picked in `Surface3`, SemiBold | `Capsule` and `Seg`, the filters |
| Under the mouse, pressed | a pill (filled or not) takes a white wash, 6 % under the mouse and 11 % pressed; a small square `InfoSoft` and `InfoPressed`; a red one its red wash, 8 % and 14 % | every style |
| Disabled | 0.45 of itself | every style |
| The keyboard's ring | 1 px accent, 2 px out; round round a pill | `FocusRing`, `PillFocusRing`, `NavFocusRing` |
| A dialog's or a panel's close | our X (E711, 11 px in a panel's `SqBtn`); Windows' only on the window's own buttons | |
| More (…) | our … (E712, 13 px): in a round 28 px `Pill` by a page's title, in a `SqBtn` on a row | |
| A link in a sentence | a `Hyperlink` in `Info`, underlined | |

Two of a kind, on purpose (keep both; pick by the rule):

| The two | Which one |
|---|---|
| A tick (`Check`, `Switch`) or a switch (`Toggle`, `SwitchRow`) | a tick picks or includes things (servers, accounts, the install's options, an automation in a list); a switch turns a page or a feature on and off, in Settings, Discord and Configs |
| A 28 px pill or a 24 px one (`RowBtn`, `RowPrimary`) | 28 for the page's actions; 24 only inside a row of a list |
| Filled, a pill or a word | filled for the one main action of a page or a state (`Primary`, `PrimaryFill`); a pill for the others that matter; a word (`LinkBtn`) for a light action, often at the end of a line |
| A red word or a red pill | a red word (`DangerLink`) undoes something you can turn back on (Turn off protection); a red pill (`Danger`) removes or resets (Remove, Remove Pickroute, Undo system changes) |
| The filters' capsule or the game tabs | the same look: a filter changes what the list shows, a tab what the page is about |
| A box rounded 8 or 10 | 8 for a box in the page's flow (a question, an error, the automation editor, a test's result); 10 for a card, a panel, a menu |
| A tick or a choice | a square tick for any of many (`Check`, Regions too); a round one only for one of many (`Choice`) |

The line at the top (blue, magenta, yellow, `TopLine`) is the one shape all four share: 2 px in full across the top of the
app's window (and 2 px on its toasts), 3 to 5 px on the web. In the app it runs blue to magenta and the yellow only at its
end (88 %); on the web the magenta is at 50 %.

On the site (gradients other than the top line looked cheap): the three colours only on the page's
top line (the body's 2 px border, the header's reading line, the loading screen and line) and where the site shows the app's own
window (its 2 px top line on screenshots and close-ups, the route's key). Every other line, mark and underline is the flat
`--t-accent`: the open FAQ question, the VPN table's head, the first Setup number, the guides' underlines and headings, the
guide cards and the reading line of a guide's contents, the 404's rule, the peek card and the story rail. The footer's name is
drawn in `--t-accent` with no blur glow (its drawing, light pass and reflection stay). Nothing glows: the marks on the app
window are plain rings, and buttons have no light edge or coloured shadow. The scrims that keep text readable over the 3D
scene (a fade to `--bg`) and the masks that fade a strip's edge are not colour gradients and stay. The marks on the app window (Features)
are 1.5 px `--t-accent` rings with a numbered `--t-accent` dot, and the same numbers in the page's text. The 3D scene's
labels sit on a solid `--t-bg` (no blur behind them). A label's box stays off the objects (the tower, the screen, the phone,
the mast and its site, the racks, the router) and off the route's line: it picks its side for the shot at rest and may take a
longer stem (44, 76, 112 or 150 px; 30, 62, 98 or 136 on a phone) to clear them (`tools/world-3d.test.mjs`).
The floor mirrors every object that stands on it, sharper near the camera's eye line and never above 9.5 m (the arc is
mirrored only where it comes down); the racks' lights are rows of short dashes with a halo of their own, not the bloom's. The loading screen is `--t-bg` with the top line, the name and a 2 px `--t-top` bar on a `--t-line` track, only on the home on a PC (a mouse). On a touch screen, and on every guide and the 404, there is no screen: the page shows at once over the poster, input is free, the same bar fills as a 3 px line at the very top (`html.ldp`), and the live scene fades in over the poster at `worldready` (on a phone the screen had held the page 4 to 9 s).
The 3D has three levels, and full is everyone's unless a device shows it cannot keep up (`site/assets/src/world.js`, `tools/site-3d-tiers.test.mjs`): full; lite, the same scene, shots, colours and glow with fewer pixels (at most 1.25 per CSS pixel on a phone and 1 on a PC, the floor's mirror and the bloom's render at a third); and none, the page's poster, as without WebGL. WebGL drawn in software gets none from the start; the oldest GPUs and a Chromium device with 2 GB or 2 cores start at lite. Then the first 2 s of motion decide: a median frame over 22 ms (or one in five over 34 ms) drops full to lite, over 45 ms drops lite to none, and the canvas fades back to the poster. The level is kept for the tab only; reduced motion measures nothing. `?3d=full|lite|off` or `localStorage cs2-3d` sets it by hand.

### Where they differ, and what was aligned

Aligned: the v5 dashboard typed the app's colors by hand, and its dark palette had near copies (`#151515` for `#171717`,
`#252525`/`#333333` for the lines, `#b4b4b4`/`#8c8c8c` for the greys): it now takes the tokens. The README card
(`social-preview.css`), `base.css` and `components.mjs` typed the same values by hand: they now read them too (no picture
changed). The dashboard's click map (`ui-map.js`) had five buttons in the beta.10 places and no box for Show all and What the app changed.

Different on purpose (bigger than a token, a design call): the site's fonts (Funnel) against the app's Segoe; the site's
filled buttons in `accent-deep` with white text against the app's in `accent` with dark text; the web's neutral text white.
Both have round buttons (pills). Change these only with the maintainer.

## Logo

A disc crossed by one jump: the connection leaves the ground (light blue), crosses the sky (deep blue) and lands on a new
point, the carrier's IP (a yellow core in a deep blue ring).

| Part | Colour | Theme.xaml key |
|---|---|---|
| the ground (lower piece) | `#5ba8f0` | `AccentColor` |
| the sky (upper crescent) and the ring round the point | `#2b74c2` | `AccentDeepColor` |
| the point's core | `#d8e03a` | `Top3` |

Rules: a free shape on a transparent background (no tile, no square behind it), no glow, no shadow, no gradient, no mask;
flat colours only from the table; it must read in one colour (the point becomes a hole). The yellow never touches the
background (it sits in its ring), so the same `.ico` works on light and dark taskbars. Drawn on a 32 grid: the disc's top on
y 2, the cut 4 wide (2 px at 16), a clear gap of 2 round the point, no tip thinner than 2.2. 16 and 24 px have their own
drawings, fitted to whole pixels (`logo-16.svg`, `logo-24.svg`); the other sizes are the master.

`node tools/logo.mjs` makes every file from `tools/logo-shape.mjs` (the numbers) and the three keys above (Playwright and
paper.js 0.12.18, see the top of the script; `--out <folder>` is a trial):

| File | Where it is used |
|---|---|
| `docs/assets/logo.svg` (master), `logo-black.svg`, `logo-white.svg` | the README card's signature; one-colour uses |
| `docs/assets/logo-16.svg`, `logo-24.svg` | the small sizes; `logo-24.svg` is also drawn by the window (below) |
| `docs/assets/app.ico` = `src/app.ico` | the exe, the taskbar, Alt+Tab and the tray: 16, 20, 24, 32, 40, 48, 64, 256 |
| `docs/assets/icon.png` (256) | the README header; the site's `img/icon.png` (header, loading screen, guide window bars) |
| `docs/assets/favicon.svg`, `favicon.ico`, `apple-touch-icon.png` | the site's `<head>` (the Pages workflow copies them to `img/`) |

The window draws the logo at the top of the sidebar, above Pinned (`SideLogo` in `src/MainWindow.xaml`, 24 px in the list
and 32 px in the tiles, the paths of `logo-24.svg` with the theme's brushes): change both together. The README card (`docs/assets/src/social-preview.html`)
signs with `logo.svg` in its lower left corner, and so does `banner.png` (`docs/assets/src/banner.html`, `render.cmd`). The
README's animated demo (`demo.gif`, `demo-mobile.gif` and their `.png` stills) draws `logo-24.svg` (desktop) and `logo.svg`
(phone) in its header; it is made outside git, so record it again when the logo
changes. The GitHub avatar is uploaded by
hand. `tests/LogoTests.cs` fails if any of these stop being the same logo, or if the logo gains a background, glow, mask or a
colour outside the table.

README badges: one row under the title, at most 6, all from shields.io in the flat style with the grey label and
`AccentDeepColor` (`2b74c2`) as the value colour; the build badge keeps its pass or fail colour. Release and downloads read
GitHub live; the VirusTotal badge sits in a `<!--rel:vtbadge-->` mark that `node tools/site-pages.mjs` fills from
`site/release.json`. `tests/DesignSyncTests.cs` checks all of this.

## Icons

The app's icons are a font of our own, Pickroute Icons (`src/Assets/Fonts/PickrouteIcons.ttf`, inside the exe), first in
the `Icons` key of `Theme.xaml`, then Segoe Fluent Icons and Segoe MDL2 Assets for what we don't draw. WPF looks each
character up in that order, so every icon in the app (the sidebar, the top bar, menus, toasts, notices, buttons) is ours,
and only the window's own buttons (minimise, maximise, restore, close: E921, E922, E923, E8BB) stay Windows'. Segoe Fluent
alone read as Windows' Settings: thin, generic, and with the wrong picture in places (Crosshairs was Add's "+",
Achievements a flag, Configs a bookshelf, Regions and the Network group two globes side by side).

The drawing, one file: `tools/icon-font/icons.mjs` (SVG path data). `node tools/icon-font/icons.mjs` makes the font: each
icon's lines are widened by WPF's own pen and joined with its solid parts into one outline (`Outline.cs`, the .NET SDK),
then written as TrueType with fontTools (`build.py`, Python). The same drawing makes the same file.

| Rule | |
|---|---|
| Grid | 24 units, 2 clear on each side; the font's em is the 20 units between (3 to 21 is the live area), as Segoe fills its em, so a 22 px icon is still 22 px and no size in the app changed |
| Line | one weight for every icon, 1.7 units (1.9 px at 22, 1.4 px at 16, 1.0 px at 12); round ends and round joins |
| Corners | 2.5 on boxes (a card, a server, a file), 3 on the tick box, 1 to 2 on small solid parts |
| The point | taken from the logo (the carrier's IP, a point in a ring): a page's or group's icon has at most one solid part, and only where it is a point with a meaning: the point in Connection's shield, the head in Accounts and Profiles, the centre of the crosshair and of the CS2 scope, the end of an automation, the centre of Log's clock and of Settings' gear, the mast's top. A clear gap round it, as round the logo's point. Action icons (copy, delete, chevrons) are lines only |
| Pictures | what the page does, not a generic sign: Connection a shield with the point; Servers two racks with their lights; Regions a globe; Network test a gauge; Accounts two people; Profiles a card with a face; Idle an hourglass; Achievements a trophy; Steam cleanup a broom; Configs a file with two sliders; Crosshairs CS2's crosshair (four lines, a gap and the dot) in its preview tile, so it has the others' ink; Automations "when, then" (a node, an arrow, a node); Log a clock going back; Settings a gear. Groups: Network a mast with waves (mobile data), CS2 a scope, Integrations a plug, Steam Steam's symbol |
| Sizes | as before: 22 px in the tiles (21 for groups), 16 in the list, 15 in search and menus, 12 to 14 on buttons, 10 to 11 small chevrons and closes. Another company's symbol stays smaller for the same ink (Discord 16/12/11, Steam 17; see [The window](#the-window)) |
| Colour | the text's: `Muted`, `Text` under the pointer, `Accent` when picked, the state's colour in toasts and notices. Never two colours in one icon |

Characters: an icon keeps the character the app already asked for (E8C8 copy, E74D delete, EA18 the shield...), so a new
drawing changes it everywhere at once. Two of Segoe's characters mean something else here, as the pages had them: E710
(Add in Segoe) is Crosshairs' crosshair and E7C1 (a flag in Segoe) Achievements' trophy; Add is F8B1 and the player's flag
F8B0, ours. A dialog's close (not the window's) is E711, our X. To add an icon: draw it in `icons.mjs` on the grid with the
rules above, run the script, and use its character; a module from outside still brings a Segoe character.
`tests/IconesTests.cs` fails when the font and `icons.mjs` differ, when a character the app uses isn't in the font (but the
window's buttons), when the `Icons` key or the exe lose the font, or when a sidebar icon (Discord's and Steam's symbols too)
has under 0.6x or over 1.6x the ink of the middle one at 22 px.

## App layout

Where each thing goes in the app, so every page reads the same way. The look of the window and its eight pages was drawn as HTML mock-ups first and ported to WPF page by page; the mock-ups and the steps are kept outside git. `tests/OrganizacaoTests.cs` reads the two tables
below and fails when `src/MainWindow.xaml` leaves them: a section out of order or in the wrong column, a Settings option
in another group, a name used twice, a section drawn as a box, a red button that is not last, a frame or a page title that
is off, a list that is missing, a route colour on something that isn't live, or a text that points to a place that is not
there.

### The window

- A 2 px line across the very top, over the sidebar and the top bar: `TopLine` in full, no glow.
- The sidebar, 104 px (168 px was too wide to the left and right of the icons), `Side` with a 1 px `Line` on its right (a logo
  in a corner read weak, with the pages stuck under it and an empty black below; so the logo and the version centred, the icon
  over the name, the pages under the logo with a clean gap, and Log and Settings at the foot): the logo centred on top, 32 px,
  14 px down; 24 px of air; the six
  pages you use (Connection to Profiles); at the foot Log and Settings, then Update and the version (11 px `Faint`, the app's
  font, not mono; while an update downloads, how much of it is here takes its place, "43%" in `Text`, as each language writes it), centred, 20 px over the bottom (`SideEnds`, 66, is the logo with its margins and those 20). Everything fits
  at the 660 px minimum height. A page: a 66 px row with a 58 px tile 8 px in from each side (`NavTile`), rounded 10, holding the icon
  (`Tag`, a character of the `Icons` font, 22 px) over the name (12 px, 6 px under), `Muted`; under the pointer the tile in `Surface` and the name
  in `Text`; the page picked has the tile in `Surface2`, the icon in `Accent`, the name white SemiBold and a 3 x 32 px
  `NavMark` on the sidebar's left edge. With the keyboard the tile gets a 1 px `Accent` ring rounded 10 (`NavFocusRing`).
  The tile is the row less 4 px over and under. A window under 660 px (1366x768 at 125 % leaves 576, 1080p at 200 %
  leaves 516) takes the gap under the logo to 8 and shares the rest between the eight rows, down to 44 px (`NavFit`; at 48, Update showing at 1080p and 200 % still pushed Profiles under Log); under 56 px the tile keeps 2 px over and under and the name sits 2 px under the icon (`NavTileFit`, `NavNameGap`), so the icon never touches the tile, and
  Profiles never goes under Log.
- The pages come from `src/Core/PageRegistry.cs` (id, name, icon, group, order, the module that brings it), never from the
  XAML; a page that isn't on (its part or module off, or not made yet) isn't drawn. They show in groups: Network (Connection,
  Servers, Regions, Network test), Steam (Accounts, Profiles, Idle and Achievements with Idle and Achievements on, Steam cleanup with Accounts), CS2
  (Configs, Crosshairs), Automation (Automations), Integrations (Discord; the app talking to another app, so not in CS2, and the place
  for the next ones, like Stream Deck; its icon a plug, U+E95F, as a chain read as a web link); from the app's core out,
  the outside last, next to the foot; Log and Settings at the foot (Modules joins them
  when it exists, with Suggestions as its tab). Pinned on top: Connection, Regions and Accounts to start with (a new install also pins Servers, after Connection: `PageRegistry.NewInstallPinned`; a settings file from before keeps its Pinned); each one pins
  its own. A pinned page shows in Pinned and in its group, lit in both. Pinned is edited in three places that do the same:
  a pencil (U+E70F, `NavStar`, `Faint`) beside the PINNED title in the list (in the tiles the PINNED label itself, with a
  9 px pencil, is the button: `NavPinnedLabel`), a page's right-click menu (Pin to the top or Unpin, Move up, Move down,
  Edit pinned pages…; the tiles have no star, so this is theirs), and Settings > Appearance > Pinned pages. A page's icon is a character of the `Icons` font ([Icons](#icons)), except
  another company's symbol: Discord's page draws Discord's own symbol (the path of the Symbol SVG on discord.com/branding,
  `PageRegistry.DiscordSymbol`, `Look.Mark`), its shape untouched (`Stretch="Uniform"`) but drawn like every other icon: in
  the icon's colour (`Muted`, `Text` under the pointer, `Accent` when picked; the Path's Fill follows the icon character's
  Foreground) and at the same ink. A filled shape weighs more than a line icon of the same box, so it is drawn smaller: 16 px
  in the tiles (22 px icons), 12 px in the list (16 px icons, centred in their column so the name stays 52 px in), 11 px in
  search (15 px icons, in the same 28 px column). Measured at 2x in the tiles: Regions 604 and Accounts 544 px² of ink, the
  symbol 545 at 16 px (1441 at 26). A bubble read as chat. A module from outside brings a character, never a shape.
  The same for a group: the Steam group's tile draws Steam's symbol (a trademark of Valve; the symbol of the STEAM logo in
  steam_brandAssets.eps on partner.steamgames.com/doc/marketing/branding, `PageRegistry.SteamSymbol`, `GroupMark`) in the
  icon's colour (`Muted`, `Text` under the pointer or open, `Accent` when it is lit for a page inside) at 17 px next to the
  21 px group icons: 654 px² of ink at 2x, Network 712, CS2 634. Only the tiles: the list's group titles and search stay
  text. CS2 keeps its target, as Valve has no CS2 symbol apart from the game's name.
- From 1336 px of window (in DIP, at the window's zoom: the page is never narrower than at 1240 with the tiles) the sidebar
  is a 200 px list, and stays one down to 1312 so dragging the edge doesn't make it jump (`PageRegistry.ShowList`). A page:
  a 30 px row 8 px in from each side, rounded 8, its 16 px icon 24 px in and its 13 px name 52 px in, `Muted`; under the pointer
  `Surface` and `Text`; the page picked `Surface2`, the icon in `Accent`, the name white SemiBold, a 3 x 16 px `NavMark` on
  the left edge (`NavRow`). A group's title: 34 px, 11 px SemiBold capitals in `Faint` 24 px in, 4 px over its first page's
  row (so about 16 px of air over it and the title reads with its own pages), a chevron 24 px from the right edge that folds
  it; folded, the title in `Muted` with how many pages it holds in 10 px mono (`NavHead`; kept). A star on the right of a
  row pins or unpins it (`NavStar`, 12 px, `Faint`, `Accent` when pinned, in the chevrons' column): it shows under the pointer,
  and on the page on screen while it is pinned. One grid (`SideInset` 24, `SideNameAt` 52): the logo, 24 px, starts 24 px in
  and sits on the top bar's line (its centre 20 px down), "Pickroute" (15 px Display SemiBold, `Text`) 52 px in beside it, so
  the top bar says only the page while the list shows; the version 24 px in. A centred logo over a list that starts on the
  left read as two axes, and the 40 px logo pushed the pages down (`SideLook` in `MainWindow.Nav.cs`).
- Under 1336 px the sidebar keeps its 104 px of tiles, 54 px tall (`NavTileRow`): a small star and PINNED (10 px SemiBold
  capitals, `Faint`, 22 px), the pinned pages, a line under them (1 px `Line`, 48 px wide, 8 px over and under it; its room comes off the height, it is not a row), then one tile per group (its icon over its name, how many pages in 10 px mono
  and a 7 px chevron side by side in the top right corner, 7 px down and 14 in, so at 200 % they no longer run into each other; `NavGroupTile`): a click opens it in place, its pages under it, the tile in `Surface`; it stays open or closed between starts (`NavTilesOpen`).
  A group of one page is that page's tile. The page on screen inside a closed group that Pinned doesn't show puts the
  `NavMark` on the group's tile and lights it as the page picked is (`Surface2`, the icon in `Accent`, the name white SemiBold). Settings > Appearance > Sidebar: Automatic (by default), Expanded (always the list), Compact
  (always the tiles). When the tiles still scroll at their shortest (1080p at 200 % with Integrations: its tile was cut
  under Log), Log and Settings share one row, side by side, 52 px each, their icons only, the name in the tooltip and kept
  for a screen reader, the `NavMark` only on Log's (on the sidebar's edge); measured from the scroll after the rows are set,
  not counted, and back one under the other once Log's row fits with 16 px to spare (`NavFootSide`, `FootSlack`), so
  dragging the edge near the limit doesn't make them flip. Never in the list. If the pages still don't fit, they scroll,
  the page on screen's tile scrolled into view; Log and Settings stay at the foot.
- The keyboard focus ring (`FocusRing`, 1 px `Accent`, 2 px out) shows only after Tab or an arrow key, and goes at the next
  click or when the window is activated again (otherwise a blue rectangle stayed on the sidebar after Alt+Tab; WPF
  draws it whenever the last input was a key, Alt included). `FocusRingShown` in `Theme.xaml` holds it for every ring.
- The top bar, 40 px: "Pickroute / Page" in 13 px (`Muted`, the "/" in `Faint`, the page in `Text`; only the page while the
  sidebar is the list, which has the name beside it), 24 px after it the
  search (a 250 x 26 field in `Field` with a 1 px `Line`, rounded 6: a 12 px magnifier, "Search pages and actions" in
  12.5 px `Faint` and Ctrl+K in a 10.5 px mono key box; in a narrow window (the 1020 px minimum, a laptop at 125 to 200 %)
  it has three states only, so the bell keeps its place by it: whole at 250 when that fits, else the magnifier alone at
  28 px, never a width in between (a field cut to "Sea…" read as broken), and beside the activity pill it steps aside when
  not even the magnifier fits (`SearchWidth` in `MainWindow.TopBar.cs`: at a fixed 250 it ran under the state chip with the bell hidden); a click or Ctrl+K opens it under the field, 420 wide like the
  Quick actions menu: a box to type in, then up to eight results, each its icon, its name and, on the right in `Faint`,
  where and what it is ("Network · Page", "Protection · Setting"); the arrows pick, Enter opens, Esc closes. Empty, it
  lists the pages and the Quick actions; the settings come with a word), 8 px after it the notice center's bell (a 26 px
  round button, 1 px `Line`, a 13 px bell in `Muted`, `Surface` and `Text` under the mouse; the unread count on its top right
  in a 14 px `Accent` pill, 9.5 px SemiBold `AccentText`, "99+" past 99, nothing at 0). A click opens the list under it, 432
  wide with 8 px inside, over the page and never a page of its own: NOTIFICATIONS (10.5 px `Faint` capitals) with Mark all
  as read and Clear all (`LinkBtn`) on its right, then one row per notification by time, newest first, 12 px in and 9 over and
  under, rounded 8 with `Lift` under the mouse: the toast's icon in its colour, the text in 12.5 px `Text` (`Muted` once
  read), under it where and when in 11.5 px `Muted` ("Connection · 14:02", "Pickroute" for what came while the window was in
  the notification area, "yesterday 09:30", "· ×3" when it repeated), and a 6 px `Accent` dot while unread; a row opens its
  page, and its right-click has Mark as read or unread, Dismiss and Copy message. The arrows move from row to row, Enter opens
  one, Esc closes the list. Its buttons (Star on GitHub, Dismiss) and a toast's button (Mobile data settings) are the
  pages' pills, the one `Primary` filled (`Look.Round` on the list and the toasts). A toast is read out by a screen reader as it
  comes (a live region: a warning or an error at once, the rest in turn). An error with no button of its own gets Report a
  problem; a version Windows blocked has none (`ToastNoButton`): a warning when the app tries again by itself, an error when only
  you can. At most 480 tall, then it scrolls. Empty: "No notifications." No coloured backgrounds, no
  animation on the bell. A toast that says OK or tells something while the window is open comes in read; a warning, an
  error, what came while the window was in the notification area and the weekly drops' reminder count on the bell, and so does a
  note said once only (Windows accepts a version it had blocked, `ToastUnread`). Opening a
  page reads its notices. A notice the app sees the end of (the phone dropped, protection on without a phone) gets a line of
  its own under where and when once protection is back, "✓ Resolved · 14:05" in 11.5 px `Good`, and is read; it stays in the
  list. A notice about one account (the weekly drops reminder for one) opens Accounts searched to it. Then the activity pill
  while something runs ("Join · joining EU Executes…"; only the command, "Change IP", while the state chip or Connection's own
  progress line says the step), with a 2 px moving line under the top bar, which stays off while the page in sight shows its
  own (never two at once; `TopLineShown`). The pill always reads whole: while it shows, the search gives it the width it
  needs (down to the magnifier, and only narrowing while the command runs, so the row doesn't move at each step), and steps
  aside when not even the magnifier fits, then "Pickroute /" too (1020 px, 1366x768 at 125 %); Ctrl+K still opens it
  (`FitTopBar` in `MainWindow.TopBar.cs`). What steps aside stays aside until the command ends, and during a Change IP it is
  decided against the chip at its widest step ("Reconnecting phone… attempt 3/3", `ChipGrows`), so the bell and the pill
  keep their place through every step. With too little room for the step, the command's name stays whole and only the
  step is shortened ("Turn on protection · turning on…", never "Turn on pro…"; `PillFloor`).
  Then on the right the state chip (24 px, rounded, a 10 % wash of the state's colour, its
  `StatusMark`, the state SemiBold and the IP in mono; a click goes to Connection), Quick actions (26 px, one pill in two
  halves on a 1 px `LineStrong`: a lightning mark in `Muted`, the main command SemiBold in `Text` (Next account, then the
  account it logs in to in `Accent`; Change IP & rejoin with fewer than 2 accounts), then a 26 px arrow that opens the
  Quick actions menu) and the window buttons (`Chrome`).
- The Quick actions menu: `Surface`, 1 px `LineStrong`, rounded 10, 420 wide, under the pill. A 10.5 px `Faint` title in
  capitals, then one row per command (Next account, Change IP & rejoin, Change IP; rounded 8, `Lift` under the mouse):
  a 15 px icon in `Muted`, the name in 13 px `Text` over its line of steps in 12 px `Faint` (" › " between steps), and
  the key in an 11.5 px mono box with a 1 px `LineStrong` outline on the right, in `Text` ("no key" in `Faint` when it has none). A step left out is
  struck through, and why follows in `Warn` ("new IP off: iPhone"); a command that can't run has its name in `Faint` and
  the line says what it needs in `Warn` ("Needs Phone setup · a click opens it"). Under a hairline: Steps of Next
  account… and Keys: Settings > Quick actions and keys (`LinkBtn`).
  A dialog covers the page, not this bar (`Dialog`, Phone setup's `SetupPane`, the safety page's `SafePane` and the doors' `StartPane`, all 40 px from
  the top, so the bar keeps its colours and the window buttons stay clickable). A dialog box (`DialogGroup`: a question, Phone
  setup, the two doors, the tour) is square, `Surface` with the `Edge` rim and a `LineStrong` line inside it, its title inside
  the box (`DialogTitle`: 16 px Display SemiBold on a 20 px line, 8 px over the text), the X 8 px from its right edge; its
  overlay has `Look.Round`, so its buttons are the pages' pills and its one `Primary` is filled (a title chip
  on the border and a square OK read as a Windows group box). The question box is 480 px wide; with a picture in it (the share
  card's preview, `DialogImage` in a 1 px `LineStrong` frame under the text) it is 640 px.
  When a hotkey, the notification area or the Jump List runs into your own question (a note being typed), nothing starts and
  a `Warn` line over its text says what didn't (`DialogFirst`, 8 px over the text: "Answer this first: Change IP didn't start.").
  With CS2 in front a question never comes over the game: from the notification area the window comes back minimized, its
  taskbar button flashes and a Windows notification says "Pickroute asks: …".
- The project's notice band (`MainWindow.ProjectConfig.cs`, only while the project config has a notice to show; otherwise the
  window is as without it): a row of its own under the top bar, over the page, never covering it. `Surface`, a 1 px `Line`
  under it, 16 px in and 10 px over and under: a 3 px strip on the left (`Warn` for a security notice, `Info` for news), 12 px
  after it the text in `Text`, wrapping, and on the right Update (`RowPrimary`, only when the notice asks for it and a newer
  version is known) and Got it (`RowBtn`). One notice at a time. Never a dialog or a Windows notification.
- The question about updates (`MainWindow.UpdateChoice.cs`): the same band (`AddBand`), `Info` strip, once in the life of an install
  that was there before the choice existed, with the window in front and nothing open on top. On the right Install updates automatically
  (`RowPrimary`) and Ask me first (`RowBtn`). Showing it already keeps the click as the answer, so ignoring it changes nothing.
- The status bar, 28 px, `Side` with a 1 px `Line` above it, 24 px in: the phone as Connection > Phone shows it (its mark,
  the state SemiBold, the detail in `Muted`) and the mobile data, and on the right Next account with its hotkey in
  a key box (Settings > Hotkeys and sounds). It only repeats what the app already shows. Its left part is a `DockPanel`: in a narrow window the phone's detail and the mobile data end in "..." (a `StackPanel` cut them in the middle of a word).
- Big windows (maximised on a 2560x1440 screen, it was very small): everything inside the window grows in
  steps with the window, the sidebar, the bars and the text together, so the proportions stay the ones drawn at 1240x800.
  Half the room over 1240x800 goes to size, half to space: `zoom = 1 + (min(width / 1240, height / 800) - 1) / 2`, rounded
  down to steps of 0.125, at most 1.25 (`ZoomFor`). 1 at 1240x800, on laptops and in every capture; 1.125 maximised at
  1920x1080 (13 px text at 14.6); 1.25 at 2560x1440 (16.25). It jumps only at about 1550x1000 and 1860x1200, never at every
  pixel of a drag, and it follows the window, not the screen. It is the `Zoom` resource (`Theme.xaml`, 1 there) as a
  `LayoutTransform` on the grid inside `RootBorder`; the main window puts its own in its resources. Popups (a list's dropdown,
  Preset, Add, Sync) take it from what opens them; tooltips and context menus don't, so their styles take `Zoom` too, and a
  menu made in code gets it by hand. The title bar's drag height follows the 40 px bar (`CaptionHeight = 40 * zoom`). The
  notice and the Steam sign-in windows stay at 1 with their tips. The click map divides by it (`Telemetry.ZoomOf`). A size
  of your own to pick (over 1.25 too) and very wide screens are for a later version.

### The page

- The frame: 24 px at the sides, 16 on top, 18 under the last thing. A page that ends in a list scrolling to the window's
  edge has 0 at the bottom (Regions, Accounts: the list keeps its own end clear). Profiles scrolls whole and ends 24 under
  Apply. Settings: its group list has 24,16,12,16, the groups sit 20 px to its right with 32 at the right and the bottom.
- The page's name first, 22 px Display SemiBold, and under it one line in 12.5 px `Muted` that says where things stand
  (12 servers on 2 IPs · all protected; 8 of 8 · 2 banned · nightfall in use; 3 entries · no warnings or errors), 3 px under
  it. The title sits in the same place on every page: its line is the title's 26.4 px, and a button or switch on its right
  (Add crosshair, Run again, Start N games) never makes it taller (-2 px over and under; a 32 px row put the module pages'
  title 3 px lower than the others, so it jumped between pages). The top bar names the page too, so nothing else repeats it as a title.
- A section is a title and a thin line, never a box: the title 14 px Display SemiBold on Connection and Configs, 16 px in
  Settings and on the steps of Profiles; a 1 px `Line` above a section that follows another (22 px apart on Connection,
  28 in Settings); the rows in it divided by `Line`, a table's rows by `LineSoft`. A list has no box round it: its head
  (26 px, 12 px `Faint`, a line under it) and its rows (a row under the mouse or picked in `Lift`, rounded 8).
- One filled button per page and state (`Primary`, `PrimaryFill`: the accent with dark text). On Connection: Turn on
  protection while it is off, Change IP, or Change IP & rejoin when there is a last server, and Phone setup while no
  phone is ready (see First run). Regions: Block slower. Servers: Join, on the row under the mouse or picked. Accounts:
  Log in, on the card under the mouse. Configs: Copy config…, and Copy to N accounts in its panel. Profiles: Apply to N
  accounts. Log: Save bug report. Settings has none. The rest are pills (`Pill`; `Btn` and `Primary` turn into pills on a
  page with `Look.Round`), plain words (`LinkBtn`) or a red word (`DangerLink`). A word at the right end of a line has a
  -8 px right margin, so its text ends where the pills end (its hover wash keeps the 8 px).
- The app's own message windows (`NoticeWindow`: install, already running, --restore, the usage stats question) have one
  `Primary` button, taken by Enter, and Esc on the other. The usage stats question is the one exception:
  Send stats and Don't send are both the grey `Btn` and Enter presses neither, so no answer is picked for you
  (`NoticeWindow.OkLook`, `even`); Esc and closing it are Don't send. The crash report question (1.2.0, "Pickroute closed
  by itself last time") is the other one, for the same reason: Send and Don't send the same grey `Btn`, Esc and closing are
  Don't send, and the report is in view from the start in a read-only `Mono` box (`moreShown`: `MoreCode`, 12 px, up to
  300 px high, the bug form's technical details box, no button to hide it), so it reads as something attached.
- **See the full list** (the usage stats notice and the install's step 3) is a `LinkBtn` with no padding, in `Info` in the
  notice and in `Accent` in the install's step 3 (as + Add a condition in a step), so it reads as something to click, not as
  grey text or a heading over the two answers.
- **The install's steps** (`SetupWindow`, `src/Views/SetupWindow.cs`, a new install only; an update keeps the one
  `NoticeWindow`): the same frame as `NoticeWindow` (3 px `TopLine`, one `DialogGroup`, 560 wide), a `Faint` "Step 2 of 4" line
  over the step, Back (`Ghost`) on the left, Cancel (`Btn`) and one `Primary` on the right (Next, Install on Where, Open
  Pickroute at the end). Each step is as tall as what it holds (a fixed height left a hole under the languages in
  step 1); on a small screen the step scrolls and the buttons stay in view. The install
  says modules, as Settings > Modules: Choose your modules, Customize modules · 6 of 9 selected (the real count), and under
  the ticks two `Faint` lines, Always included: … and Change this anytime in Settings > Modules. Choices are the round `Choice` radios (one of many), ticks per page
  are the square `Check` (any of many), options are `Switch` (the same box). Every box sits on its name's line, not in the middle of the
  name and its grey line, and the names are 12 px on every step. Off, a radio or a box is ringed in `RouteOff`, as the
  app's ticks (`LineStrong` hardly showed on `Surface`). Ticks that match no mix pick a Custom radio that can't be
  clicked; Custom is always in the list, greyed while one of the three mixes is picked, so the ticks never move down under
  the pointer. Step 3 shows the usage stats notice word for word in blocks: its first paragraph, then What is sent, Who
  keeps them and If you don't send, each title 12 px SemiBold `Text` over its part. The usage stats answer is two round radios with none picked and Next off until one is: no answer is picked for
  you, as in the notice. Before the notice, first in the step, Check for updates (`Switch`, on) and under it the two `Choice` radios of how
  updates install, the automatic one first with "Recommended." before its line, none picked, and a `Faint` line that says Next waits for one
  (while the check is on; with it off both radios are disabled and nothing is asked). The two questions come first so both answers of
  each show without scrolling at 1080p and 150 %. After the notice, what is already set: Count daily update checks (disabled while
  Check for updates is off, as in Settings > Updates), the desktop shortcut and Start with Windows, all `Switch`. Get test versions stays in Settings only. Install location
  has only the places offered as radios, never a field to type a folder, then Ready to install: one `Text` line per choice.
- **What's new** (`WhatsNewWindow`, 600 wide, once after each update and from Settings > About and Settings > Modules): the
  one screen an update shows. The same frame, the version and one `Muted` line under the title (showing a page starts nothing,
  nothing changes until Save), then NEW IN THIS VERSION (11 px SemiBold capitals, `Faint`) and per new page the Settings `Switch` row
  (its name SemiBold over one `OptSub` line, the switch on the right, set to what is on now); a page with no switch says
  Always on (12 px `Faint`) in the switch's place. Under them a `LinkBtn` "Your other pages (4)" with a chevron opens the
  pages that aren't new, folded at first; then one `Faint` line of the smaller new things. The foot: "Change this anytime in
  Settings > Modules." in `Faint`, Not now (grey `Btn`, Esc too) and Save, the one `Primary`. With protection on the phone's
  switch is greyed and its line says why. The rows scroll on a small screen; the title and the foot stay.
- **Edit pinned pages** (`PinnedWindow`, 440 wide; from Pinned's pencil, a page's right-click menu and Settings > Appearance):
  the same frame, one `Muted` line, PINNED and OTHER PAGES as above, a row per page with a 1 px `Line` over it: the `Check`
  tick, the page's icon (14 px, `Accent` when pinned, else `Muted`) and its name; a pinned row has Move up and Move down
  (28 px `Ghost` squares with the arrow characters) on the right, greyed at the ends. The title says Edit pinned pages. The foot: Restore defaults (`LinkBtn`, back to the
  three the app starts with), Cancel and Save (`Primary`).
- **See what is sent** (Settings > Privacy): a grey `Btn`, first in the row with Delete my stats, that
  turns into Hide what is sent. Under the row it opens one line in `Text` (on or off, and when the last report went), one
  `OptSub` line (the server adds the country; docs/TELEMETRY.md), and a read-only box (`StatsPreviewText`: `Field`, 1 px
  `Line`, `Mono` 11.5 px, 10,8 inside, 320 px high, scrolling both ways) with the three bodies under their names. No colour
  of its own: it shows, it doesn't ask.
- **What the app contacts** (Settings > Privacy): inside the See what is sent panel, under the box,
  a `Text` line in SemiBold, one `OptSub` line, then `ContactsText`: for each service `On now` in `Good` (or `Off now` in
  `Muted`), SemiBold, its name in SemiBold, its addresses in `Muted`, and under them what for in `Muted`. In that panel and not as
  a fold of its own, so Privacy keeps its 7 things to click.
- **Copy diagnostics** (Regions): a `LinkBtn` inside the warning's fold, under the rule's line (the fold
  opens by itself when the rule failed, which is when it is needed). Not in the top row: in Russian it pushed Refresh off the
  page. Copies text; a toast says so. No colour of its own.
- **How updates install** (Settings > Updates): one `SetRow` right under Check for updates with two `Choice` radios at the row's 13 px,
  Install updates automatically and Ask me first, each with one `OptSub` line. The install's step 3 has the same two with the same words
  (`UpdateChoice`). The radios have `Tag="note"`: greyed, only the circle and the name dim, and the line keeps `Faint`, because it says why. Both greyed while Check for updates is off; in a copy that can't replace its own exe the first is greyed and the
  lines say so.
- **Count daily update checks** (Settings > Updates): a `Switch` under that choice, with
  one `OptSub` line (it also says the half-hour open-app count, which goes with it), the same as the switches around it. Greyed (`IsEnabled` false) while Check for updates is off: with no
  check there is nothing to count. No colour of its own.
- **Check now** (Settings > Maintenance; in 1.1.0 a check could only be forced by turning on Get test
  versions): the first `SetRow` of Maintenance, right under App's update switches (App already has its 7 things), the same
  shape as Language and Remove Pickroute: its name, one `OptSub` line under it that says what the last check found (not
  checked yet, the latest version and when, a newer one, or why it failed), and a plain `Button` on the right. Greyed while
  Check for updates is off or a check runs. No colour of its own.
- **Settings > Updates, two parts**: the Updates group starts with a `CardTitle` line (11 px, `Faint`, the same small label
  cards use), Application updates, over the update switches, Check now and Project news; then a group of its own, Data updates,
  in the same section, so each keeps under its 7 things. Data updates is a `Switch` with one `OptSub` line,
  the sentence of what it can never do ("can't install software, run scripts or change the Pickroute executable"), greyed while
  Check for updates is off; then a `SetRow` Data in use: one `OptSub` line with the revision in use (or Built-in data), "Signature
  verified", when it was last checked and what it found, and a View history link in `Info`; Check now and Reset to built-in data
  as plain `Button`s on the right (Reset greyed while the built-in data is in use). No colour of its own.
- **Settings > Modules**: a group of its own between Privacy and App (so App keeps
  its 7 things), with its row in the list. Seven `Switch` rows in the sidebar's order, Connection and Servers, Accounts,
  Steam cleanup, Configs, Profiles, Show Idle and Show Achievements (both off from the start), each with one `OptSub` line, then a `SetRow` with one `OptSub` line: Regions is always on, and a page
  that is off leaves the sidebar and runs nothing in the background. Connection and Servers stays on while protection is on
  (a toast says to turn protection off first). No colour of its own. Under it a second group, More pages (so Pages keeps its
  7 things): Crosshairs and Discord as the same `Switch` rows (on unless turned off, as they always showed; Discord off also
  sends nothing to Discord), then a `SetRow` What's new with a grey `Btn` that opens the screen an update shows.
- The route's colours (`Top1` to `Top3`) only on the window's top line and the toast's strip, the brand's mark. Gradients elsewhere looked cheap, so the sidebar's mark, the route on Connection (`RouteOn`, `RouteMid`) and the
  dial's lit arc are the flat accent, and no other fill is a gradient. Everything else uses the one accent.
- A state shows with `StatusMark` (a filled square when all is well, other shapes for the rest, so it reads without its
  colour), not a dot. Green, amber and red only for a state, a ping against Regions > Ping under, or a ban.
- Connection's green "Protected" (the Status box, the top bar, the tray's tip, the route in colour) goes up through one gate:
  only when the last check read everything back (Windows Firewall running, on and not overridden by a group policy, the block,
  the routes, the CS2 lock). Otherwise the Status box says which part failed and what to do, in red or amber, never green.
- Fields are `FieldBox`, `FieldCombo` and `FieldPwd` (28 px, `Field`, rounded 6; a box with no style looks the same), ticks
  `Check` (a 14 px square rounded 3, Regions too), switches the Settings `Switch` (32 x 18), tabs `Tabs` (the game
  tabs on Regions), filters a capsule of radio buttons (the one picked in `Surface3`, SemiBold). See the table under Shape and space.
- The module pages (Crosshairs, and Idle, Achievements and Network test after it) share four parts, styles in `Theme.xaml`, so
  each page says the same thing the same way:
  - **A zone is** one part of a page's list that does its own thing (Idle: Running now, Needs your OK, Library): its title
    (`ZoneTitle`, 14 px Display SemiBold), how many in 11.5 px mono `Faint` 8 px after it (`ZoneCount`), its words on the right,
    and a 1 px `Line` under it; 28 px, 20 px over it (`Zone`). Its rows follow it with no box.
  - **An error on a page is** one block, the same on every page (`ErrorBlock`: `Field`, 1 px `BadLine`, the red at 35 %, rounded
    8, 16,14 inside): a red `StatusMark`, the title in `Bad` (`ErrorTitle`, 14 px Display SemiBold) that says what went wrong,
    one line in `Muted` (`ErrorText`) that says what it means for you, then the way out: the main button (`PrimaryFill`), a
    word (`LinkBtn`) and Copy details on the right. A field that is wrong says it in a red line under itself instead (a mark and
    the sentence in `Bad`, the field's edge `BadDim`), as Crosshairs' paste box does.
  - **An empty page is** centred (`EmptyCentre`: at most 520 px, 110 px under the title's line): one sentence
    (`EmptyTitle`, 16 px Display SemiBold), one line (`EmptyText`, 13 px `Muted`), the button that starts it and a second way
    in; more ways in are a list under a `Line` (`EmptyOpts`), each a row with a `LineSoft` under it (`EmptyOpt`: its button or
    name in a 150 px column, what it does in 12.5 px `Muted`). The line under the title says it too ("None saved yet").
  - **A question asked on the page** (not a dialog) sits where the thing it asks about is: `Field`, 1 px `LineStrong`,
    rounded 8, 12,10 inside (`Ask`); the question in `Text`, what it means in `Muted`, the buttons on the right. One that
    can't be undone the same way (Achievements' Lock all) has the red at 50 % round it (`AskDanger`, `BadAskLine`) and its
    button is the red one.
  - **The frame** (24,16,24,18) is the margin of the page's content, not the `ScrollViewer`'s padding, so a long list runs
    down to the status bar instead of stopping 18 px over it with a slice of the next row showing.
  - **A list that can grow to hundreds** (Servers, Log, Accounts) scrolls itself and makes only the rows on the screen
    (`VirtualizingStackPanel`, recycling, never inside the page's `ScrollViewer`). Things side by side (Accounts' cards,
    Profiles' two columns) go in lines of as many as fit (`ListLine`), so the lines are what the list makes. Inside a
    page of steps (Profiles) such a list has a `MaxHeight` (step 2: 10 lines of 42 px, so up to 20 accounts show whole)
    and `Look.WheelOut`, so the wheel goes on to the page at its top and bottom. A list of fixed-height rows that scrolls
    with the page under other zones (Idle's Library) stays in the page's `ScrollViewer` and holds only the rows around the
    view, in blocks of 16; the rows above and below are the list's padding, the same height, so nothing moves.
  - **A panel from the right** (Apply to accounts, History) and a question on the page take the keyboard when they open (the
    panel's ×, the question's Cancel), keep Tab inside them, close with Esc and give the keyboard back to the button they were
    opened from (the row's or the bar's …). A tick in a list only redraws the counts, never the list, so the keyboard stays
    on it, and a screen reader's Toggle counts as a click.
  - The words a language says differently by what they are about ("All" of achievements or of games is masculine in es,
    of accounts feminine) use their own key with the use after "::" (`Loc.In("All::games")`); English never shows it.
  - Plain words (`LinkBtn`) are 12 px, as in the rest of the app; the approved pictures drew them at 13.

### Four page shapes

1. **List** (Servers, Regions, Accounts, Configs, Crosshairs, Idle, Achievements, Log): the title, a bar, then the list down to the bottom. What you do
   before the list sits on the title's line or in the bar (Add, Paste and Import on Servers; On login and Add on
   Accounts; the game tabs, Preset and the quick picks on Regions; the Sync line on Configs). The bar: search first, then
   filters, the count, view and order, then the actions on the whole list, the red one last. Regions has its dial on the
   right (`RegionDialView`); Configs opens Copy config… and Compare as a panel from the right over the page dimmed
   (`CfgCopyPanel`, 440 px; `CfgComparePanel`, 460), and keeps Backups and snapshots folded under the list. Log has nothing
   to add: the list, and its buttons under it.
2. **Two columns** (Connection): left is what you do (the state, the IP servers see, the route, the buttons, What goes
   through the phone), right is what you look at and undo (Checks, Phone, Previous IPs), How it works last.
3. **Steps** (Profiles): one page that scrolls, three numbered steps (a 26 px ring, a faint line down to the next), each
   with its title and one line: The look, Accounts, Review and apply. Apply at the end of the last one.
4. **Options** (Settings): the groups' names in a list on the left (`SetNav`, 196 px; the group in view lit in `Lift`, a
   click goes to it; over it, Find a setting, 28 px, whose results take the list's place while it has text: the name over
   its group, a click scrolls to it and blinks it twice; Ctrl+F on the page; a notification that names a group or an option
   gets Open Settings; every page has Page settings beside its title, `PageSettingsLink`: a 12 px gear
   and the words in `LinkBtn`, 10 px after the title, which opens Settings with only that page's groups: listed in the list's
   place, "Settings for Accounts" and All groups on top, then each group's name once in 11 px SemiBold capitals with its
   options under it, and on the right only those groups; All groups, or leaving Settings, brings every group back
   (`PageSettingsGroups` in `MainWindow.SettingsFind.cs`; Regions has no settings of its own, so its gear opens a strip in
   the page instead, `RegionsInfo`, under the header, the list moving down and nothing covered: `Surface`, `LineStrong`
   1 px, radius 10, three columns of a 12.5 SemiBold line over a 12 px `Faint` one, blocks stay until Allow all also with
   protection off and the app closed, Windows Firewall must be on with Open Windows Firewall, the ping goes the way CS2 goes
   with What goes through the phone, and an X; the gear or the X toggle it, Esc closes it; it never points at another
   page's group), the groups one under the other on the right, at most 850 px wide (one section alone read empty when wider); on a wide
   window the list and the groups sit together in the middle, the scroll bar at the window's edge (`SettingsPad`); the list
   scrolls when the window is short. The list picks the group under a line 40 px from the top, and in the last screen of
   scroll that line slides to the bottom, so the end picks the last group: how you play first (protection,
   mobile data, the IP, the commands and their keys), then what is around the game (programs, flags, Steam), then the
   app; Remove Pickroute last, in red. A new group goes next to the group it changes. Each option is a row with the line
   above it: the name 13 px, the grey line in 12 px `Faint` under it, the switch or the field on the right.

### Page by page

- **Connection:** under the title, the mode and how the PC reaches the phone ("Game only · USB cable"). Left: the state
  (its mark, a 16 px title in the state's colour, one sentence), IP SERVERS SEE and the IP at 40 px mono with Copy, the
  route This PC > phone > Servers (each with one or two short lines: the home IP hidden, the phone and its carrier, what
  the servers see), the row of buttons with Turn off protection as a red word at its right end, Keep changing until the IP
  is in a new range under it (a `Check` with a `ModeHelp` "?", hidden with Change IP), then What goes through the phone: the
  four modes as cards, two by two (`UniformGrid`, 8 px between them), rounded 8 with no outline (a 1 px `Line` one under the pointer), its name, one
  `Faint` 12 px line on what it means (No phone's in `Warn`) and a 16 px round "?" on the right (`ModeHelp`) with the long
  text in its tooltip; the one picked in `Field` with a 1 px `Accent` outline, so it stands out from the three others. Under them Steam through the phone too and a
  line with a Page settings link to Mobile data. The Monthly data plan (one name everywhere) warns in a toast with a Monthly data
  plan button: at 80 % amber, at 100 % red (`Bad`, as the other red warnings, until closed) starting "Configured mobile data
  limit reached.". Right: Checks first (only the rows that need you, unless Show all, with Network test before it: it opens the Network test page; a
  row that can be fixed from there has its button under the detail, a `LinkBtn` at 20 px and 12 px: Kicks and bans, amber
  while CS2 runs without its console log, has Close and reopen CS2; while an IP change runs the summary line says "IP change
  in progress: the checks update when it's done." with a `Faint` mark instead of "All good" or amber, since the phone drops on
  purpose; a red row still counts), then Leak protection with no outline, a 1 px `Line` over
  it like Phone: the shield, its name in 14 px Display, a `ModeHelp` "?" with what it is, its state on the right (On for CS2
  in `Good`, Off in `Muted`, Off: no phone in `Warn`), CS2 only through the phone and Advanced › to the panel's Protection;
  then Phone (its buttons on the title's line), Previous IPs, How it works (it folds). Text that answers a click has the
  hand and no other look: the big IP copies it, the home IP's dots show or hide it like the eye, the phone in the route opens
  Phone setup, and a Previous IPs line copies its IP; with Hide usernames on the dots and the lines have no hand and do
  nothing (only the eye shows an IP then). A server Game only blocked puts an amber strip between the title and
  the columns (`WarnSoft`, a 1 px `Warn` outline, rounded 8): "Game only blocked a server:" in `Warn` SemiBold, the address
  in mono, how long ago in `Muted`, the reason under it, and Add to my servers (`Primary`), Change mode and Not now on the
  right. The Game only card says how many were blocked; Checks has an Unlisted servers row only for the blocks the strip
  isn't showing, so one block is never said three times at once. The settings shown here (CS2 only through the phone, Keep changing) are the panel's own, kept in step both ways.
- **Servers:** the paste box with Default port, Add, Paste, Import and Where to find IPs? on one line; the bar with the
  search, Refresh every 30 s, Refresh all, Copy IPs and Remove; the follow and slot bars when they show (`Field`, rounded 8,
  an `AccentLine` outline); the table Server (up to 560), Map 116, Players 140, Ping 78, Route 112, Join 80 (46 px rows, Protected
  with its mark, cut with an ellipsis 8 px before Join; the ping in mono coloured against Regions > Ping under). A wider window
  puts its extra room between Route and Join, so the numbers stay next to their server; "—" (nothing yet) in
  Map, Players and Ping is the same mono dash.
- **Searches:** 200 px on every page (Servers, Accounts, Configs, Crosshairs, Idle, Achievements, Log).
- **Regions:** the title's line counts (8 allowed · best 24 ms · region blocking on; "on" only while Windows Firewall enforces the rule), the list's source and Refresh on its right;
  the bar with the game tabs, Preset (a pill that opens the presets; the preset's name in a 96 px slot, so the pills after
  it never move; in it two rows of buttons, the picker with Apply preset and Save current selection, then Copy share link,
  Import preset… and Manage (a menu: Rename preset, then Remove preset under a line), then Apply when CS2 starts) and the
  pills Play in…, Closest 3, Europe only and Allow all
  (block off). Play in… (a `Pill` with a 7 px chevron; Change destination and the 6 px accent dot while playing in a place)
  opens a 600 px panel under it (`Surface`, `LineStrong`, rounded 10): "Play in" in `DisplayFont` 14 SemiBold, a `Sub` line, a
  200 px search (`FieldBox`, "Search a city or country": name, country or city, accents left aside), then two columns,
  countries and areas (250 px, `PlayRow`: 30 px rows, `Lift` under the mouse, the name SemiBold with its city or count in 11.5
  `Faint`, "4 of 6 cities" for an area where only part fits, "~214 ms" in 12 mono `Muted` on the right) and the cities by
  continent (`PlayChip`: 24 px chips in `Surface2` with the ping in 11 mono `Faint`), the column heads in 11.5 SemiBold
  capitals `Faint`. A place that can't be kept apart is `Faint`, its row says why on the right ("too close to London"; "maybe"
  when only an estimate says so), its chip has a dashed `LineStrong` outline instead of the fill; the panel's foot line says
  what the dashes mean. The search takes the focus; with nothing found one `Muted` line says so. Playing in a place puts a
  card on top of the list, the `RegionsPitch` look (`Surface2`, a 2 px `Accent` left border, rounded 0,6,6,0): "Playing in
  São Paulo" in `DisplayFont` 16 SemiBold with the country in `Muted`, Back to how it was (`LinkBtn`) on the right, then three
  lines with a 14 px mark each: the regions (an `Accent` tick; `Warn` text and mark, with Keep it as it is now, once they
  were changed by hand), the ping limit ("Matchmaking ping limit set to 228 ms · 3 accounts updated"; while CS2 is open a
  dashed `Warn` ring, "CS2 is open. The new ping limit applies after you restart the game." and "Apply it now in the CS2
  console:" with the command in a `Field` box and Copy), and where the server is expected ("Expected server: São Paulo ·
  ~213 ms", 14 SemiBold, an `Accent` ring with a dot, "Only São Paulo is allowed…" in 12 `Muted` under it; a `Good` tick and
  `Good` text once the last match landed in the place, `Warn` outside it; a 12 `Warn` line when the place only fits with a
  steady ping, with the ping now). No line promises a match ("always", "every match": a test refuses them). How it works is
  a `FoldLine`. While it is on, the max ping tip under the list and the warning about restarting CS2 don't show (one word,
  the card's; the warning comes back for a rule that failed); Ping under with Block slower; the regions by continent (a continent folds to one line), each with a round
  tick, its ping and a short bar; Only this region on the row under the mouse; the warning and the tip as one line each
  that opens; under them, only on CS2's tab after a Valve match landed in a region you blocked, the toast's words kept as
  a line with the warning's `Warn` mark ("Last match: Madrid, a region you blocked. Before your next queue, set Max Acceptable
  Matchmaking Ping to 52 in CS2."), gone when the regions blocked change or a next match is outside them; the dial on the right (as tall as the room; in a wider window than 1240 x 800 it sits in the middle of what is
  left, so maximised it is not by the list with the rest empty). On the dial a click on a spoke or its city turns that region
  on or off, a click on a continent's name the whole continent (the name goes `Text` and its spokes light under the pointer),
  and the white knob on the limit ring and its pill drag Ping under (the slider follows; nothing is blocked until Block
  slower). Each has the hand; the centre has none and does nothing. A continent's name has a tooltip with what its click
  does ("Europe: block all 8 regions"). Closest 3, the continent's pill and Block slower are off until Valve's list comes,
  and their tooltip then says so (`ToolTipService.ShowOnDisabled`). The list is 420 px up to a 1100 px page and then takes 0.3 of every
  pixel more, up to 600 (`RegionListWidth`), so on a big window the list grows too and not only the dial. Test each region is a `LinkBtn` word before Refresh, and Stop the test
  while it runs; it adds no block of text: a tested row has, in its bar's place, the word (good, fair, weak in `Good`, `Warn`,
  `Bad`; no answer in `Faint`, never weak) at 12 px and then ` ±jitter · loss%` in 11 px mono `Faint`, the whole result in its
  tooltip; a region whose ping got no answer says "no answer" in `UiFont` over the bar's room and the ping's (`NoPing`; the
  bar, empty anyway, goes; the ping's 56 px cut it); the test's average is the row's ping; the dial puts a 4 px dot of the same colour in the 8 px gap between the ping and the
  city (a 1.2 px `Faint` ring for no answer); the source line says "tested 2 min ago (estimated ping, not the game's own ping)". The notification area
  menu has CS2's regions too (the title line, the quick picks, the saved presets, Allow all), the same words as the page.
- **Network test:** in the Network group after Regions, always there (names, relays and Steam don't need the phone). The
  title's line says the last run ("Last run 16:42 · 3 s · USB cable · protected"; "no connection" when nothing answered), Share
  result and Copy result (`LinkBtn`s in `Text`, no IPs in what they make) and Run again on its right, the page's one filled button, a `Pill`
  when Phone setup is the way out. The answer first, as Connection's state: its mark, an 18 px Display title in the state's
  colour (Good `Good`, Playable with issues `Warn`, Broken `Bad`; Broken says why when it is one thing: "Broken: nothing on
  the internet answers"), one 12.5 px `Muted` line that always starts with the connection tested ("Phone, USB cable: …") and,
  on the right in 12 px `Faint`, the counts ("7 checks · 1 to fix · 1 to watch") over what changed since the run before
  ("changed since 16:05: DNS slower"), a `Line` under it. Then two columns, 400 px on the right, 44 between. Left: What to do
  (numbered in a 20 px `LineStrong` ring, each line with where it goes: Open Regions, Phone setup; or a ? that says it again;
  with nothing answering, Run it again last), Evidence (what is fine in one 12.5 px `Muted` line with a `Good` mark; Show
  all N opens every line, with its mark, name and what it found), Earlier runs (time 118 in 12 px mono `Faint` | mark |
  the answer and why in `Muted`; the last 20, kept in `network-tests.json` without IPs or network names, gone with Remove
  everything and `--restore`; Open Log). Right: Phone against home (Phone | Home, 90 px each: Ping at rest, Downloading,
  Uploading, Speed (Mbit/s, "41↓ 12↑"), Grade, 31 px rows; the numbers 12 px mono `Info`, the grade 13 px mono SemiBold, A `Good`, B and C `Warn`, D
  and F `Bad`; the conclusion under it in 12.5 px `Muted` (what the grades mean for CS2), then a 12 px `Faint` note 6 px lower (when tested, what it uses); Test under load runs only when pressed, up to 16 MB on the phone and 48 MB at home, and while it runs the conclusion line says what it measures in `Text` and the button which connection ("Testing home…");
  with nothing answering the table goes for "Not tested: no connection." in `Bad` and the phone's last grade) and Steam
  (150 | what it says, with its mark: Steam, CS2 matchmaking with a Steam Web API key, Steam on this PC; the note says when
  a new IP won't help and when it was checked). Empty: "Not run yet." with Run test and What it checks, and Under load
  in the list of ways in. Connection's Checks has Network test next to Show all, which opens this page.
- **Accounts:** the title's line counts and says the account in use; On login (Open CS2, Start Steam minimized, Offline
  mode) and Add on its right (its arrow holds Next account and Steps of Next account…); the bar
  with the search, the filters, the cards or rows switch, Most recent, Refresh and Show hidden (its place kept, as wide as
  the longer of Show hidden and Hide hidden, so nothing on the bar moves when an account is hidden); cards 236 px wide
  (`Surface`, rounded 10, the account in use with an accent outline). Rows by themselves from 8 accounts, cards under, until the cards or rows
  switch is used, and then its pick stays (`ShowRows`); nothing on the page offers it. Under the title's line, a line of
  its own in 12 px `Faint` for CS2's weekly drops: "Weekly drops · 2 of 8 marked · reset in about 4 d 13 h" ("resetting
  about now" within an hour of it; always "about", Valve publishes no time, and its tip says so). Marked, never claimed as a
  fact: the app can't check Steam. Each account has a gift left of its star (`AccDrop`, the `DropMark` drawing, 16 px, a
  1.2 px line in `RouteOff`; `Good` with an 8 px `Good` circle and a check on its corner once this week's drop is marked,
  so it is never the colour alone); a click marks or unmarks it and the toast has Undo. With its reminder on, a 5 px `Accent`
  dot on the gift's top right; the right-click menu has Mark weekly drop as claimed and Remind me each week; a card adds
  "2.5 h played this week" under the level and hours when the public profile has them (the table has it in the gift's tip).
  Right of the star, on the card and the row, a ⋯ (`AccMore`, 24 px, the `Icons` More glyph in `RouteOff`, `Text` under the
  mouse) opens the account's own right-click menu under it: the same items, so the two ways never differ.
  The page's panel (Weekly drops) has Show weekly drops (on; off hides the line, the gifts and the menu lines and stops the
  reminders) and the reminders' switch. After the weekly drops line, 10 px on, a 12 px `Info` link with what shows ("Show: all
  accounts ▾", gone with the line): its menu, under SHOW (10.5 px `Faint` capitals, not clickable), picks All accounts, Marked
  as claimed, Not marked or Reminder on (a check on the one in use; not kept after a restart), then under ACTIONS Mark shown as
  claimed (n) and Unmark shown (n), n the accounts each would change among all the search and filters show, off at 0 (the toast
  has Undo), and Drop history…, a
  window with the last 8 weeks ("This week: 2 of 8 marked (Ana, Rui)") and that a mark is not proof.
  A row's tags stop at 240 px with "…" (a card's at its edge), and their tip has them in full. An account's right-click menu
  stays one list; Cooldown is one line in it, and its 9 (the times, Custom cooldown…, Clear cooldown) open beside it.
- **Configs:** the Sync line ("Sync: from main account nightfall · last run …") opens its menu (the four modes, When,
  What it copies, New accounts, Sync now, Undo last sync; New accounts is a tick and a 196 px `FieldCombo` on one line, "Give each
  one the look of" a random pro player, a pro no other account has, one of my starred pros or a player by name, a 12 px `Faint`
  line under it, and is never greyed out with Sync off); while the sync waits for a Copy (an account whose copy was cut short), a
  12 px `Warn` line 6 px under it says which account and what to do, up to 900 px wide so a long name wraps, without the name with
  Hide usernames on, and gone once it is settled; the bar with the search (from 8 accounts), the count, Compare and Copy
  config…; the table Account (up to 600, so on a big window the rest stays next to the name), Last change (up to 180), Sync status (up to 200), Auto-sync (54 px rows, the crosshair in a 36 px box, … for more;
  a custom crosshair colour said as a word, the box draws it; with Sync off every Auto-sync switch draws off at 40 % and keeps
  its value; many accounts with the same crosshair as one line, "4 accounts with the same crosshair as nightfall", with Show (`LinkBtn`, 20 px)
  right after its name); Backups and snapshots folded under it (Backups, then Snapshots folded inside). An account's … also has Save
  crosshair to library, Copy crosshair code and Another pro player's look; an account with a pro's look says "Pro crosshair · name" in
  12 px `Muted` 8 px after its tags, then Another one (`LinkBtn` in `Faint`, 12 px).
- **Crosshairs:** the title's line counts ("6 saved · 6 accounts · CS2 closed", CS2 open in `Warn`); Add crosshair on its
  right, the page's one filled button, opens the paste box under it (`Field`, `LineStrong`, rounded 8: a 420 px field on `Bg`
  that takes the code or the whole message with it, Save and Cancel; a good code is drawn at once with its line in mono, an
  old CSGO code says it was turned into a CS2 one, a code cut short says so in a red line under the field). The bar: the
  search (200 px, a 12 px magnifier in it), From an account… (the accounts with a crosshair, a click saves it under the
  account's Steam name, or "Crosshair" without one, never its login) and … (Import a list…, Export the list…). The table: the crosshair drawn in a 36 px box (`#0E0E10`,
  `LineStrong`, rounded 6), the name over its line in 12.5 px mono `Muted` (as Configs says a crosshair), the code in 12 px mono
  cut with "...", Apply… (a `RowBtn`, the same width on every row and in the head: a click on the row still opens it), Copy and … (Apply to accounts…, Rename…, Copy code, Copy share link, Copy console commands, then Remove under
  a line); the paste box also takes a share link, and says "From a share link · “name”" in `Text` right after the crosshair
  drawn, before its line in mono (an old CSGO code's note stays on the right in `Faint`); 54 px
  rows with `LineSoft` under them, the row under the pointer or picked in `Lift`, rounded 8. A click on a row opens Apply to
  accounts as a 440 px panel from the right over the page dimmed at 50 %, like Configs' Copy config…: the crosshair, then the
  accounts in three groups, Can change (ticked; All and None), Already has it and Needs one CS2 launch (no CS2 settings file
  yet), each a 36 px row with its own crosshair at 22 px; at its foot "3 accounts will change." in `Text`, the backup and Undo
  last sync, and Apply to N accounts. With CS2 open a `Warn` state under the list says Apply to accounts waits until CS2
  closes. Empty: No crosshairs yet. with its three ways in (paste a code with Add, From an account…, Import a list…).
  Under the title, two tabs (`Tabs`, as Regions' games): My crosshairs (all of the above) and Pro players. Pro players has its
  own bar (its search, 200 px; All | Starred as `Tabs`; how many in 11.5 px mono `Faint`; on the right in 12 px `Faint` that
  each is the look the player used in a recent match, not endorsed by them), a head (Player, Viewmodel) and the same 54 px rows:
  the crosshair drawn, the nick over its line in mono (24 px to the next column), a 270 px column with the viewmodel's numbers
  in 12 px mono ("FOV 68 · 2.5 / 0 / -1.5") over "Seen in a match: 11 Dec 2026" in 11.5 px `Muted`, a star (`Faint`, filled
  `Warn` when starred), Apply…, Copy and … (Apply to accounts…, Save to my crosshairs, Copy code, Copy console commands). No
  photos, team names or logos. Apply to accounts for a pro has the viewmodel on a line of its own under the crosshair's, and no
  Needs one CS2 launch group: an account without a settings file gets one with only the crosshair and the viewmodel; an account
  with a pro's look says "Pro crosshair · name" on its right.
- **Discord:** in the CS2 group after Crosshairs, always there; nothing talks to Discord until Show CS2 on Discord (the
  page's switch, on the title's right) is on. Under the title, Discord's state as Network test's last run: its mark, then
  "Showing on Discord · Changes go to Discord within 15 seconds." (Off `Faint`, On with CS2 closed `Accent`, Showing `Good`,
  no application or no answer `Warn`). Two columns, 360 px on the right, 44 between. Left, in `Zone`s: Saved presets first (one row: a
  `FieldCombo` with the saved names, the name's `FieldBox`, Save and Delete as `Pill`s, a 12 px `Faint` line under it that says which
  preset is in use, `Warn` when the page moved on from it, `Bad` for a wrong name; the page picks its preset in the list, none when it differs from all), What it says (Activity name first, a
  `FieldBox` with "Pickroute" as its hint and a 12 px `Faint` line under it: blank keeps the application's name, anything written
  goes on top in Discord, in the preview and in Shown as's line; the logo is never required: a 12 px `Faint` line under the Images title
  says No image hides it (No image is a transparent picture, `blank.png`: with none Discord draws the application's icon there;
  the preview keeps the same empty 72 px space), and the small image goes only with a large one, in the preview and to Discord; then Lines for as a Settings row (a 200 px `FieldCombo`:
  Everywhere, In the menu, In matchmaking, On a community server; a place's empty box shows everywhere's line as its hint, and the
  preview's example follows the place), then two
  `FieldBox` lines with their counts in 11.5 px mono `Faint` only from 100 characters, the markers as 12 px pills on `Field`
  that go in at the cursor, each tip saying what it writes now, {map}, {server}, {score} and {round} at 45 % while their switch is off; then
  Shown as, Show time played and Count from as Settings rows, Count from only while the time is on), a place with lines of its own marked "· own lines" in Lines for, What it shares right under it (a 12 px `Warn` line first while Hide usernames is on, saying what stays empty; Share the map, Share the score, Share the server's name:
  switch rows; the map and the server ask first, the score is empty while Hide usernames is on), Images (two `FieldCombo`s; Custom image, last in each, opens its link's `FieldBox` under it, with an Upload image… `Pill` beside it, with a `Bad` line for a wrong
  link and a `Warn` one for a Discord file link or a picture the preview couldn't load; Hover text under each, its hint the
  image's own words; Opens when clicked under the large one; a 12 px `Faint` line under both while an own image is picked says
  it is public and downloaded by Discord), Buttons (text 180 px and link, a `Bad` line under a wrong one),
  Advanced (folded, Show and Hide on its title's line, open when an own Application ID is set: the ID in mono, Open the
  Developer Portal a `Pill`), then Reset to default (a `Pill`, asks first). Right: Preview (with the switch off, "Preview
  only · not on Discord" in 12 px `Faint` on its title's line), drawn as Discord draws an activity, in Discord's
  own dark colours (the page's `Dc*` brushes, not the app's: card `#232428`, name `#F2F3F5`, text `#DBDEE1`, buttons
  `#4E5058`): "Playing", the 72 px image rounded 8 with the small one in a ring on its corner, the name, the two lines, the
  time, the buttons at full width, rounded 8; at 50 % with the switch off. Preview as picks the example, and a 12 px `Faint`
  line says what the example is and that IP, carrier, region and accounts never go. The images are the site's
  (`site/img/discord`, made by `tools/discord-images.mjs` from the logo and the 3D renders) with a copy in the app for the
  preview. {protected} and the shield say only "protected", never "not protected".
- **Idle:** in the Steam group before Achievements, shown only with Idle and Achievements on. The title's line counts what
  runs ("4 running · 5.2 h this session · Steam: atlas · 4 of 32 at once"; with nothing running only "0 running · Steam:
  atlas"); Start N games, the page's one filled button, sits on the title's right only while games are ticked. The same
  grey line as Achievements the first time. Then three zones (`Zone`), and each game is in one of them only: **Running
  now** (36 px rows: the game's two letters in a 24 px `Surface3` box rounded 4, its name, Running in `Good` with the time
  in 12 px mono `Info` right after it ("1:24", hours:minutes, a clock that runs only while the page is open and a game
  idles), its hours in all in 12.5 px `Faint` aligned right, 16 px before Stop, so the decimals line up (only the number in
  mono: "412.6" mono, " h in all" in `UiFont`) and Stop; CS2 open is the last row, a hollow mark and "Counted by CS2
  itself" in `Muted`, no Stop; Stop all and an arrow that folds the zone on its right; 5 rows, 2 when the page is under 700 px high, then Show
  all N, so Library stays in sight at 150 and 200 % scale; the rows shown are worked out again when the page's height
  crosses 700 px (a resize, maximise, a scale change), not only when the zone fills), **Needs your OK** (44 px rows: a
  game still in Steam's refund window, its name over "Bought 2 days ago:" in `Warn` and "idling can use up Steam's 2 hours
  for a refund." in `Muted`, with Idle anyway (`Pill`) and Don't idle) and **Library** (the search, 200 px; All / Installed
  / Never played in a capsule with counts; the order (Last played, Most hours, Name) as a `Pill` with a chevron; … with
  Refresh and Untick all; then 40 px rows: tick 28 | letters 34 | name | Hours 110 in mono `Info`, aligned right with its title, 24 px before the next column | Last played 140 in
  `Faint` ("Last week", "3 weeks ago", "Oct 2026") | 300 for a red mark and Didn't start, or a hollow mark and Stopped,
  the reason in the row's tooltip). Steam closed: the empty page, "Steam isn't running." with Open Steam and "Steam is
  open? Refresh". The helper can't start (UAC off): the ErrorBlock "Couldn't start the Steam helper" with Try again, How to
  turn UAC back on (Windows' own UAC settings) and Copy details, and the ticked rows say Didn't start.
- **Achievements:** in the Steam group, shown only with Idle and Achievements on (Settings > Modules, off from the start). The
  title's line starts with the game, its name SemiBold `Text` with a 9 px chevron, which opens the picker (the games played
  last first, then the rest; never CS2), then "Steam: atlas · 31 of 51 unlocked · 1 set by the game's servers" and the changes
  waiting in `Text` ("3 changes: 2 to unlock, 1 to lock"). Discard and Apply N changes (the page's one filled button) sit on
  the title's right only while there are changes. The first time, a 12 px `Faint` line with an info icon says "It uses the
  Steam already open on this PC: no password or token asked. You use these at your own risk; Pickroute isn't responsible."
  with Got it (one flag for Idle and Achievements). The bar: the search (200
  px), All / Unlocked / Locked in a capsule (`LineStrong`, rounded 14; the one picked in `Surface3`, SemiBold) with each count
  in 11 px mono, and … (Unlock all, Refresh, History, then Lock all… in `Bad` under a line). The table: the picture in a 32 px
  box rounded 4 (Steam's own picture; while it doesn't come, a flag: unlocked `Surface3` with the flag in `Text`, locked
  `Field` with a `Line` round it and the flag in `#5D5F64`), the name over its line in 12 px `Muted`, Status (190 px, so the
  title fits every row: the date in 12.5 px mono `Muted`, so the name stays what the eye reads first, or Locked in `Faint`, or the change waiting) and the tick (`Check`); 52 px rows, `Lift` under the pointer. A tick only
  marks: its row says Unlocks on Apply (`Accent`) or Locks on Apply (`Warn`) and its picture follows. One the game's servers
  set has a lock in its box and "Set by the game's servers" with a lock, and no tick (its words take the tick's column too). Apply, Unlock all and
  Lock all change only the Steam account the list was read on; with Steam on another one they say so and change nothing. Unlock all only ticks; Lock all… asks on
  the page under the bar (`AskDanger`: "Locks 31 achievements in Portal 2 now. ⋯ > History unlocks them again, with
  today's date." with Lock 31, `Bad` with dark text, and Cancel). History is a 440 px panel from the right, like Apply to
  accounts: each change with what it did, its date in mono and Undo (only on the Steam account it was made on). Empty: Pick a
  game to see its achievements., Pick a game and Recent with the games played last. An error: the ErrorBlock ("Steam didn't
  send this game's stats in time", Try again, Open Steam, Copy details) with the bar and the columns under it, counts "—".
- **Steam cleanup:** in the Steam group after Achievements, shown with Accounts. The title's line: "6 folders · 2.41 GB ·
  Steam closed" ("Measuring…" while it measures); the page's one filled button on the title's right only while folders are
  ticked, always with the size: "Send 3 to Recycle Bin (2.41 GB)", or "Close Steam and clean (2.41 GB)" while Steam is open
  (asks first, as the launch options do, saying CS2, a game started from Steam and a download stop with it, then opens Steam
  again). Under it the grey line with an info icon, always there: only Steam's temporary files and diagnostic data, never
  games, saves, settings or screenshots, everything to the Recycle Bin where you can restore it (no promise about sign-ins:
  the web cache can ask for one). Steam open: a `Warn` state as Crosshairs' CS2 one, "Steam is open" with Close Steam (a
  `LinkBtn`, closes only). After a run: a `Good` mark, what moved ("3 folders (1.79 GB) moved to the Recycle Bin. You can
  restore them there.") and Open Recycle Bin. Then the zone Files available for cleanup (Select all, Deselect all, Refresh
  on its right) and 52 px rows as Idle's: tick 28 | the name over its 12 px `Muted` line (what Steam does without it) |
  Location 260 in 12 px mono `Faint` | Size 110 in 12.5 px mono `Info`, on the right. The rows ticked from the start come
  first (the library and store cache, logs, crash dumps), then the download cache, the shader caches (one row per library,
  named with its disk: "Shader cache (D:)") and the Steam web cache. A folder that can't go has a red mark in the tick's
  place and its line in `Bad` (a link or junction on its path or inside, no Recycle Bin on its disk); the full path in the
  row's tooltip. Empty: Steam wasn't found on this PC. with Pick the Steam folder… (the filled button; only a real folder
  with steam.exe, for this run of the app) and Refresh, or Nothing to clean. with Refresh.
- **Automations:** the only page of the Automation group, always shown (no part). The title with New automation on its right
  (`Primary`, a + icon), then "Things the app does by itself when something happens in CS2. 3 of yours are on · 5 ran today"
  (12.5 px `Muted`) and the grey line with an info icon (never the IP in a match, never protection off, Test changes nothing).
  Four zones, in this order, each a 16 px title (`AutoZoneTitle`, over the rows' 13) 28 px under the zone before, with a
  12 px `Muted` note on the right: Your automations ("Edit any of them, or start a new one": the three ready-made ones as saved or as
  they come, then the ones you made, from `AutoMineRowTpl`), What happened, Built-in automations ("Each is changed on its own page": they run as
  before; only Weak connection has a switch, the same setting as Connection > Page settings > Mobile data; each says where it
  is changed: Change in Regions, Settings, Connection, Configs), Quick actions (the top bar menu's three commands with the
  same icon, name, key chip and line of steps as `QaNext`, `QaRejoin`, `QaChange`; "Also in the top bar"), last.
  A row: a `Switch` before the 13 px SemiBold name (built-in ones: 22 px in, no switch), its state next to it (11.5 px
  SemiBold: On `Good`, Off `Muted`, Stopped `Warn`, Always on `Good`), one you made adds "Custom" (11 px `Faint` in a
  `LineStrong` outline, radius 9); its sentence 22 px in (12.5 px `Muted`, at most 760 wide): "When what starts it, its
  conditions: a step, then a step." as said aloud, the parts you can change in `Info` (never bold); when it last ran
  (12 px, "Last time: today 14:02, done": `Good` done, `Bad` failed, `Warn` waiting or not confirmed, `Muted` stopped halfway,
  didn't run or never ran). On the right, `LinkBtn`s in `Text`: Test, then for yours Edit and a … (Duplicate; Back to how it came for a
  ready-made one, Delete for yours, both asked first), for the built-in ones the place it is changed in `Muted`.
  Edit opens the editor under its row (the row loses its line; Edit becomes Close): `AutoEditFrame` (`Surface`, 1 px `Line`,
  radius 8, 16,14 in, 30 px from the left, as wide as the page lets it up to 900, whatever it holds, so Save never moves when
  the template changes). Its blocks under 12 px SemiBold `Muted` capitals (headings for a screen reader), 20 px apart: CHOOSE A TEMPLATE
  (New automation only: `Pill`s, Start from scratch, the three and the ideas, one Tab stop with the arrows between them; the one
  picked in the chosen look, `Surface3` under it as a `Seg`; once picked they close to "Template: name · Change"), WHEN (a `FieldCombo` 280 wide and the trigger's own
  values: the ping and for how long, Also when it only kicks me, how CS2 closes), ONLY IF (each condition a chip: `Lift`,
  1 px `LineStrong`, radius 14, its words or boxes and an X; + Add a condition in `Accent` opens the list menu), DO (each
  step numbered in 12 px `Faint` mono, 18 px wide, as Settings > Quick actions and keys > Next account: the action's `FieldCombo` 280 wide, its
  values, and up, down and X on the right; a step after the next server of a chain (or a wait for a slot) runs only when it found
  nothing, so "If no server fits:" (or "If no slot opens:") in 12 px SemiBold `Muted` goes before it; a chain with no servers is a
  `Warn` line with the warning icon, where Save says it can't save so; the line of what a chain skips sits on the left under its
  boxes; + Add a step; a `Warn` line with the warning icon when another changes the region preset at the same moment, saying which preset stays), a `Warn` line when a step closes CS2 or changes the IP (it asks once; no "(asks once)" in the steps' names), and
  under a `Line` Name, Runs at most … times an hour, Cancel and Save (`Primary`; Save and turn on for a new one). That last line
  has `Surface` under it and stays at the bottom of the page, over the steps, while the editor goes past it (the window at its
  smallest). Esc cancels the editor and Enter in Name saves it, when nothing is open over the page. New automation
  opens the same editor at the end of Your automations, under "New automation". Test opens a box under the row (`AutoTestFrame`:
  `Surface2`, 1 px `Line`, radius 8, 12 px in; 12.5 px) and becomes Hide test: first the verdict in SemiBold, "Would run now." in `Good` or "Wouldn't run now: why." in `Muted` (the app's own:
  "Only a test, nothing changed." in `Info`), then "If … now:", a ✓ or ✗ per thing checked and a ›
  per step it would take (when it wouldn't run, the steps before the first ✗ under "Steps that would still run first:" and the
  rest under "Steps that would be skipped:"), and last "Only a test: nothing changed." in `Faint`; a test
  never goes in What happened. Turning on one that changes the IP asks first (`Ask`: its sentence, its limits, then "Can't
  be undone: the new IP, the account switch.", Turn on and Keep off). What happened (under Your automations, the last 5 and Show all (N) as a `LinkBtn`): a 7 px dot in the run's colour, "today
  14:02 · name · done" (12.5 px) and a Built-in tag, then what happened in sentences in 12 px `Muted`; Copy on the
  zone's right. Empty: "Nothing has run yet.".
- **Profiles:** 1 The look (the template and its fields, the picture, Privacy; Copy the look of an account…), 2 Accounts
  (Pick All, Signed in, None and the count on the step's line; two columns of accounts with Sign in), 3 Review and apply
  (Fields to change, Now, After and Status for the accounts picked, Use this template on new accounts, Apply; Restore
  originals and Sign out of all as words under it). The look's fields and Review's After are 640 px at most: on a
  big window the picture, Privacy and Status stay next to them instead of at the window's edge.
- **Log:** the search and the filters on the title's line; rows of time (mono), mark and text (the entry SemiBold, the
  rest in `Info`); under a line, Copy all, What the app changed, Save bug report, Report a problem, and Clear screen as a
  word at the right. Report a problem opens a form over the page (600 px, the Feature ideas panel's shade and frame) in two
  steps, with the questions' X at the top right: Problem or Idea as `Seg` tabs in a `Capsule`, the box (4000 characters, count in `Mono`
  under it), Attach diagnostic files as a `Switch` with its line, and Let the developer contact me as a `Switch` (off) that
  opens a 280 px `FieldBox` for an e-mail or a Discord name, with its line; then Review your report: Your message, Diagnostic files
  (name, files and size, View diagnostic files as an `Accent` word on the right), the two versions and the Contact under `Key` labels,
  the ID and token's line in `OptSub`, and Show technical details opening a read-only `Mono` box with every field and file as it goes.
  Review report and Send report are the filled buttons, Cancel and Back the plain ones, Use GitHub instead a word in
  `Accent` on the left. A reply from the developer is a card between the title's line and the rows, only while there is
  one: `Surface` with a `LineStrong` frame (radius 6) and a 2 px `Accent` edge on the left; on its first line the chat icon in
  `Accent`, Reply from the developer SemiBold 13.5 and "to your problem report of 14 Dec." in `Faint`, then Fixed in X as a
  `Good` pill on `GoodSoft` and the questions' X; your words in `Faint` 12 after a 2 px `LineStrong` bar; the developer's text in
  `Text` (yours in `Muted`, after You:), 900 px wide at most, a long one cut to 5 lines with Show more as an `Accent` word; Reply
  as a plain button, or the box (140 px at most, it scrolls) with Send reply (filled), Cancel and the count in `Mono`; a quiet
  line in `Faint` on the right ("You can send 2 more replies", `Warn` for an error). Where the talk is (Waiting for your reply, Waiting
  for the developer, Closed) in `Muted` 12 before the pill; a reply not read yet has a 7 px `Accent` dot before the title, and
  the Log in the sidebar the same dot at its icon's top right (`Look.Dot`: 7 px on the tiles, 6 px on the list). At most 3
  cards, 420 px at most (they scroll).
- **Feature ideas:** Log > Feature ideas opens a 600 px panel over the page (shade, `DialogGroup`): the box (300 characters,
  count in `Mono`) with Send idea, the list (360 px at most, it scrolls), then the privacy line in `OptSub`, Delete my votes
  and Close at the bottom. A row: the votes in 17 px `Numbers` over Vote (`RowBtn`) or Voted (`RowPrimary`), the idea, its
  state in 11 px SemiBold (New `Muted`, Planned `Accent`, Done `Good`, Won't do `Faint`). The open ones (New, Planned) first by
  votes, then Won't do, then the ones done last under DONE (11 px SemiBold `Faint` capitals, as a group's title), so the votes
  read in order. Won't do and Done have no vote and are at 70 %.
- **Settings:** see Four page shapes and the table below.

### Settings, or the page?

- An option that only changes one page lives on that page, on its title's line or in its bar (On login on Accounts,
  Refresh every 30 s on Servers, Sync on Configs).
- An option that changes the app, or more than one page, lives in Settings. When it fits two groups, it goes in the
  group of the thing it changes.
- One option, one place. A command can show in more than one place (Next account in the top bar and under
  Accounts' Add); an option can't. Another page can point to it (Steps of Next account…, under Accounts'
  Add, opens Settings > Quick actions and keys > Next account; the grey line under the modes on Connection names Connection > Page settings > Mobile data).
- A button that only makes sense sometimes shows only then (Show hidden, while some accounts are hidden), in a place kept
  for it when it sits before other buttons, so showing it never moves what was under the mouse.
- A button that shows something switches back with the opposite name (Show hidden, then Hide hidden), never a one-way
  button that disappears.
- A command has one name, the same everywhere it shows (the top bar, the status bar, Connection, Accounts, Settings, the
  notification area menu, the dialogs and the Log): Change IP, Change IP & rejoin, Next account. The name never changes
  with the steps. What a click runs is said next to the name: the line under it in the Quick actions menu ("new IP ›
  log in to atlas › rejoin last server"), its tooltip, and the activity pill while it runs ("Next account · new IP… 1
  of 3"). A step left out is struck through on that line, with why in `Warn` ("new IP off: iPhone"), so a click never
  does more or less than the screen says.
- The account a command logs in to may follow its name in `Accent` (Next account atlas): that is the target, not a step.
- A state that exposes the home IP on purpose (Connection > Page settings > Protection > Use the app with protection off, with protection off) is red
  in the top bar's chip and in Connection's state for as long as it lasts: "Home IP: servers see it".
- A section has something to do in it. Text that only explains goes under the option it explains (the grey line) or in
  its tooltip. The one exception is How it works, on Connection.

### Inside a section

- Most used first; a red button (`Danger`, `DangerLink`) last in its row.
- In Settings, at most 7 things to click or fill in a group; with more, split it.
- A section's name is 1 to 5 words, no brackets, used once in the whole app. It takes another page's name only when it
  holds this page's list of that page's things (Profiles > Accounts, the accounts the look goes to).
- Point with names, not places: `Page > Section`, `Page > Section > Option` or `Page > Option`, as they are on screen.
  Never "above", "below" or "on the right" for another section (the columns move with the window). Outside the app (the
  phone, Steam, CS2, Windows, GitHub) the texts only name these: `About phone`, `Developer options`, `System`,
  `Network & internet`, `Additional settings`, `Connection & sharing`, `Connections`, `Personal Hotspot`, `Security`,
  `Game`, `Apps`, `Installed apps`, `General`. A new one goes here first.
- A part that opens and closes is an `Expander` with a style of its own: a section's title line with the chevron at its
  right (Connection > How it works, Configs > Backups and snapshots), a note's one line (the warning and the tip on
  Regions) or a pill that drops a panel (Regions > Preset). The chevron is 7 px, `Muted`, `Text` under the mouse; no
  circle, no box. Every control type a window uses has a style in `Theme.xaml`: one without it makes WPF load Windows'
  whole theme (the Expander cost about 250 ms at start; `tests/DesempenhoTests.cs`).

### Pages

The test knows a section by its style: `NetSection` and `NetFold` (Connection), `CfgFold` (Configs), `ProfStepTitle`
(Profiles, the whole step), `Group` (Settings; the box of the same name in `Theme.xaml` is only for what has no page of
its own). Frame is the margin of what holds the page's title; List is the page's list, under its search.

| Page | Element | Shape | Frame | List | Sections, left (or only) column | Right column |
|---|---|---|---|---|---|---|
| Connection | `PageNet` | two columns | `24,16,24,18` | | What goes through the phone | Checks, Phone, Previous IPs, How it works |
| Servers | `PageServers` | list | `24,16,24,18` | `ServerList` | | |
| Regions | `PageRegions` | list | `24,16,24,0` | `RegionList` | | |
| Network test | `PageNetworkTest` | two columns | `24,16,24,18` | | | |
| Accounts | `PageAccounts` | list | `24,16,24,0` | `AccountsPanel` | | |
| Configs | `PageConfigs` | list | `24,16,24,18` | `CfgAccountsList` | Backups and snapshots, Snapshots | |
| Crosshairs | `PageCrosshairs` | list | `24,16,24,18` | `XhList` | | |
| Discord | `PageDiscord` | two columns | `24,16,24,18` | | | |
| Achievements | `PageAchievements` | list | `24,16,24,18` | `AchList` | | |
| Idle | `PageIdle` | list | `24,16,24,18` | `IdleList` | | |
| Steam cleanup | `PageCleanup` | list | `24,16,24,18` | `CleanList` | | |
| Automations | `PageAutomations` | list | `24,16,24,18` | `AutoHistory` | | |
| Profiles | `PageProfiles` | steps | `24,16,24,24` | `ProfList` | The look, Accounts, Review and apply | |
| Log | `PageLog` | list | `24,16,24,18` | `LogList` | | |
| Settings | `PageSettings` | options | `24,16,12,16` | | Protection, Mobile data, Change IP, Next account, Hotkeys and sounds, Open with CS2, Player flags, Steam, CS2, Privacy, Pages, More pages, Appearance, General, Notifications, Updates, Data updates, Maintenance, Backup and restore, Remove Pickroute, About, What's new, View, Weekly drops | |

### Settings, option by option

Every named option in Settings (a switch, a box, a list to pick from) is in this table, in its group. The lists (flags,
programs) and the buttons are not named here. From 2 flags, Player flags has a bar over the list (`FlagSearchRow`), always
the same two lines: from 12 flags the search alone on the first (`FlagSearch`, a `FieldBox` the whole width); then the order
and the filter (two `FieldCombo` up to 128 wide, narrower before anything wraps; the filter is All labels, Followed only,
Name only (no Steam profile), then each label), and on the right the count in `OptSub` (numbers in the app's language: "20,003 flags") and More (a 28 px
`Pill` with the icon, its menu: Select several, Select all shown, Change label…, Export…, Import…). Select
several puts a `Check` on the left of each row and a `SetRow` bar over the list: how many are ticked, and Remove (`Danger`,
the only button, so the group keeps to 7 controls). A row's second line is short, "Steam profile · Added 6 Dec" or "Name
only · Added 6 Dec" (and "· Seen …"); the SteamID is in the tooltip and Copy SteamID64. A row's note is a third line in
`OptSub` with `Faint`; its tooltip has every line in full and its right-click menu the copy and profile actions. The list
(`FlagList`) makes only the rows on the screen, so its `MaxHeight` is always a number: it follows the panel (the visible
height less the group's title, line and bar, 12 px over and 8 under, at least 200), so with Player flags at the top of the
panel the list fills the rest; few flags show whole, more scroll inside it and the wheel goes on to the panel at its ends
(`Look.WheelOut`). Words: a flag is the mark on a player, its label the word (Staff, Cheater, your own); the dialogs' field
says Label. A new flag takes the colour of the newest flag with its label (a new label: red, or the dialog's pick); flags
you have keep theirs. Servers has the way in: Player flags (N) beside Page settings in its title, `PageSettingsLink` with the
player's flag (F8B0) in place of the gear, which opens the same panel scrolled to Player flags (Protection stays first).

| Group | Options |
|---|---|
| Protection | `LockCs2Box`, `UseOffBox`, `ProtectOnStartBox`, `CleanupBox` |
| Mobile data | `SteamEgressBox`, `KeepOffBox`, `AutoModeBox`, `DataWarnBox`, `DataResetBox` |
| Change IP | `MethodCombo`, `OffSecondsBox`, `AttemptsBox`, `New16Box`, `GoodLinkBox` |
| Next account | `SwIpBox`, `SwAccountBox`, `SwRejoinBox`, `SwOpenWithBox` |
| Hotkeys and sounds | `HotkeySwitchBox`, `HotkeyRejoinBox`, `SoundsBox` |
| Open with CS2 | |
| Player flags | `FlagSearch`, `FlagSortBox`, `FlagLabelFilter`, `AutoJoinBox` |
| Steam | `ApiKeyPwd`, `ApiKeyBox` |
| CS2 | `LaunchOptsBox`, `LaunchOptsNewBox`, `GameStateBox` |
| Privacy | `OptStreamer`, `AutoStreamerBox`, `StatsBox`, `StatsPreviewText`, `ContactsText` |
| Pages | `PartPhoneBox`, `PartAccountsBox`, `PartCleanupBox`, `PartConfigsBox`, `PartProfilesBox`, `PartSteamGamesBox`, `PartAchievementsBox` |
| More pages | `PartCrosshairsBox`, `PartDiscordBox`, `ModulesWhatsNewBtn` |
| Appearance | `SideModeBox`, `PinnedEditBtn` |
| General | `LanguageBox`, `StartWithWindowsBox`, `CloseToTrayBox` |
| Notifications | `WindowsNoticesBox`, `NoticeKeepBox` |
| Updates | `CheckUpdatesBox`, `AutoUpdateRadio`, `AskUpdateRadio`, `CountUpdatesBox`, `TestVersionsBox`, `CheckNowBtn`, `ProjectNewsBox` |
| Data updates | `DataUpdatesBox`, `DataCheckNowBtn`, `DataResetBtn` |
| Maintenance | |
| Backup and restore | `AutoBackupBox` |
| Remove Pickroute | |
| About | |
| What's new | |
| View | `AccViewBox` |
| Weekly drops | `DropsShownBox`, `DropRemindersBox` |

To move or add an option: change it here and in `MainWindow.xaml` in the same step, and the texts that point to it
(the test lists them).
**Three levels.** Settings shows the app's own settings, one section at a time (`SettingsSections`): General (with Notifications: Windows notifications, on, and Keep notifications for, 7, 14 or 30 days; problems and protection always come as a Windows notification), Appearance,
Quick actions and keys (Next account and Hotkeys and sounds), Steam and CS2 (Steam, CS2 and Open with CS2), Privacy, Updates,
Maintenance (with Backup and restore: Settings backup with Back up settings… and Restore from backup…, the last backup
under them with Show in folder, Back up automatically (on for a new install, off after an update; once a week into SRT_Dados\backups, the last 5 kept, its line says the last one), and Undo last restore while a recovery copy is there; then Remove Pickroute, red, last) and About (with What's new under it); it opens at the section last open, also after a restart
(`Settings.SettingsSection`). Under them, PAGE AND MODULE SETTINGS lists Connection, Servers, Accounts and Modules (the Pages
group); the three that open on their page carry an 11 px `Faint` open-elsewhere mark (E8A7) on the right, and their line of what
is there wraps onto a second line when it doesn't fit (it was cut with an ellipsis, and in English already lost "Change IP"; Polish and Russian are longer). A page's own groups (`PageSettingsGroups`: Connection has Protection, Mobile data and Change IP;
Servers has Player flags; Accounts has View and Weekly drops) are written in Settings' XAML but move at start to `PagePanel`, a 420 px panel
on the right of the page (`Surface`, 1 px `LineStrong` on its left), opened by the page's Page settings: title "{page} settings"
in Display 18, one line in `Muted`, the groups, then ALSO FOR THIS PAGE, IN SETTINGS with `LinkBtn` links to the app sections
that touch the page (`PageSettingsAlso`). Behind it the page dims (`#80000000`, `PagePanelShade`). X, Esc, a click on the dimmed page or another page closes it. Each setting lives in one place; Find a setting and
Ctrl+K find both levels and open the setting where it lives. A section keeps 7 things to click at most, like every group.

### First run, notes and drawn phone screens

- **Texts.** Every new visible text lives in `src/Texts.cs`, and the XAML reads it with
  `{x:Static local:Texts.Name}`, so the app can be translated in one place. `tests/OrganizacaoTests.cs` reads them the same way.
- **The tour** (`TourPane`, `src/Views/MainWindow.Tour.cs`): the window under a `#B0000000` shade (the same as the dialogs),
  40 px from the top like them, so the top bar and the window buttons (minimize, maximize, close) stay in sight and clickable,
  with a hole 6 px larger than the real control it points at, a 1 px `Accent` ring round the hole, and a `DialogGroup` box
  360 px wide, 14 px from the control (right, else below, else above, else left) and at least 12 px inside the window.
  4 to 6 stops; the buttons are Skip tour, Back and Next, the last stop's are Later and Open Phone setup. Nothing in it
  is clickable but its box. The box stays 360 px in every language: "2 of 5" sits in its title (`Faint`, Cascadia Mono), and
  the buttons go to a second line when a language doesn't fit them (ru, es and pt-BR cut them otherwise).
- **How Pickroute works** (`SafePane`, the first start's answer to "is it safe?"; About keeps the question, `src/Views/MainWindow.Safe.cs`): on a new install only, once, just before the doors and
  under the same `#B0000000` shade (Continue or Esc closes it and the doors open in its place). A `DialogGroup` box 560 px wide:
  the title, one line in `Sub`, then three rows 14 px apart, each a 32 px square tile (`Surface2`, 1 px `LineStrong`) with a
  15 px icon in `Accent` (shield, undo, fingerprint), 12 px to its right the title SemiBold and its line in 12 px `Sub`.
  The third row is About's Check this file (the same check and tip, one plain line instead of About's technical one), a grey `Btn` on the right and the answer under the line (the SHA-256 in its tip), then, when there was a release to compare with, Compare on GitHub in `LinkBtn` in `Accent` with the open-outside icon.
  At the bottom, Privacy and security in `LinkBtn` in `Accent` with the 10 px open-outside icon on the left and Continue, the box's one `Primary`, on the right.
- **The first start's two doors** (`StartPane`, `src/Views/MainWindow.Start.cs`): where the tour opened by itself,
  a `DialogGroup` box 640 px wide over the same `#B0000000` shade, titled with the question. Two equal tiles in the `Door` style
  (`Surface2`, 1 px `LineStrong`, `Accent` border under the mouse or the keyboard, square), 12 px apart: a 112 px drawing of
  the page the door opens, made of the app's own parts (the Regions rows with real check boxes and green or red pings; the
  phone as Phone setup draws it with the home IP and the carrier's IP), the title 16 px SemiBold, one line in
  `Sub`, and the action in `Accent` with a chevron at the bottom. Show me around and Later on the right under them. One door
  = one page. On the left of that row, Choose what shows in `LinkBtn`
  with a 10 px chevron (down closed, up open) opens, between the doors and the row, a 1 px `Line` and 12 px under it one line
  in 12 px `Sub` and the pages' ticks in one wrapping row (`Check`, 20 px apart): Regions ticked and greyed (always on),
  Connection and Servers, Accounts, Configs, Profiles, ticked as the parts are. Closed at every start. The door still decides
  the phone (Pick my regions off, Play through my phone on) unless its tick was changed by hand; the ticks decide the rest
  (`DoorParts`). Nothing else is asked there.
- **Pages that are off** (`MainWindow.Parts.cs`): a part turned off in Settings > Modules (or by Pick my regions)
  leaves the sidebar, and the rows under it move up; Regions, Log and Settings never leave. A page on screen that goes off
  goes to Regions. With the phone off the top bar has no state chip and the status line under the page goes (all of it is
  the phone's); Quick actions keep only Next account (its line has only the account step), and only with Accounts on.
- **The page the window opens on:** Connection, but Regions while no phone was ever checked on this PC (unless the phone door
  was picked). Until then Connection's first button is "Phone setup" in grey, and Phone setup (on the title's line of
  Connection > Phone) is the page's filled button; the notification area menu says "Phone setup" on that line too.
  The same with the phone lost and protection on: Change IP greyed out, Phone setup filled.
- **The page never changes by itself**: the page the window opens on is picked before the window is on screen
  (`PickStartPage`, in the constructor), and after that only a click changes it. Later on the doors closes them and leaves
  the page as it is.
- **Phone setup's first screen** (`SetupChoose`, `ShowChooser`): with no way picked yet the panel is titled "Connect your phone",
  one line in `Sub`, then three `Card`s (`Surface2`, 1 px `Line`, padding 14,12, 8 px apart), each with its title 14 px SemiBold,
  its line in 12 px `Sub` and its button on the right. Automatic control is first: its border is `Accent`, its tags are
  Recommended (11 px SemiBold `Accent`) and Android only (`Tag`), and its button is the panel's one `Primary`; USB tethering and
  Wi-Fi hotspot have grey `Btn`s. With an iPhone on the cable the `Accent` border, Recommended and `Primary` move to USB tethering.
  The hotspot is never greyed out because the PC has one Wi-Fi: a 12 px `Warn` line under its text says the home internet may drop
  (greyed out only on a PC with no Wi-Fi at all, the line then `Faint`). The small print under the cards is `OptSub`. Close setup
  stays alone, grey. After a way is picked the steps' summary has Choose another way on its right (`LinkBtn`, 12 px).
- **Continue without automatic control** (the automatic way's ADB steps): a 12 px `LinkBtn` under the step's text, never a second
  filled button in the row.
- **Automatic control offered after the phone works by hand** (`SetupOffer`): the offer look (`Surface2`, 2 px `Accent` left border,
  rounded 6 on the right), the question SemiBold and one line in 12 px `Sub`, No thanks in `LinkBtn` and Set up automatic control as
  a grey `Btn` (the panel's `Primary` stays Done or Turn on protection). At most 3 times, never after No thanks, never to an iPhone.
- **A second way in a Phone setup row** (Use the hotspot on the cable row) is a grey `Btn`; the row's main action stays `Primary`.
- **Phone setup's step to do** is `Warn`: the `StatusMark` diamond, a `WarnSoft` band and a 2 px `Warn` edge on its left (the band
  alone was 1.2:1). `Bad` (square, `BadSoft` band, `Bad` edge) only for a step that failed (`PhoneSetup.IsFailure`: the phone tool
  failed, a driver error, the phone not answering). Done is `Good`, waiting `Faint`. The mark sits 8 px in, the 150 px title
  column wraps 12 px short of the text. The words never say a colour ("Do the highlighted step").
- **How Phone setup ends** (`SetupEnd`): one `Primary` button at most, on the right. A step still to do: Close
  alone, grey (`Btn`). Nothing left to do with protection off: Close grey and Turn on protection `Primary` (`SetupTurnOnBtn`),
  the step that comes next. Nothing left to do with protection on, or in No phone mode: Done alone, `Primary`.
- **Did Pickroute work on this phone?** (`SetupAsk` above Phone setup's foot, `NetAsk` under Connection > Phone): a line, never a
  dialog. A hairline (`Line`) on top, 10 px under it the question in SemiBold with Yes and No as grey `Btn`s (26 px high) and
  Not now as a quieter `LinkBtn` (12 px, `Faint`: it defers, it is not a third answer) on the right, then what goes in 12 px `Faint`. No `Primary`: it must not compete with the panel's one
  filled button. After an answer the line says "Thanks, sent." in `Muted` for 2.5 s, then goes.
- **A row of Phone setup never says done for something the PC can't see**: a hotspot that is picked with the PC
  off it is the red step (Connection, with Wi-Fi list), so the summary can't say "ready" and Turn on protection isn't offered.
- **A note on a page**: a warning or a tip is one line with its sign and a chevron that opens the rest under
  it (Regions' warning and tip, `FoldLine`; it opens by itself when the rule failed). The tip about CS2's max ping turns into a
  warning when the max ping CS2 has now is outside the range: its sign and its line go `Warn`, and it opens once. Opened, it
  has the advice (12 px `Muted`), then why a nearby blocked region can still come up (12 px `Faint`), then, only while CS2's
  max ping is outside the range, Set it to N in CS2 (`Btn`, 10 px to what follows) and after it a 12 px `Muted` note (waiting
  for CS2 to close, or set with a backup) and Undo (`LinkBtn`); with less than 5 ms of room each side or no room between 25 and 350, no button, and
  the note says which region to turn off instead; with pings of another connection, no button and the note says to measure
  again; beside the button, the note says where the pings were measured. The sign is drawn, 16 px: a 1.5 px ring in `Warn` or `Accent` with a 1.75 px stroke and a dot inside (a 10 px "!" of text sat low with its dot on the stem). What the app offers is `Surface2` with
  a 2 px `Accent` left border, rounded 6 on the right (the phone's offer under the Regions list, `RegionsPitch`); a bar that
  asks something now (Servers' follow and slot bars) is `Field`, rounded 8. Buttons on its right.
  One note per page part.
- **Drawn phone screens** (Phone setup's USB debugging, `src/Views/PhoneGuide.cs`): square, 132x150, `Bg` with a 1 px `LineStrong` border and a short `Line` bar for the earpiece. Only the line to tap has words
  (`AccentSoft`, 2 px `Accent` left border, its mark in `Accent`: "tap 7×", a switch that is on, or Allow); the other
  lines are `Surface3` bars, since they differ from model to model. Three screens in a row, the step's text under each.

## Share card

The picture Share result makes (`src/Core/ShareCard.cs` has its words, `src/Views/ShareCardView.cs` draws it): 1200 by 630,
saved and copied at 2x, made to read at Discord's 400 px preview. A connection report, never a boast and never a promise of a
lower ping.

- `Bg` ground, the `TopLine` 4 px on top, 64 px sides.
- `CS2 CONNECTION REPORT` in 17 px SemiBold `Faint` capitals; the headline in 60 px Display SemiBold `Text`, on one line (a
  `Viewbox` shrinks a longer language), 72 px when there are no numbers (the block then sits in the middle). A ban beaten says
  "Old IP blocked." and, in `Good`, "Connected on a new IP.": the only green on the card. The Network test's card says
  "Home vs. mobile data".
- Chips (20 px `Info`, 1 px `LineStrong`, radius 20): "New IP, new range" (or same range) and, only when picked in the
  preview (No region at the start, Region, Region and city), the region and its city; never the city with Hide usernames.
- Home and Phone: the name in 22 px SemiBold `Faint` capitals, the ping in 84 px `Numbers` SemiBold (home `Info`, the phone
  `Text`, never green or red), the phone's difference beside it in 22 px `Muted` ("+34 ms against home"), and jitter, loss and
  bufferbloat in 24 px `Muted` under each (the row shrinks in a `Viewbox` rather than cut a longer language).
- The honest line in 20 px `Muted`, always there: mobile data usually has a higher ping than home.
- The footer under a `Line`, 118 px: the window's logo at 52 px, "Pickroute" 28 px Display with the site in 22 px `Accent`, what
  the app is in 18 px `Faint`; on the right "No IPs or names on this card" in 18 px `Faint`, with the date only on the Network
  test's card and never with Hide usernames. The PNG has no text, time or Exif blocks.

Never on it: an IP, the carrier, a network's name, an account, a server or a path. `tests/CartaoPartilharTests.cs` checks the
words, the picture's text and that making it touches nothing on the network. `dotnet run --project tests -- --cartao <folder>`
draws the cases as PNG to look at.

## Motion and sounds

Motion in the app lives in `src/Views/Motion.cs` and nowhere else (`tests/MovimentoSonsTests.cs` checks it). Things come in
with a cubic ease-out and go with an ease-in; nothing waits for an animation, it is there and clickable at once:

| What | Time | How |
|---|---|---|
| A toast | 180 ms in, 140 ms out | fades in rising 8 px; two at most on screen, the newest at the bottom and the one before 8 px above it; the same words again only count up (×2: the box makes room for the count in 120 ms, eased out, and from then on keeps the room of "×99", so ×3 and on never move the words; the ×2 itself stays unseen while the box grows, never cut in half, and fades in over 80 ms once its room is whole; a toast without a count is as before); an OK or a note stays 3 s or more, a warning 6 s or more, an error until its X or until it is solved; an OK never pushes out a protection warning |
| Toasts moving | 120 ms | the one on screen slides up when a new one comes under it, and down when the one under it goes (also when the one under it was still fading in: the one above comes down from where it is and as it is, never fading in under its own copy); a third one pushes the oldest out: a picture of it fades out in 120 ms where it was, under the one sliding up (never the same toast twice) |
| A dialog | 120 ms shade, 160 ms box, 120 ms out | the shade fades in, the box fades in rising 6 px; a question that replaces another is just there. It closes at once (the click and anything that asks whether a dialog is open don't wait) and a picture of it, which takes no clicks, fades out in 120 ms; a new dialog takes that picture away at once |
| The notice center's list | 100 ms out | opens at once; however it closes (a click outside, Esc, a row, another page) a picture of it fades out in 100 ms where it was |
| Configs, the first time | 100 ms | what is under the title waits for the accounts to be read and then fades in from 0, so the list never shows empty first; a read that takes over 250 ms says "Loading configs…" under the title meanwhile (12 px, `Faint`, fades in over 100 ms, gone at once when the page comes in) |
| A page | 100 ms | fades up from 0.75 (never looks disabled), no movement (it happens on every click of the sidebar) |
| The new IP on Connection | 180 ms in, 2 s green | fades in rising 4 px, holds `Good` for 1.4 s, then eases back to `Text` over 0.6 s |
| Find a setting | 1.2 s | two eased pulses, never under 0.4 |
| The activity pill | 0.9 s a turn | the only thing that turns while it runs |

With Windows' Animation effects off (in Windows' own Accessibility settings, under Visual effects, and in most remote sessions) nothing moves:
every time is 0 (a toast's ×2 is there with its box, the pictures that fade out are not made), the arrows of the activity pill stand still and Find a setting doesn't pulse. Hover colours change at once,
like Windows' own controls. The bell itself has no animation.

The sounds are made by `tools/tones.mjs` (no recordings from anyone else; `tools/tones.test.mjs` checks the files are its
output): a soft mallet, every note in A major, mono 16-bit 44.1 kHz, at most 0.7 s. Up means done (Done, a fifth up), down
means it didn't (Failed, a fifth down, duller), Start is one short tick, Busy one low knock, Ask the same note twice, Notice
three notes up (the player you follow is on a server, a slot opened) and Alert down twice, the loudest (protection dropped
while CS2 is open, a kick, the phone's IP the same as home). Settings > Hotkeys and sounds turns them off; Notice and Alert
then use Windows' own sounds, as before.

### Every click answers

`src/Views/MainWindow.Respond.cs` holds the family; `tests/RespostaCliquesTests.cs` checks it. One rule per kind of click, nothing new
for each page:

| The click | What answers | Where |
|---|---|---|
| Starts work that takes more than half a second | The button says what it does ("Turning off…", "Loading…", "Opening Steam…") in its own colours at 0.8 opacity (greyed would read as "can't be used"), takes no click or key, then is itself again. The sidebar's Update, which can work for minutes, is a quiet button meanwhile: `Muted` on `BtnFill` with a `LineStrong` edge, at full opacity | `Busy`, `Working`, `HoldUpdateButton` |
| Changes something you can't see (a box saved when you leave it, rules in place, a preset applied, a copy) | On a button, a pill over it: `Surface3`, the button's size at least and its radius (14 at most), 12 px SemiBold, `Good` with "✓ Saved", "✓ Applied", "✓ Copied", so the button itself seems to say it and nothing beside it is covered. Under a box, a line of text from its left edge, no background, like a form's own message, so the value stays in sight: `Good` "✓ Saved", or `Warn` and no tick when it refused ("Set to 60 (max 60)", "Numbers only", "Keep one day at least"). 180 ms in rising 2 px, 1.4 s (a refusal 3.5 s, it has to be read), 140 ms out (Motion). Screen readers hear it (the control's status, a live region) | `Mark`, `Copy` |
| From a menu line, the tray, a hotkey, or with more to say than one word | A toast, as before | `Toast` |
| Opens another program (browser, Explorer) | Windows' "starting" cursor for 2.5 s | `Starting` |
| Closing with network work left | The busy cursor on the window, the X greyed, what it does in a toast | `ClosingShows` |
| Refused from a hotkey or the tray (heard in game) | The Failed sound | `RefusalHeard` |

No sound for a click in the app: sounds stay for commands, the alert and the notice. An error no handler caught says
"That didn't work: … The Log has the details." in a toast.

## Captures

`node tools/shots.mjs` takes every capture of the app in one run, from the demo of the dev build (needs the capture build, not in this repository;
the Debug build has no UAC prompt). The window is 1240x800:

- `docs/screenshots/<page>.png` at **2x** (2480x1600, `--scale 2`): the site (the Pages workflow copies them to `img/`
  with a WebP each; the pages show them at 1240x800, so they are sharp on 2x screens; the 3D monitor shows `connection`);
- `docs/assets/shots/`: the framed copies for `README.md` and `docs/FEATURES.md` (`tools/readme-shots.py`, also at 2x). The
  six `crop-*` panels of the README's Features carry a 30 px bar on top, like the app's title bar: the 2 px top line and
  the feature's name in `Text` on `BgColor` (Segoe UI Semibold 13 px). The two of a pair (Protection | Change IP,
  Regions | Configs) keep the same shape; Servers and Accounts are wide strips;
- `docs/assets/src/social-preview-status.png` and `docs/assets/social-preview.png`: the README/og card, rendered with
  Chrome (upload it by hand on GitHub: the repository's Settings, General, Social preview);
- `worker/stats/dashboard/ui/<page>.png` at 1x: the dashboard's click map (1x so the Worker bundle stays small), packed by
  `tools/dashboard-assets.mjs`. The button boxes of each page go to a local folder outside git, and the script lists the
  buttons of `ui-map.js` that moved: fix those by hand;
- `docs/assets/shots.json`: the manifest. The app version, a fingerprint of every `src/*.xaml` and `src/Views/*.xaml`, and
  each file's size and SHA-256.

The 3D posters and stills of the site (`site/img/poster-*.webp`, `world-tower.webp`, `world-plug.webp`) show the
Connection capture on the monitor. `node tools/site-renders.mjs` renders them from the live scene: it serves `site/` as
the Pages workflow builds it (on a free port, with a lab page that has only the scene for the stills), shoots them with
Playwright's Chromium on the GPU, makes the WebP with ffmpeg and then runs `node tools/shots.mjs --renders`, which records
which `connection.png` they show. It needs Playwright with its Chromium (`npm i playwright@1.64.1 && npx playwright@1.64.1 install
chromium` in any folder, `PLAYWRIGHT=<that folder>` when it is not the repo or the global npm) and ffmpeg. `--all` also
renders the stills without the monitor (mast, racks, iPhone, Android), `--out <folder>` is a trial and `--serve` only
serves the site and the lab to look at.

`node tools/shots.mjs --out <folder>` is a trial run that changes nothing in the repo.

## The site on a phone

Under 760 px, and on a phone held on its side (up to 999 px wide and 540 px tall), the home has its own parts: the menu
button with every section, the app as six tabs with a close-up of each page and More details (`assets/js/mobile-tour.js`,
`assets/mobile-tour.css`), Android | iPhone as a switch of two equal halves, and each guide opens with its contents.
The story stays in scroll with its 3D and effects. Under 760 px Is it safe?, And the rest, the
two reasons of Phone or VPN and Setup's four steps are shelves that swipe sideways, cards 82 % wide and top-aligned so the
top of the next one peeks, with a dot per card right under them; the two pictures of Phone or VPN sit side by side; the VPN
table reads one row at a time, Pickroute's answer first and the VPN's under it (both always shown, no switch); the guides
stay a list; the footer's three lists open in place under their heading and its name is centred; and "Send the link to my
PC" waits at the bottom, in thumb reach, from the app to the guides (never over the story's cards; the header's Send to PC
steps aside meanwhile). No new text: the bar copies the cover's button (`assets/js/home.js`, `assets/js/footer-fold.js`).
The 3D stills (`.still`) no longer carry the three-colour line: it is not the app's window.
A test on a real Android phone turned the first version down (cards of different heights, text squeezed into small
boxes, things cut, the spacing of the 01s, the borders, the guides). So, under 760 px:

- **One card for every shelf:** 16 px corners, a 1 px `--line` border, 20 px inside, `--t-surface`. The cards of a shelf
  are all as tall as the tallest (`align-items: stretch`), and their parts sit on the same lines (Is it safe?: the reading
  4.4rem, then its picture 6.75rem, then the words; And the rest: the demo on a 7rem band over a hairline; the VPN
  reasons: both drawings 8.5rem tall, the source at the card's foot). A shelf has 28 px of room on its right and a card is as wide as
  the rest, so the next one shows 16 px of its edge and none of its words; the last snaps to the same place as the first. The dots sit
  16 px under the cards.
- **Setup's steps:** the number on its own line (2.5rem mono, `--t-accent`) and the words under it, never beside it.
- **Pictures of the world** (`.still`): 16 px corners (12 for the two side by side), one hairline, the caption under the
  picture in the text face (.875rem, `--ink3`; .8125rem under the pair), never in a box or in mono.
- **The VPN table** has a key on top (Pickroute with an accent dot, VPN or proxy with a grey one), then each row's topic and
  its two answers, each with its dot.
- **The app tour's close-up** shows only the marked part of the real window with 4 px of its own ground (`clip-path`),
  scaled to fit its box (`--s`, up to 2x, the screenshot's own pixels) and centred on `--t-bg`, so nothing next to the mark
  shows cut; its frame is 16 px, no three-colour line. The six pages are pills like Android | iPhone (the open one
  `--t-accent` with dark text). The marks (`.marks .mk` in `index.html`, the same for the PC's window) are on the Dial
  captures (the content starts at 15.5 % of the width; the sidebar is 0 to 13.6 %), and the two patches put the story's
  IP over the big IP and over the top bar's pill.
- **The language notice** on a phone (up to 560 px) is a 16 px card at the bottom: the line on its own row with the close
  button, "Ver em português" across under it (48 px); it rises above the Send bar when that is on.
- **The cover:** "It's a Windows app: open this page on your PC." on its own line, then the address in a small mono chip
  and Download the .exe anyway.
- **The header** on a touch screen is the ground itself, without the blur (it redid an 18 px blur of the moving 3D on every
  frame, and text showed through it). Send to PC sits left of the menu, so the menu keeps its place when the button steps
  aside, and it steps aside too while the close's own Send to PC is on screen.
- **The footer's languages** are two columns.
- **The guides** show their own picture of the 3D band (`site/img/gp-<slug>.webp`, `node tools/guide-posters.mjs`) until
  the live scene fades in over it; a section's number sits with a 20 px accent line on one row over its heading (.8125rem
  mono, `--ink3`); the header is as tall as the home's; one rule between the questions and the related guides; and their
  crop of the app has 16 px corners, no three-colour line, its caption in the text face. The band always sits on its room
  in the page (`.groom`): from the first paint, while the 3D still loads, and when "On this page" opens and moves the room
  down (CSS anchors in `guide-reading.css`, and the guides' script follows the hero's height where a browser
  cannot anchor).
- **The 3D on a touch screen faster than 60 Hz** draws every frame while it keeps up; once most frames come
  late it draws 60 even frames a second (120 Hz: every other frame), never an uneven 70 to 90. The picture is the same.
- **The patches and rings on the app's window** follow the Connection capture: the 3D monitor's two IP patches
  (`world.js`), the home window's `.p-ip`/`.p-bar` and the six `.ring`s. When the GUI moves the content, all of them move
  with it (`tools/site-3d-revisao.test.mjs` finds the IP in `docs/screenshots/connection.png`).
- **One row for every list of links** (the home's guides, its FAQ's more answers, a guide's related guides and
  the 404's guides were three kinds of line): a hairline under each, 16 px above and below, the title in the display face at
  18 px (`--ink`), a short `--ink3` line under it in the text face (.875rem) when there is one, a .5rem chevron at the end. No
  01 to 14 or 01 to 05 in mono before the rows (the guides had none). The FAQ's questions keep their + on the same lines.
- **The guides in four groups**: Server picker, Community servers over
  mobile data, Accounts and configs, The app, in that order on the home, in the footer, in README.md, in `llms.txt` and in
  each guide's related guides (`GROUPS` in `tools/site-pages.mjs` puts the rows in order; `tools/site-comparacao.test.mjs`
  checks all five). On the home a group is a label (16 px, the text face, `--ink`) after the 20 px `--t-accent` line that the
  guides' section headings use on a phone, then its rows; the rows keep one numbering, 01 to 17, across the groups (hidden on a
  phone, as before). In the footer the Guides column is twice as wide and holds the groups two by two, each name in 13 px
  `--ink2` over its links; a name on two lines (Russian) keeps the links of both columns level (subgrid). On a phone the
  groups are one under the other, the links two to a row, inside the Guides list that opens in place.
- **The comparison's drawing** (`/cs2-server-picker-comparison/`): HTML and CSS, never a picture, so it is translated and
  read with the text. Two panels (`--t-surface`, 1 px `--line`, 12 px corners; 16 on a phone), each with the same three games
  in 6 px boxes on `--bg`, 1 px `--line2` lines and the rule as a box in `--t-surface2`; Pickroute's rule has the flat
  `--t-accent` outline. What a game gets is a mark and a word: a red cross (`--t-bad`) for blocked, the green square of
  the app's StatusMark (`--t-good`) for reached, so it reads without its colour. On the right of each panel is where the
  lines were going: one box for Valve's relay in the region
  turned off, in `--t-surface2` like the rule, over the three rows. Every line runs from the game through the rule to its mark;
  a blocked line stops at its cross, short of the relay, and a line that gets through goes on to the relay and ends on it with
  a small chevron. On a phone (480 px and under) the relay is a narrow strip with its words read upwards, so the lines keep
  their length. No gradient, no glow, no shadow. It reads at 360 px in Russian. Its table is
  the only one that takes the column's whole width (up to 58rem); the words around it keep their 42rem.
- **The same menu in every header** (`assets/site-menu.css`, `assets/js/site-navigation.js`): the home's lists its own
  parts; a guide's and the 404's list the home's eight (Overview, How it works, The app, Is it safe?, Phone or VPN, Setup,
  Guides, FAQ) under "Pickroute"; tools/site-i18n.mjs adds the five languages under them. The panel has 16 px corners.
- **The 404:** Go to Pickroute and Send to PC one under the other, full width, 48 px; the guides in a 16 px card
  with 20 px inside; no Send to PC in its header (the page's own button is on the first screen).
- **The page's address** (`code.url`, to type on the PC) breaks only after a slash: each part is a `.nw` span.
- **Mono** stays for addresses, code, numbers, the readouts' labels and the app's own words; sentences after the story
  (Android's Mobile data off and on, a guide's note under its IP) are in the text face.
- **One name for the button that sends the page to the PC**: "Send to PC" in the header, on the cover, in the
  bar at the bottom, on the close, on the 404 and in the guides (it was Send to PC, Send the link to my PC and Send to my PC),
  with the line "It's a Windows app: open this page on your PC." under the cover's. The old name, CS2 IP Changer, is shown
  nowhere on the site; it stays for machines in the JSON-LD `alternateName` and `llms.txt`.
- **Other languages:** nothing is cut or shortened for them; a long word may run past a heading's measure (the close's
  11ch), never past the screen (`overflow-wrap: normal` there). Checked at 360 px in the five languages by
  `tools/site-direcao-d.test.mjs`.
Rules, checked by `node --test tools/site-touch.test.mjs` with taps and flicks:

- every `:hover` style sits in `@media (hover:hover)`, so a phone, which keeps `:hover` on what was tapped, leaves nothing
  lit; a `:focus-visible` that shared the rule stays outside it;
- `html` has `scroll-padding-top: calc(var(--top-h) + 1rem)`, so a heading's `scroll-margin-top` never adds the header
  again;
- every target is at least 44 px; a label never breaks inside a word;
- by touch the page has no scroll snap: it stays where the finger leaves it. When the beats' cards
  snapped (`proximity`, `snap-stop: always`), a swipe shorter than half a screen was undone (they are a screen apart)
  and the page was pulled back up to 235 px;
- a trip started by a tap (a link of the menu, a step of the chip) never holds the finger: Lenis locks it only when the
  main pointer is a mouse (`pointer: coarse` has no `lock`), so a finger that drags stops it;
- held upright on a phone each step of "How it works" is `78svh` (the home's own style; no other stylesheet gives
  `#how .beat` a height), and a step's card is readable or gone: `home.js` sets its opacity to 0 once its bottom has
  risen above 42 % of the screen under the header, with a 0.18 s fade (none with reduced motion). It is never half faded
  over the scene;
- a step picked on the rail or the chip rests on that step's shot (`A[i].s` in `home.js`), not where its anchor would go;
- the close-up of the app tour (`.tour-crop`, `clamp(132px, 19svh, 168px)` tall; 130 px on a phone on its side) shows
  only its mark with 4 px round it, clipped and scaled to fit (a 1:1 window with faded edges
  still showed words cut in half). Every mark stays whole, 8 px clear of the box's edges.

## The site in other languages

English is the site (x-default). `site/pt-br/`, `site/es/`, `site/ru/`, `site/tr/`, `site/de/` and `site/pl/` (Brazilian Portuguese,
Spanish for Latin America, Russian, Turkish, German, Polish; chosen from where the real users came from) are made by `node tools/site-i18n.mjs` from the
English pages and `tools/i18n/<lang>.json`; never edit them by hand. `node tools/site-pages.mjs` runs it after the guides.
Same design, same `assets/`, same 3D script; only the words change.

- A text is looked up by its English words. Change the English, and that text has no translation until
  `tools/i18n/<lang>.json` has one: `node tools/site-i18n.mjs --todo <folder>` lists what is missing,
  `--merge <folder>` takes the answers in, `--check` (and `node --test tools/site-i18n.test.mjs`) fails until then.
- Inline tags in a text are placeholders (`<a1>…</a1>`, `<code2/>`): a translation keeps every one. Version, size, dates
  and the VirusTotal count are `{version}`, `{size}`, `{date}`, `{vt}`, filled at build time in the language's format.
- A text a page's script shows is marked `/*t*/'…'` in the page; the shared scripts call `T('…')` and read
  `window.__i18n`, and reach the site's files through `window.__root` (`../` in a language folder).
- What stays English: the app's name and everything the app shows (pages, buttons, options). The app itself is in English,
  Brazilian Portuguese, Spanish, Russian and Turkish (see Languages below), but the site quotes its English names in every language;
  code and commands; the 3D scene's own words; the addresses (the same slugs in every language). Windows, Android and
  iPhone menus keep their English name, with the phone's own name in that language in brackets the first time.
  German and Polish came after the app spoke them, so they name the app's pages, buttons and switches as the app shows them
  in that language (`src/Lang/de.json`, `src/Lang/pl.json`), and Windows, Android and iPhone menus by their own German or
  Polish names; CS2's and Steam's menus and commands stay English there too.
- The picker: a globe and the language's code in the header, before the GitHub button, as quiet as the nav links; on a
  phone (the same breakpoint as the phone layout) it moves into the menu; the names, each in its own language, sit
  in the footer's last line. No redirect by IP or by browser: an English page offers the browser's language once, in a
  pill at the bottom that can be closed, and a picked or closed choice is remembered (`cs2-lang`).
- The 404: GitHub Pages serves the English one everywhere, so under a language folder it opens that language's 404 and
  puts the address that was asked for back in the address bar.

## Checks

- `CI=true dotnet run --project tests` (`tests/DesignSyncTests.cs`): fails if a file's tokens are behind `Theme.xaml`, a
  shared name stops pointing at its token, a page types an app color by hand (or a near copy of the accent or the top
  line), the Worker serves an old CSS, map or capture; and if the captures are of another version or another XAML, a
  capture changed outside the script, one the site or the README shows is missing from the manifest, or the 3D posters
  show an older Connection.
- `node --test worker/stats/test/worker.test.mjs`: the same color checks for the site and the `/data` dashboard.
- `node tools/design-tokens.mjs --check` only checks the colors.
- `tests/OrganizacaoTests.cs`: fails when the app leaves [App layout](#app-layout) (a section's place, a Settings option's
  group, a name, a section drawn as a box, a red button, a page's frame, title or list, a route colour off the live
  route, a text that points to a place that is not there).

## When

Any visual change to the app (a color, a text, a layout, anything in a `.xaml`) goes out in the same step as:

1. this file, if a token, a font, a size or a rule changed, and the App layout tables if a section, a frame or a Settings option moved;
2. `node tools/design-tokens.mjs` (if `Theme.xaml` changed);
3. `node tools/shots.mjs`, a look at the new captures, `ui-map.js` if it lists moved buttons, and `node tools/site-renders.mjs` (the 3D renders) if
   Connection changed;
4. the tests: `CI=true dotnet run --project tests` and `node --test worker/stats/test/*.test.mjs` (Node 24 on Windows
   refuses the folder alone); for the site also `node --test tools/site.test.mjs tools/site-touch.test.mjs
   tools/site-loading.test.mjs tools/world-3d.test.mjs`.

At every release the version changes, so the captures (the sidebar shows it) are taken again before the release commit.

### Languages

- The app is in English (the source and the fallback), pt-BR, es (neutral, Latin America), ru and tr. The language follows Windows the
  first time; Settings > General > Language changes it (it applies the next time the app opens).
- One mechanism, `src/Loc.cs`: the English text is the key, `src/Lang/<code>.json` hold the translations, and a text with no entry
  shows in English. XAML needs no marker: `Loc.Apply` swaps the text of each window once, when it opens. Texts the code builds go
  through `Loc.T("text")` and `Loc.F("text {0}", value)`. The Log, the telemetry and internal names stay in English
  (`Loc.En` gives the English back).
- Spanish and Russian run about 40% longer (Turkish about 20%, with long words that cannot break; Polish and German also have
  long words that cannot break): size a box for the longest language, never for English. `SRT_PSEUDO=1` stretches every
  text 40% to check the layout.
- Menu names of Windows and Android that a text quotes are the ones the user sees on screen in that language.
- Dates the app shows go through `Fmt.When` ("6 Nov 16:40", "6 нояб. 16:40"): the month in the app's language (`Loc.Culture`), never
  the culture of Windows and never English in another language. A text on one line that can run out of room (a list of
  names, a status line) ends in "..." (`TextTrimming`) inside a panel that gives it a width (`DockPanel`, `Grid`), never a horizontal
  `StackPanel`, and with `local:Look.TrimTip` its whole text is its tooltip while it is cut. A label of two or three words
  in a narrow column goes onto two lines instead (Profiles > Privacy).
- A button that shows only an icon has a name for screen readers: its tooltip (`IconNames`), or its own
  `AutomationProperties.Name`.
- A control repeated on every row of a list says whose it is: its name is bound to the row ("Follow kestrel", "In rotation:
  atlas", "Players 14/16", "Vote: …", "Game: Portal 2. Pick another"), and keeps the word it shows. A text box with no name
  takes its hint (the style binds the name to the `Tag`). A group's title (`Group`) and a zone's (`ZoneTitle`) are headings
  (`AutomationProperties.HeadingLevel`).
- Contrast: text at least 4.5:1 on what it sits on, also dimmed (a row at 70 % keeps its state line whole); the edge that
  shows where the keyboard is at least 3:1, with room (`FieldFocus`, 4.1:1). `tests/UiTecladoTests.cs` computes them from
  `Theme.xaml`.
- Keyboard: Ctrl+F puts the keyboard in the open page's search (`MainWindow.PageFindBox`), never over a layer or a page's
  panel. A long list (Accounts, Player flags, Idle, Achievements) is one Tab stop: Tab goes in and out once, the arrows go
  from row to row (`KeyboardNavigation.TabNavigation="Once"`, `DirectionalNavigation="Contained"`).
- `tools/loc-keys.mjs` lists the keys, `tools/loc-merge.mjs` folds translations in, `tests/LocTests.cs` fails when a key is missing
  in a language or a Toast carries a raw literal.
