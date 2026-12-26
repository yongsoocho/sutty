# Theme palettes

See the [palette reference](THEME_PALETTES.md) for every color with previews, and the
[color audit](THEME_COLOR_AUDIT.md) for before/after pictures and design decisions.

Sutty includes 66 named app and terminal palettes. Alongside familiar VS Code
families, Sutty offers its own palettes. Plum Pink uses a purple-to-pink gradient
on dark plum, Mono Light pairs white with charcoal and gray, Warm Ivory pairs ivory
with burnt orange, and Aubergine pairs orange with dark purple. This is a curated local catalog,
not every Marketplace extension or a live popularity ranking.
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

| Family | Included choices | Palette reference |
| --- | --- | --- |
| Sutty | Dark, Light | Original Deep Field design |
| Sutty | Plum Pink, Mono Light, Warm Ivory | Original Sutty palettes |
| Sutty | Aubergine | Sutty palette with Tango terminal colors |
| VS Code | Dark+, Light+, Dark Modern, Light Modern, Quiet Light, Abyss, Kimbie Dark, Red, Tomorrow Night Blue | Microsoft's [default themes](https://github.com/microsoft/vscode/tree/main/extensions/theme-defaults/themes), [Quiet Light](https://github.com/microsoft/vscode/tree/main/extensions/theme-quietlight), [Abyss](https://github.com/microsoft/vscode/tree/main/extensions/theme-abyss), [Kimbie Dark](https://github.com/microsoft/vscode/tree/main/extensions/theme-kimbie-dark), [Red](https://github.com/microsoft/vscode/tree/main/extensions/theme-red), [Tomorrow Night Blue](https://github.com/microsoft/vscode/tree/main/extensions/theme-tomorrow-night-blue) |
| Dracula | Dracula | [Dracula palette and ANSI specification](https://spec.draculatheme.com/#sec-Color-Palette) |
| Monokai | Monokai, Monokai Dimmed | Microsoft [Monokai](https://github.com/microsoft/vscode/tree/main/extensions/theme-monokai), [Monokai Dimmed](https://github.com/microsoft/vscode/tree/main/extensions/theme-monokai-dimmed) |
| Atom One | Atom One Dark, Atom One Light | [One Dark Pro](https://github.com/Binaryify/OneDark-Pro), [Atom One Light](https://github.com/akamud/vscode-theme-onelight) |
| One Dark Pro | One Dark Pro, One Dark Pro Darker | [Binaryify's One Dark Pro palettes](https://github.com/Binaryify/OneDark-Pro/tree/master/themes) |
| GitHub | Dark, Light, Dark Dimmed | [GitHub's VS Code theme](https://github.com/primer/github-vscode-theme) |
| Solarized | Dark, Light | [Ethan Schoonover's Solarized](https://ethanschoonover.com/solarized/) |
| Nord | Nord | [Nord palette](https://www.nordtheme.com/docs/colors-and-palettes/) |
| Tokyo Night | Night, Storm, Light | [Tokyo Night VS Code theme](https://github.com/tokyo-night/tokyo-night-vscode-theme) |
| Catppuccin | Mocha, Macchiato, Frappé, Latte | [Catppuccin palette](https://github.com/catppuccin/palette) |
| Gruvbox | Dark, Light | [Gruvbox](https://github.com/morhetz/gruvbox) |
| Owl | Night Owl, Light Owl | [Sarah Drasner's Night Owl](https://github.com/sdras/night-owl-vscode-theme) |
| Material | Material, Palenight, Darker, Ocean, Lighter | [Archived Material source snapshot](https://github.com/antfu/vsc-material-theme/tree/main/scripts/generator/settings/specific) by Mattia Astorino and contributors |
| Ayu | Dark, Light, Mirage | [Ayu color palette](https://github.com/ayu-theme/ayu-colors) |
| Cobalt2 | Cobalt2 | [Wes Bos's Cobalt2](https://github.com/wesbos/cobalt2-vscode) |
| SynthWave | SynthWave '84 | [Robb Owen's SynthWave '84](https://github.com/robb0wen/synthwave-vscode) |
| Rosé Pine | Rosé Pine, Moon, Dawn | [Rosé Pine's VS Code theme palettes](https://github.com/rose-pine/vscode/tree/main/themes) |
| Everforest | Dark, Light | [Sainnhe's Everforest VS Code palettes](https://github.com/sainnhe/everforest-vscode/tree/master/themes), medium contrast variants |
| Kanagawa | Wave, Dragon, Lotus | [Rebelot's original palette](https://github.com/rebelot/kanagawa.nvim/blob/master/lua/kanagawa/colors.lua) and [terminal mappings](https://github.com/rebelot/kanagawa.nvim/blob/master/lua/kanagawa/themes.lua); [VS Code port](https://marketplace.visualstudio.com/items?itemName=Huka.kanagawa-theme) |
| Horizon | Horizon, Horizon Bright | [Jonathan Olaleye's Horizon palettes](https://github.com/jolaleye/horizon-theme-vscode/tree/master/themes) |
| Andromeda | Andromeda | [Eliver Lara's Andromeda palette](https://github.com/EliverLara/Andromeda/blob/master/themes/Andromeda-color-theme.json) |
| Poimandres | Poimandres, Storm | [Poimandres VS Code palettes](https://github.com/drcmda/poimandres-theme/tree/main/themes) |
| Vesper | Vesper | [Rauno Freiberg's Vesper palette](https://github.com/raunofreiberg/vesper/blob/main/themes/Vesper-dark-color-theme.json) |
| Min | Min Dark, Min Light | [Miguel Solorio's Min palettes](https://github.com/miguelsolorio/min-theme/tree/master/themes) |
| Darcula | Darcula | [Rokoroku's VS Code Darcula palette](https://github.com/rokoroku/vscode-theme-darcula/blob/master/themes/darcula.json) |

## Adaptation details

- Each terminal palette contains all 16 ANSI slots. If an upstream VS Code theme
  omits slots, Sutty completes those slots with VS Code's light/dark defaults.
  This applies to Quiet Light, Kimbie Dark, Red, Horizon, Andromeda, Vesper,
  Min Dark and Darcula. Defined upstream ANSI values are retained.
- Themes without an editor foreground use the upstream foreground or default
  text token. Min Dark uses its neutral UI foreground rather than tinting all
  terminal text with its purple default token.
- Material's ANSI mappings are Sutty adaptations of its published color bases.
  Material Lighter uses the darker Material foreground `#546E7A` in place of the
  faint upstream `#90A4AE` for readable default terminal text.
- Italic, bold, glow and border-only editor variants are not separate Sutty
  themes because they do not provide a distinct color palette for this app.
- Four themes were renamed on 2026-12-26 so that Sutty's own palettes do not carry
  other companies' product names: Instagram is now Plum Pink, ChatGPT is Mono Light,
  Claude is Warm Ivory, and Ubuntu is Aubergine. Their colors did not change.
  `ThemeCatalog.RenamedThemes` maps old saved names and ids to the new ones. All
  other names and ids are unchanged. Unknown values still fall back to Sutty Dark
  or Follow application.

Theme names other than Sutty's own identify their respective upstream projects; these
are local Sutty palette adaptations. The names belong to their owners, and Sutty is not
affiliated with or endorsed by them. Licenses and copyright notices are in
[THIRD_PARTY_NOTICES.txt](../THIRD_PARTY_NOTICES.txt), which ships with the app; add an
entry there with every new upstream palette. No editor extensions, fonts, glow injection or remote theme
loading are installed. Archived themes remain static color references; no
upstream extension code is downloaded or executed. `sutty.Setting.ThemeCatalog` is the shared source for the
app picker, terminal picker and persisted terminal-id normalization.
