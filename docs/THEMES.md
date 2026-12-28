# Theme palettes

See the [palette reference](THEME_PALETTES.md) for every color with previews, and the
[color audit](THEME_COLOR_AUDIT.md) for before/after pictures and design decisions.

Sutty includes 96 named app and terminal palettes: 64 dark and 32 light. Thirty-six are
Sutty's own designs, such as Midnight Orchid, Pitch Black, Morning Mist and Sky Paper.
Sixty adapt the colors of widely used open-source editor and terminal palettes and carry
Sutty's own descriptive names; the [table below](#palette-sources) names each source.
This is a curated local catalog, not every Marketplace extension or a live popularity ranking.
Choose an app theme in Options →
Appearance; **Follow application** also applies that theme's terminal background,
foreground, cursor and 16 ANSI colors. A separate terminal selection overrides it.
Saved preferences for renamed themes move to the new name automatically.

The app keeps Sutty's gradient buttons, navigation indicators and selection tints.
Panels, borders, control states and gradient pairs are Sutty adaptations of each
palette, not a reproduction of VS Code's editor syntax or extension behavior.
Application text, accents and status colors are derived for readable contrast
against the app's surfaces. Terminal ANSI colors remain independent of that
derivation, so changing app chrome cannot silently rewrite shell output colors.
While painting, the terminal lifts text that has less than 3:1 contrast against its
own cell, because several upstream palettes contain colors that vanish on their own
background. Other text is painted exactly, and the palette values and copied text
do not change.
Text a program hides by matching its background color therefore becomes
visible; text concealed with SGR 8 stays hidden. Settings → Terminal → **Correct faint
terminal text colors** turns this off, also in open sessions, and paints every color
exactly as sent.
Gradient button text chooses black or white to suit the selected palette.

## Changing colors

| To change | Edit |
| --- | --- |
| One theme's base, accent, or ANSI colors | Its `Create(...)` entry in `sutty.Setting/ThemeCatalog.cs` |
| One theme's gradient | `gradientStart` / `gradientEnd` in that entry; they default to the two accents |
| One role in one theme | `overrides` in that entry, for example `["SelectionForeground"] = "#E6B450"` |
| How a role is derived in every theme | `sutty.Setting/ApplicationPalette.cs`, which contains no theme ids |
| Which role a control state uses | The `StaticResource` alias in `sutty.UI/Styles/Palette.xaml` |

Views use `{ThemeResource Role}` and never a hex value. Open every `ContentDialog` with
`ShowThemedAsync()`: a dialog does not inherit the window's theme. Give a custom list or combo box
item style `BasedOn` the WinUI default, or its selection line disappears. Hex values in `Palette.xaml`
are startup fallbacks for Sutty Dark and Light. Never define a theme role a second
time outside `ThemeDictionaries`: WinUI resolves the plain entry first, which pins
that color in every theme.

`sutty.Setting.SelfTest` checks every theme for these rules:

- Text, accents, and states reach 4.5:1 on every app surface.
- A gradient keeps at least 75% of its weaker stop's chroma throughout, so it has no
  gray midpoint. If a theme's two accents are nearly complementary, choose another
  color from that theme as `gradientEnd`.
- Hovered cards, selections, muted text, and faint text stay visibly apart (OKLab distance).
- When a selected row and another hovered row have close fills (below 2), the selection line
  reaches 3:1 on the selected fill. Lists, trees, and combo boxes all draw that line.
- Icons and tags on a selection tint use `SelectionForeground`, which follows the
  gradient and stays distinct from the failure red.

## Palette sources

| Sutty themes | Colors come from |
| --- | --- |
| Dark, Light | Sutty's own Deep Field design |
| Plum Pink, Mono Light, Warm Ivory | Sutty's own palettes |
| Aubergine | Sutty palette with Tango terminal colors |
| Midnight Orchid, Ember Coal, Pine Shadow, Frozen Lake, Berry Wine, Copper Patina, Pitch Black, Lavender Fog, Golden Hour, Open Sea, Matcha Night, Graphite Mono, Cyber Lime, Northern Glow, Sakura Night, Deep Teal, Dark Cocoa, Ultraviolet | Sutty's own dark palettes, added 2026-12-28 |
| Morning Mist, Linen, Mint Cream, Peach Blossom, Sky Paper, Lavender Milk, Desert Sage, Lemon Chiffon, Slate Day, Sea Glass, Orchid Day, Cocoa Cream | Sutty's own light palettes, added 2026-12-28 |
| Graphite Blue, Paper Blue, Charcoal Sky, White Azure, Soft Lilac, Deep Sea Blue, Roasted Amber, Crimson Dark, Royal Navy | In that order: Dark+, Light+, Dark Modern, Light Modern, Quiet Light, Abyss, Kimbie Dark, Red and Tomorrow Night Blue from Microsoft's VS Code [default themes](https://github.com/microsoft/vscode/tree/main/extensions/theme-defaults/themes), [Quiet Light](https://github.com/microsoft/vscode/tree/main/extensions/theme-quietlight), [Abyss](https://github.com/microsoft/vscode/tree/main/extensions/theme-abyss), [Kimbie Dark](https://github.com/microsoft/vscode/tree/main/extensions/theme-kimbie-dark), [Red](https://github.com/microsoft/vscode/tree/main/extensions/theme-red), [Tomorrow Night Blue](https://github.com/microsoft/vscode/tree/main/extensions/theme-tomorrow-night-blue) |
| Violet Dusk | [Dracula palette and ANSI specification](https://spec.draculatheme.com/#sec-Color-Palette) |
| Olive Neon, Rust Charcoal | Microsoft [Monokai](https://github.com/microsoft/vscode/tree/main/extensions/theme-monokai), [Monokai Dimmed](https://github.com/microsoft/vscode/tree/main/extensions/theme-monokai-dimmed) |
| Slate Blue, Slate Blue Light | [One Dark Pro](https://github.com/Binaryify/OneDark-Pro), [Atom One Light](https://github.com/akamud/vscode-theme-onelight) |
| Slate Vivid, Slate Vivid Deep | [Binaryify's One Dark Pro palettes](https://github.com/Binaryify/OneDark-Pro/tree/master/themes), default and Darker |
| Ink Blue, Ink Blue Light, Ink Blue Soft | [GitHub's VS Code theme](https://github.com/primer/github-vscode-theme): Dark, Light, Dark Dimmed |
| Tidepool Dark, Tidepool Light | [Ethan Schoonover's Solarized](https://ethanschoonover.com/solarized/), dark and light |
| Glacier Blue | [Nord palette](https://www.nordtheme.com/docs/colors-and-palettes/) |
| Neon Indigo, Indigo Slate, Indigo Mist | [Tokyo Night VS Code theme](https://github.com/tokyo-night/tokyo-night-vscode-theme): Night, Storm, Light |
| Pastel Dusk, Pastel Twilight, Pastel Haze, Pastel Dawn | [Catppuccin palette](https://github.com/catppuccin/palette): Mocha, Macchiato, Frappé, Latte |
| Harvest Dark, Harvest Light | [Gruvbox](https://github.com/morhetz/gruvbox), dark and light |
| Midnight Harbor, Daylight Harbor | [Sarah Drasner's Night Owl](https://github.com/sdras/night-owl-vscode-theme) and Light Owl |
| Steel Teal, Dusk Lavender, Steel Carbon, Steel Midnight, Steel Paper | [Archived Material source snapshot](https://github.com/antfu/vsc-material-theme/tree/main/scripts/generator/settings/specific) by Mattia Astorino and contributors: default, Palenight, Darker, Ocean, Lighter |
| Amber Night, Amber Day, Amber Dusk | [Ayu color palette](https://github.com/ayu-theme/ayu-colors): Dark, Light, Mirage |
| Sapphire Gold | [Wes Bos's Cobalt2](https://github.com/wesbos/cobalt2-vscode) |
| Neon Sunset | [Robb Owen's SynthWave '84](https://github.com/robb0wen/synthwave-vscode) |
| Rose Dusk, Rose Twilight, Rose Morning | [Rosé Pine's VS Code theme palettes](https://github.com/rose-pine/vscode/tree/main/themes): main, Moon, Dawn |
| Moss Dark, Moss Light | [Sainnhe's Everforest VS Code palettes](https://github.com/sainnhe/everforest-vscode/tree/master/themes), medium contrast variants |
| Sumi Indigo, Sumi Ash, Sumi Parchment | [Rebelot's Kanagawa palette](https://github.com/rebelot/kanagawa.nvim/blob/master/lua/kanagawa/colors.lua) and [terminal mappings](https://github.com/rebelot/kanagawa.nvim/blob/master/lua/kanagawa/themes.lua): Wave, Dragon, Lotus; [VS Code port](https://marketplace.visualstudio.com/items?itemName=Huka.kanagawa-theme) |
| Coral Night, Coral Day | [Jonathan Olaleye's Horizon palettes](https://github.com/jolaleye/horizon-theme-vscode/tree/master/themes), dark and Bright |
| Electric Mint | [Eliver Lara's Andromeda palette](https://github.com/EliverLara/Andromeda/blob/master/themes/Andromeda-color-theme.json) |
| Seafoam Night, Seafoam Slate | [Poimandres VS Code palettes](https://github.com/drcmda/poimandres-theme/tree/main/themes), default and Storm |
| Peach Noir | [Rauno Freiberg's Vesper palette](https://github.com/raunofreiberg/vesper/blob/main/themes/Vesper-dark-color-theme.json) |
| Plain Graphite, Plain Paper | [Miguel Solorio's Min palettes](https://github.com/miguelsolorio/min-theme/tree/master/themes), dark and light |
| Umber Graphite | [Rokoroku's VS Code Darcula palette](https://github.com/rokoroku/vscode-theme-darcula/blob/master/themes/darcula.json) |

## Adaptation details

- Each terminal palette contains all 16 ANSI slots. If an upstream VS Code theme
  omits slots, Sutty completes those slots with VS Code's light/dark defaults.
  This applies to Soft Lilac, Roasted Amber, Crimson Dark, Coral Night,
  Electric Mint, Peach Noir, Plain Graphite and Umber Graphite. Defined upstream ANSI values are retained.
- Themes without an editor foreground use the upstream foreground or default
  text token. Plain Graphite uses its neutral UI foreground rather than tinting all
  terminal text with its purple default token.
- The ANSI mappings of the five Steel and Dusk Lavender themes are Sutty adaptations of the
  Material color bases. Steel Paper uses the darker Material foreground `#546E7A` in place of the
  faint upstream `#90A4AE` for readable default terminal text.
- Italic, bold, glow and border-only editor variants are not separate Sutty
  themes because they do not provide a distinct color palette for this app.
- Every theme now carries a name of Sutty's own, so that no theme in the app is called
  after another company, product or project. Four were renamed on 2026-12-26: Instagram is
  Plum Pink, ChatGPT is Mono Light, Claude is Warm Ivory, and Ubuntu is Aubergine. The other
  60 were renamed on 2026-12-28, as [listed below](#renamed-themes). Colors did not change.
  `ThemeCatalog.RenamedThemes` (`renamed` on macOS) maps every earlier name and terminal id
  to the current one, so saved preferences keep their palette and are rewritten on the next
  save. Unknown values still fall back to Sutty Dark or Follow application.

## Renamed themes

| Until 0.7.1 | Now |
| --- | --- |
| VS Code Dark+ | Graphite Blue |
| VS Code Light+ | Paper Blue |
| VS Code Dark Modern | Charcoal Sky |
| VS Code Light Modern | White Azure |
| VS Code Quiet Light | Soft Lilac |
| VS Code Abyss | Deep Sea Blue |
| VS Code Kimbie Dark | Roasted Amber |
| VS Code Red | Crimson Dark |
| VS Code Tomorrow Night Blue | Royal Navy |
| Dracula | Violet Dusk |
| Monokai | Olive Neon |
| Monokai Dimmed | Rust Charcoal |
| Atom One Dark | Slate Blue |
| Atom One Light | Slate Blue Light |
| One Dark Pro | Slate Vivid |
| One Dark Pro Darker | Slate Vivid Deep |
| GitHub Dark | Ink Blue |
| GitHub Light | Ink Blue Light |
| GitHub Dark Dimmed | Ink Blue Soft |
| Solarized Dark | Tidepool Dark |
| Solarized Light | Tidepool Light |
| Nord | Glacier Blue |
| Tokyo Night | Neon Indigo |
| Tokyo Night Storm | Indigo Slate |
| Tokyo Night Light | Indigo Mist |
| Catppuccin Mocha | Pastel Dusk |
| Catppuccin Macchiato | Pastel Twilight |
| Catppuccin Frappé | Pastel Haze |
| Catppuccin Latte | Pastel Dawn |
| Gruvbox Dark | Harvest Dark |
| Gruvbox Light | Harvest Light |
| Night Owl | Midnight Harbor |
| Light Owl | Daylight Harbor |
| Material | Steel Teal |
| Material Palenight | Dusk Lavender |
| Material Darker | Steel Carbon |
| Material Ocean | Steel Midnight |
| Material Lighter | Steel Paper |
| Ayu Dark | Amber Night |
| Ayu Light | Amber Day |
| Ayu Mirage | Amber Dusk |
| Cobalt2 | Sapphire Gold |
| SynthWave '84 | Neon Sunset |
| Rosé Pine | Rose Dusk |
| Rosé Pine Moon | Rose Twilight |
| Rosé Pine Dawn | Rose Morning |
| Everforest Dark | Moss Dark |
| Everforest Light | Moss Light |
| Kanagawa Wave | Sumi Indigo |
| Kanagawa Dragon | Sumi Ash |
| Kanagawa Lotus | Sumi Parchment |
| Horizon | Coral Night |
| Horizon Bright | Coral Day |
| Andromeda | Electric Mint |
| Poimandres | Seafoam Night |
| Poimandres Storm | Seafoam Slate |
| Vesper | Peach Noir |
| Min Dark | Plain Graphite |
| Min Light | Plain Paper |
| Darcula | Umber Graphite |

The earlier names appear in this file, in the migration table in the code and in
[THIRD_PARTY_NOTICES.txt](../THIRD_PARTY_NOTICES.txt) only to credit the source of the colors
and to move saved settings. They belong to their owners, and Sutty is not affiliated with
or endorsed by them. The licenses of those sources require their copyright notices, which
ship with the app in that file; add an entry there with every palette taken from another
project. A palette designed for Sutty needs none. No editor extensions, fonts, glow injection or remote theme
loading are installed. Archived themes remain static color references; no
upstream extension code is downloaded or executed. `sutty.Setting.ThemeCatalog` is the shared source for the
app picker, terminal picker and persisted terminal-id normalization.
