# Theme palette reference / 테마 색 팔레트

테마 66개의 실제 색상 값입니다. 2026-12-22에 `ThemeCatalog`와 `ApplicationPalette`의 계산 결과를 그대로 내보냈습니다. 값이 코드와 다르면 **코드가 기준**입니다. 색을 바꾸는 방법은 [Theme palettes](THEMES.md#changing-colors), 점검 결과와 설계 근거는 [테마 색상 점검](THEME_COLOR_AUDIT.md)에 있습니다.

These are the computed colors of all 66 themes, exported from the code on 2026-12-22. The code is authoritative if the two differ.

## 전체 미리보기 / Gallery

앱 스크린샷이 아니라 위 값으로 그린 브라우저 미리보기입니다. 각 칸 아래의 색 띠는 터미널 ANSI 16색입니다. / Browser previews drawn from these values, not app screenshots.

<details open><summary>1. Dark, Light, Plum Pink, Mono Light, Warm Ivory, VS Code Dark+, VS Code Light+, VS Code Dark Modern, VS Code Light Modern</summary>

![Dark – VS Code Light Modern](images/themes/catalog-1.webp)

</details>

<details><summary>2. VS Code Quiet Light, VS Code Abyss, VS Code Kimbie Dark, VS Code Red, VS Code Tomorrow Night Blue, Dracula, Monokai, Monokai Dimmed, Atom One Dark</summary>

![VS Code Quiet Light – Atom One Dark](images/themes/catalog-2.webp)

</details>

<details><summary>3. Atom One Light, One Dark Pro, One Dark Pro Darker, GitHub Dark, GitHub Light, GitHub Dark Dimmed, Solarized Dark, Solarized Light, Nord</summary>

![Atom One Light – Nord](images/themes/catalog-3.webp)

</details>

<details><summary>4. Tokyo Night, Tokyo Night Storm, Tokyo Night Light, Catppuccin Mocha, Catppuccin Macchiato, Catppuccin Frappé, Catppuccin Latte, Gruvbox Dark, Gruvbox Light</summary>

![Tokyo Night – Gruvbox Light](images/themes/catalog-4.webp)

</details>

<details><summary>5. Night Owl, Light Owl, Material, Material Palenight, Material Darker, Material Ocean, Material Lighter, Ayu Dark, Ayu Light</summary>

![Night Owl – Ayu Light](images/themes/catalog-5.webp)

</details>

<details><summary>6. Ayu Mirage, Cobalt2, SynthWave '84, Aubergine, Rosé Pine, Rosé Pine Moon, Rosé Pine Dawn, Everforest Dark, Everforest Light</summary>

![Ayu Mirage – Everforest Light](images/themes/catalog-6.webp)

</details>

<details><summary>7. Kanagawa Wave, Kanagawa Dragon, Kanagawa Lotus, Horizon, Horizon Bright, Andromeda, Poimandres, Poimandres Storm, Vesper</summary>

![Kanagawa Wave – Vesper](images/themes/catalog-7.webp)

</details>

<details><summary>8. Min Dark, Min Light, Darcula</summary>

![Min Dark – Darcula](images/themes/catalog-8.webp)

</details>

## 기본 색 / Base colors

테마마다 `ThemeCatalog`에 직접 적는 값입니다. 나머지 색은 여기서 계산하며, 그라데이션은 버튼 글자의 대비를 맞춘 뒤의 값입니다. **굵은 끝색**은 이번 점검에서 바꾼 값입니다. / Values written per theme; every other role is derived, and gradients are shown after contrast adjustment. **Bold** gradient ends changed in this audit.

| 테마 / Theme | 밝기 | 배경 | 글자 | 주 강조 | 보조 강조 | 그라데이션 시작 → 끝 |
| --- | --- | --- | --- | --- | --- | --- |
| Dark | Dark | `#0A0D10` | `#9FB0C0` | `#2BC7B5` | `#5BDCCB` | `#2E7CD6` → `#14A79C` |
| Light | Light | `#FFFFFF` | `#48545F` | `#0FA396` | `#0B7C72` | `#2570C8` → `#0B7C72` |
| Plum Pink | Dark | `#191122` | `#F8EFFB` | `#AE72FF` | `#FF509D` | `#AE72FF` → `#FF509D` |
| Mono Light | Light | `#FFFFFF` | `#212121` | `#171717` | `#555555` | `#171717` → `#555555` |
| Warm Ivory | Light | `#FAF7F0` | `#352F29` | `#B54F2B` | `#914120` | `#B54F2B` → `#914120` |
| VS Code Dark+ | Dark | `#1E1E1E` | `#D4D4D4` | `#569CD6` | `#4EC9B0` | `#569CD6` → `#4EC9B0` |
| VS Code Light+ | Light | `#FFFFFF` | `#000000` | `#0451A5` | `#008577` | `#0450A4` → `#008476` |
| VS Code Dark Modern | Dark | `#1F1F1F` | `#CCCCCC` | `#4DAAFC` | `#4EC9B0` | `#4DAAFC` → `#4EC9B0` |
| VS Code Light Modern | Light | `#FFFFFF` | `#3B3B3B` | `#005FB8` | `#008577` | `#005EB6` → `#008376` |
| VS Code Quiet Light | Light | `#F5F5F5` | `#333333` | `#705697` | `#448C27` | `#705697` → **`#4B69C6`** |
| VS Code Abyss | Dark | `#000C18` | `#6688CC` | `#80BAFF` | `#99FFFF` | `#80BAFF` → `#99FFFF` |
| VS Code Kimbie Dark | Dark | `#221A0F` | `#D3AF86` | `#F79A32` | `#8AB1B0` | `#F79A32` → **`#F06431`** |
| VS Code Red | Dark | `#390000` | `#F8F8F8` | `#FF6262` | `#9DF39F` | `#FF6262` → **`#FEC758`** |
| VS Code Tomorrow Night Blue | Dark | `#002451` | `#FFFFFF` | `#BBDAFF` | `#99FFFF` | `#BBDAFF` → `#99FFFF` |
| Dracula | Dark | `#282A36` | `#F8F8F2` | `#BD93F9` | `#8BE9FD` | `#BD93F9` → `#8BE9FD` |
| Monokai | Dark | `#272822` | `#F8F8F2` | `#F92672` | `#AE81FF` | `#F92672` → `#AE81FF` |
| Monokai Dimmed | Dark | `#1E1E1E` | `#C5C8C6` | `#CE6700` | `#9872A2` | `#CE6700` → `#9872A2` |
| Atom One Dark | Dark | `#282C34` | `#ABB2BF` | `#61AFEF` | `#56B6C2` | `#61AFEF` → `#56B6C2` |
| Atom One Light | Light | `#FAFAFA` | `#383A42` | `#4078F2` | `#0184BC` | `#3B6EDF` → `#017CB1` |
| One Dark Pro | Dark | `#282C34` | `#ABB2BF` | `#61AFEF` | `#56B6C2` | `#61AFEF` → `#56B6C2` |
| One Dark Pro Darker | Dark | `#23272E` | `#ABB2BF` | `#61AFEF` | `#56B6C2` | `#61AFEF` → `#56B6C2` |
| GitHub Dark | Dark | `#0D1117` | `#C9D1D9` | `#58A6FF` | `#3FB950` | `#58A6FF` → **`#BC8CFF`** |
| GitHub Light | Light | `#FFFFFF` | `#24292F` | `#0969DA` | `#1A7F37` | `#0969DA` → **`#8250DF`** |
| GitHub Dark Dimmed | Dark | `#22272E` | `#ADBAC7` | `#539BF5` | `#57AB5A` | `#539BF5` → **`#B083F0`** |
| Solarized Dark | Dark | `#002B36` | `#93A1A1` | `#268BD2` | `#2AA198` | `#268BD2` → `#2AA198` |
| Solarized Light | Light | `#FDF6E3` | `#657B83` | `#268BD2` | `#2AA198` | `#2179B7` → `#21827B` |
| Nord | Dark | `#2E3440` | `#D8DEE9` | `#88C0D0` | `#8FBCBB` | `#88C0D0` → `#8FBCBB` |
| Tokyo Night | Dark | `#1A1B26` | `#A9B1D6` | `#7AA2F7` | `#7DCFFF` | `#7AA2F7` → `#7DCFFF` |
| Tokyo Night Storm | Dark | `#24283B` | `#A9B1D6` | `#7AA2F7` | `#73DACA` | `#7AA2F7` → `#73DACA` |
| Tokyo Night Light | Light | `#D5D6DB` | `#343B58` | `#34548A` | `#0F4B6E` | `#34548A` → `#0F4B6E` |
| Catppuccin Mocha | Dark | `#1E1E2E` | `#CDD6F4` | `#CBA6F7` | `#89DCEB` | `#CBA6F7` → `#89DCEB` |
| Catppuccin Macchiato | Dark | `#24273A` | `#CAD3F5` | `#C6A0F6` | `#91D7E3` | `#C6A0F6` → `#91D7E3` |
| Catppuccin Frappé | Dark | `#303446` | `#C6D0F5` | `#CA9EE6` | `#99D1DB` | `#CA9EE6` → `#99D1DB` |
| Catppuccin Latte | Light | `#EFF1F5` | `#4C4F69` | `#8839EF` | `#179299` | `#8638EC` → `#158187` |
| Gruvbox Dark | Dark | `#282828` | `#EBDBB2` | `#FABD2F` | `#8EC07C` | `#FABD2F` → `#8EC07C` |
| Gruvbox Light | Light | `#FBF1C7` | `#3C3836` | `#AF3A03` | `#427B58` | `#AF3A03` → **`#8F3F71`** |
| Night Owl | Dark | `#011627` | `#D6DEEB` | `#82AAFF` | `#7FDBCA` | `#82AAFF` → `#7FDBCA` |
| Light Owl | Light | `#FBFBFB` | `#403F53` | `#4876D6` | `#08916A` | `#4572CF` → `#078562` |
| Material | Dark | `#263238` | `#EEFFFF` | `#82AAFF` | `#80CBC4` | `#82AAFF` → `#80CBC4` |
| Material Palenight | Dark | `#292D3E` | `#A6ACCD` | `#C792EA` | `#89DDFF` | `#C792EA` → `#89DDFF` |
| Material Darker | Dark | `#212121` | `#EEFFFF` | `#82AAFF` | `#80CBC4` | `#82AAFF` → `#80CBC4` |
| Material Ocean | Dark | `#0F111A` | `#BABED8` | `#82AAFF` | `#80CBC4` | `#82AAFF` → `#80CBC4` |
| Material Lighter | Light | `#FAFAFA` | `#546E7A` | `#6182B8` | `#39ADB5` | `#5875A6` → `#2A8086` |
| Ayu Dark | Dark | `#0B0E14` | `#BFBDB6` | `#E6B450` | `#39BAE6` | `#E6B450` → **`#F07178`** |
| Ayu Light | Light | `#F8F9FA` | `#5C6166` | `#BF7F00` | `#399EE6` | `#9F6A00` → **`#B95757`** |
| Ayu Mirage | Dark | `#1F2430` | `#CCCAC2` | `#FFCC66` | `#73D0FF` | `#FFCC66` → **`#F28779`** |
| Cobalt2 | Dark | `#193549` | `#FFFFFF` | `#FFC600` | `#00BBFF` | `#FFC600` → **`#FF9D00`** |
| SynthWave '84 | Dark | `#262335` | `#F0EFF1` | `#FF7EDB` | `#36F9F6` | `#FF7EDB` → **`#F97E72`** |
| Aubergine | Dark | `#300A24` | `#EEEEEC` | `#E95420` | `#AD7FA8` | `#E95420` → `#AD7FA8` |
| Rosé Pine | Dark | `#191724` | `#E0DEF4` | `#EBBCBA` | `#9CCFD8` | `#EBBCBA` → **`#C4A7E7`** |
| Rosé Pine Moon | Dark | `#232136` | `#E0DEF4` | `#EA9A97` | `#9CCFD8` | `#EA9A97` → **`#C4A7E7`** |
| Rosé Pine Dawn | Light | `#FAF4ED` | `#575279` | `#D7827E` | `#56949F` | `#A46360` → **`#806D96`** |
| Everforest Dark | Dark | `#2D353B` | `#D3C6AA` | `#A7C080` | `#7FBBB3` | `#A7C080` → `#7FBBB3` |
| Everforest Light | Light | `#FDF6E3` | `#5C6A72` | `#8DA101` | `#35A77C` | `#6D7C01` → `#298361` |
| Kanagawa Wave | Dark | `#1F1F28` | `#DCD7BA` | `#7E9CD8` | `#7AA89F` | `#7E9CD8` → `#7AA89F` |
| Kanagawa Dragon | Dark | `#181616` | `#C5C9C5` | `#8BA4B0` | `#8EA4A2` | `#8BA4B0` → `#8EA4A2` |
| Kanagawa Lotus | Light | `#F2ECBC` | `#545464` | `#4D699B` | `#597B75` | `#4D699B` → `#597B75` |
| Horizon | Dark | `#1C1E26` | `#D5D8DA` | `#E95678` | `#26BBD9` | `#E95678` → **`#B877DB`** |
| Horizon Bright | Light | `#FDF0ED` | `#06060C` | `#E95678` | `#26BBD9` | `#C64966` → **`#945FB0`** |
| Andromeda | Dark | `#23262E` | `#D5CED9` | `#00E8C6` | `#7CB7FF` | `#00E8C6` → `#7CB7FF` |
| Poimandres | Dark | `#1B1E28` | `#A6ACCD` | `#5DE4C7` | `#ADD7FF` | `#5DE4C7` → `#ADD7FF` |
| Poimandres Storm | Dark | `#252B37` | `#A6ACCD` | `#5DE4C7` | `#ADD7FF` | `#5DE4C7` → `#ADD7FF` |
| Vesper | Dark | `#101010` | `#FFFFFF` | `#FFC799` | `#99FFE4` | `#FFC799` → **`#FF8080`** |
| Min Dark | Dark | `#1F1F1F` | `#888888` | `#79B8FF` | `#FFAB70` | `#79B8FF` → **`#B392F0`** |
| Min Light | Light | `#FFFFFF` | `#212121` | `#6871FF` | `#4DBF99` | `#5E66E6` → **`#8F5EBE`** |
| Darcula | Dark | `#242424` | `#CCCCCC` | `#CC8242` | `#7A9EC2` | `#CC8242` → **`#FFC66D`** |

## 역할별 색 / Role colors

표의 영문 이름은 XAML에서 쓰는 리소스 이름입니다. / The English names are the XAML resource keys.

<details><summary>배경과 면 / Surfaces</summary>

| 테마 / Theme | 앱 배경<br>AppBg | 패널<br>PanelBg | 옆 패널<br>SidePanelBg | 카드<br>CardBg | 카드 hover<br>CardBgHover | 활성 탭<br>ActiveTabBg | 입력창<br>InputBg |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Dark | `#0B0E11` | `#0A0D10` | `#10141A` | `#12171D` | `#161C22` | `#151B22` | `#0C1015` |
| Light | `#EDF0F3` | `#FFFFFF` | `#F7F9FA` | `#FFFFFF` | `#E4E9EE` | `#FFFFFF` | `#FFFFFF` |
| Plum Pink | `#160F1D` | `#191122` | `#21192A` | `#251D2E` | `#2C2434` | `#271F30` | `#17101F` |
| Mono Light | `#F6F6F6` | `#FFFFFF` | `#FCFCFC` | `#FDFDFD` | `#F3F3F3` | `#FDFDFD` | `#FFFFFF` |
| Warm Ivory | `#F1EEE7` | `#FAF7F0` | `#F7F4ED` | `#F8F5EE` | `#EFECE5` | `#F8F5EE` | `#FAF7F0` |
| VS Code Dark+ | `#1A1A1A` | `#1E1E1E` | `#242424` | `#282828` | `#2E2E2E` | `#2A2A2A` | `#1C1C1C` |
| VS Code Light+ | `#F6F6F6` | `#FFFFFF` | `#FBFBFB` | `#FCFCFC` | `#F1F1F1` | `#FCFCFC` | `#FFFFFF` |
| VS Code Dark Modern | `#1B1B1B` | `#1F1F1F` | `#252525` | `#292929` | `#2F2F2F` | `#2A2A2A` | `#1D1D1D` |
| VS Code Light Modern | `#F6F6F6` | `#FFFFFF` | `#FCFCFC` | `#FDFDFD` | `#F4F4F4` | `#FDFDFD` | `#FFFFFF` |
| VS Code Quiet Light | `#ECECEC` | `#F5F5F5` | `#F2F2F2` | `#F3F3F3` | `#EAEAEA` | `#F3F3F3` | `#F5F5F5` |
| VS Code Abyss | `#000A15` | `#000C18` | `#04101E` | `#061322` | `#0A1829` | `#071424` | `#000B16` |
| VS Code Kimbie Dark | `#1D160D` | `#221A0F` | `#281F13` | `#2C2216` | `#33281A` | `#2E2417` | `#1F180E` |
| VS Code Red | `#310000` | `#390000` | `#400909` | `#440E0E` | `#4A1616` | `#451010` | `#340000` |
| VS Code Tomorrow Night Blue | `#001F46` | `#002451` | `#092C57` | `#0E305B` | `#163760` | `#11325C` | `#00214B` |
| Dracula | `#22242E` | `#282A36` | `#2F313D` | `#333540` | `#3A3C46` | `#363742` | `#252732` |
| Monokai | `#22221D` | `#272822` | `#2E2F29` | `#32332D` | `#393A34` | `#353630` | `#24251F` |
| Monokai Dimmed | `#1A1A1A` | `#1E1E1E` | `#242424` | `#272727` | `#2D2D2D` | `#292929` | `#1C1C1C` |
| Atom One Dark | `#22262D` | `#282C34` | `#2D3139` | `#2F333C` | `#343941` | `#31353D` | `#252830` |
| Atom One Light | `#F1F1F2` | `#FAFAFA` | `#F7F7F7` | `#F8F8F8` | `#EFEFF0` | `#F8F8F8` | `#FAFAFA` |
| One Dark Pro | `#22262D` | `#282C34` | `#2D3139` | `#2F333C` | `#343941` | `#31353D` | `#252830` |
| One Dark Pro Darker | `#1E2228` | `#23272E` | `#282C33` | `#2A2F36` | `#31353C` | `#2C3037` | `#20242A` |
| GitHub Dark | `#0B0F14` | `#0D1117` | `#14181E` | `#171C22` | `#1D2127` | `#191D24` | `#0C1015` |
| GitHub Light | `#F6F6F7` | `#FFFFFF` | `#FCFCFC` | `#FDFDFD` | `#F3F3F4` | `#FDFDFD` | `#FFFFFF` |
| GitHub Dark Dimmed | `#1D2228` | `#22272E` | `#272C33` | `#2A2F36` | `#2F353D` | `#2B3138` | `#1F242A` |
| Solarized Dark | `#00252E` | `#002B36` | `#052F3A` | `#08313C` | `#0F3741` | `#0A333D` | `#002832` |
| Solarized Light | `#F3EEDD` | `#FDF6E3` | `#FBF4E2` | `#FBF5E2` | `#F2EDDC` | `#FBF5E2` | `#FDF6E3` |
| Nord | `#282D37` | `#2E3440` | `#343A46` | `#373D49` | `#3D434F` | `#393F4B` | `#2A303B` |
| Tokyo Night | `#161721` | `#1A1B26` | `#1F202C` | `#222330` | `#282937` | `#232531` | `#181923` |
| Tokyo Night Storm | `#1F2233` | `#24283B` | `#292D40` | `#2B3044` | `#31364A` | `#2D3145` | `#212536` |
| Tokyo Night Light | `#CCCDD4` | `#D5D6DB` | `#D3D4D9` | `#D3D4DA` | `#CBCDD3` | `#D3D4DA` | `#D5D6DB` |
| Catppuccin Mocha | `#1A1A28` | `#1E1E2E` | `#242435` | `#282839` | `#2D2E3F` | `#292A3B` | `#1C1C2A` |
| Catppuccin Macchiato | `#1F2232` | `#24273A` | `#2A2D41` | `#2D3044` | `#32364A` | `#2F3246` | `#212435` |
| Catppuccin Frappé | `#292D3C` | `#303446` | `#35394C` | `#383D50` | `#3E4357` | `#3A3E51` | `#2C3040` |
| Catppuccin Latte | `#E6E8ED` | `#EFF1F5` | `#EDEFF3` | `#EDEFF4` | `#E5E7ED` | `#EDEFF4` | `#EFF1F5` |
| Gruvbox Dark | `#222222` | `#282828` | `#2F2E2D` | `#333230` | `#3A3834` | `#353431` | `#252525` |
| Gruvbox Light | `#F1E8C0` | `#FBF1C7` | `#F8EEC5` | `#F9EFC6` | `#F0E7BF` | `#F9EFC6` | `#FBF1C7` |
| Night Owl | `#011322` | `#011627` | `#081D2E` | `#0D2132` | `#132738` | `#0F2334` | `#011424` |
| Light Owl | `#F2F2F3` | `#FBFBFB` | `#F8F8F8` | `#F9F9F9` | `#F1F1F2` | `#F9F9F9` | `#FBFBFB` |
| Material | `#212B30` | `#263238` | `#2D393F` | `#313D43` | `#374349` | `#333F45` | `#232E34` |
| Material Palenight | `#232735` | `#292D3E` | `#2D3143` | `#303446` | `#363A4C` | `#313547` | `#262939` |
| Material Darker | `#1C1C1C` | `#212121` | `#282929` | `#2C2D2D` | `#323434` | `#2E2F2F` | `#1E1E1E` |
| Material Ocean | `#0D0F16` | `#0F111A` | `#151721` | `#181B24` | `#1E202A` | `#1A1C26` | `#0E1018` |
| Material Lighter | `#F0F2F2` | `#FAFAFA` | `#F8F8F8` | `#F8F9F9` | `#EFF1F2` | `#F8F9F9` | `#FAFAFA` |
| Ayu Dark | `#090C11` | `#0B0E14` | `#11141A` | `#15181D` | `#1B1E23` | `#17191F` | `#0A0D12` |
| Ayu Light | `#EFF0F1` | `#F8F9FA` | `#F6F7F8` | `#F6F7F9` | `#EEEFF0` | `#F6F7F9` | `#F8F9FA` |
| Ayu Mirage | `#1B1F29` | `#1F2430` | `#252A35` | `#292D38` | `#2F333D` | `#2A2F39` | `#1D212C` |
| Cobalt2 | `#162E3F` | `#193549` | `#213C4F` | `#264053` | `#2D4658` | `#284255` | `#173143` |
| SynthWave '84 | `#211E2E` | `#262335` | `#2D2A3C` | `#312E3F` | `#373445` | `#333041` | `#232031` |
| Aubergine | `#29091F` | `#300A24` | `#37122B` | `#3A172F` | `#401D35` | `#3C1931` | `#2C0921` |
| Rosé Pine | `#16141F` | `#191724` | `#201E2B` | `#24222F` | `#2A2836` | `#262432` | `#171521` |
| Rosé Pine Moon | `#1E1C2E` | `#232136` | `#2A283D` | `#2D2B40` | `#333146` | `#2F2D42` | `#201E32` |
| Rosé Pine Dawn | `#F1EBE7` | `#FAF4ED` | `#F8F2EB` | `#F8F2EC` | `#F0EAE6` | `#F8F2EC` | `#FAF4ED` |
| Everforest Dark | `#272E33` | `#2D353B` | `#333A3F` | `#363D41` | `#3D4346` | `#383E42` | `#293136` |
| Everforest Light | `#F3EEDC` | `#FDF6E3` | `#FBF4E1` | `#FBF5E2` | `#F3EDDC` | `#FBF5E2` | `#FDF6E3` |
| Kanagawa Wave | `#1B1B22` | `#1F1F28` | `#26252D` | `#292930` | `#2F2F34` | `#2B2B31` | `#1D1D25` |
| Kanagawa Dragon | `#151313` | `#181616` | `#1E1C1C` | `#222020` | `#282626` | `#232221` | `#161414` |
| Kanagawa Lotus | `#E9E3B7` | `#F2ECBC` | `#F0EABB` | `#F0EABB` | `#E8E2B6` | `#F0EABB` | `#F2ECBC` |
| Horizon | `#181A21` | `#1C1E26` | `#22252C` | `#262830` | `#2C2E35` | `#282A32` | `#1A1C23` |
| Horizon Bright | `#F3E7E4` | `#FDF0ED` | `#F9ECEA` | `#FBEEEB` | `#EFE3E1` | `#FBEEEB` | `#FDF0ED` |
| Andromeda | `#1E2128` | `#23262E` | `#292C34` | `#2D2F37` | `#33353D` | `#2F3139` | `#20232A` |
| Poimandres | `#171A22` | `#1B1E28` | `#20232E` | `#232631` | `#292C38` | `#242733` | `#191C25` |
| Poimandres Storm | `#20252F` | `#252B37` | `#2A303C` | `#2C323F` | `#323846` | `#2D3341` | `#222833` |
| Vesper | `#0E0E0E` | `#101010` | `#181818` | `#1D1D1D` | `#242424` | `#202020` | `#0F0F0F` |
| Min Dark | `#1B1B1B` | `#1F1F1F` | `#232323` | `#252525` | `#2B2B2B` | `#262626` | `#1D1D1D` |
| Min Light | `#F6F6F6` | `#FFFFFF` | `#FCFCFC` | `#FDFDFD` | `#F3F3F3` | `#FDFDFD` | `#FFFFFF` |
| Darcula | `#1F1F1F` | `#242424` | `#2A2A2A` | `#2D2D2D` | `#333333` | `#2F2F2F` | `#212121` |

</details>

<details><summary>글자 / Text</summary>

| 테마 / Theme | 본문<br>TextPrimary | 보조<br>TextMuted | 흐린 글자<br>TextFaint | 버튼 글자<br>AccentForeground | 선택 위 아이콘<br>SelectionForeground |
| --- | --- | --- | --- | --- | --- |
| Dark | `#E8EDF2` | `#AEB3B7` | `#8D9195` | `#000000` | `#5BDCCB` |
| Light | `#1C2530` | `#4F565E` | `#5C5F65` | `#FFFFFF` | `#096A62` |
| Plum Pink | `#F8EFFB` | `#BEB5C3` | `#9D94A2` | `#000000` | `#FF509D` |
| Mono Light | `#212121` | `#575757` | `#616161` | `#FFFFFF` | `#171717` |
| Warm Ivory | `#352F29` | `#5C5752` | `#65615D` | `#FFFFFF` | `#914120` |
| VS Code Dark+ | `#D4D4D4` | `#A5A5A5` | `#999999` | `#000000` | `#4EC9B0` |
| VS Code Light+ | `#000000` | `#424242` | `#646464` | `#FFFFFF` | `#007165` |
| VS Code Dark Modern | `#CCCCCC` | `#A5A5A5` | `#9A9A9A` | `#000000` | `#4EC9B0` |
| VS Code Light Modern | `#3B3B3B` | `#5B5B5B` | `#656565` | `#FFFFFF` | `#007266` |
| VS Code Quiet Light | `#333333` | `#565656` | `#606060` | `#FFFFFF` | `#425CAE` |
| VS Code Abyss | `#98AFDD` | `#8195BB` | `#7A8BAA` | `#000000` | `#99FFFF` |
| VS Code Kimbie Dark | `#D7B791` | `#B59C80` | `#A6937D` | `#000000` | `#F79A32` |
| VS Code Red | `#F8F8F8` | `#C6B8B8` | `#AA9292` | `#000000` | `#FEC758` |
| VS Code Tomorrow Night Blue | `#FFFFFF` | `#BDC6D2` | `#9BAABC` | `#000000` | `#99FFFF` |
| Dracula | `#F8F8F2` | `#C2C2C1` | `#A8A9AA` | `#000000` | `#8BE9FD` |
| Monokai | `#F8F8F2` | `#C2C2BC` | `#A2A39D` | `#000000` | `#B68DFF` |
| Monokai Dimmed | `#C5C8C6` | `#9EA09E` | `#939493` | `#000000` | `#A989B1` |
| Atom One Dark | `#CED2D9` | `#B0B4BC` | `#A5A9B0` | `#000000` | `#56B6C2` |
| Atom One Light | `#383A42` | `#585A60` | `#646467` | `#FFFFFF` | `#016B99` |
| One Dark Pro | `#CED2D9` | `#B0B4BC` | `#A5A9B0` | `#000000` | `#56B6C2` |
| One Dark Pro Darker | `#C6CBD4` | `#A9AEB6` | `#9EA3AA` | `#000000` | `#56B6C2` |
| GitHub Dark | `#C9D1D9` | `#989FA7` | `#878D93` | `#000000` | `#BC8CFF` |
| GitHub Light | `#24292F` | `#595D61` | `#646769` | `#FFFFFF` | `#784ACE` |
| GitHub Dark Dimmed | `#BDC8D2` | `#A2ABB5` | `#99A0A7` | `#000000` | `#B68CF1` |
| Solarized Dark | `#BFC8C8` | `#9FACAE` | `#91A2A5` | `#000000` | `#49AFA7` |
| Solarized Light | `#3C494E` | `#535B5D` | `#5F6563` | `#FFFFFF` | `#1D6F69` |
| Nord | `#E0E5ED` | `#C0C5CD` | `#B5B9C1` | `#000000` | `#97C1C0` |
| Tokyo Night | `#B4BBDB` | `#9BA0B9` | `#9196A9` | `#000000` | `#7DCFFF` |
| Tokyo Night Storm | `#C9CEE5` | `#ABB0C7` | `#A0A5B8` | `#000000` | `#73DACA` |
| Tokyo Night Light | `#2A3048` | `#404355` | `#4A4D59` | `#FFFFFF` | `#0F4B6E` |
| Catppuccin Mocha | `#CDD6F4` | `#A1A7C2` | `#989DB1` | `#000000` | `#89DCEB` |
| Catppuccin Macchiato | `#CAD3F5` | `#AAB1CC` | `#A1A6BB` | `#000000` | `#91D7E3` |
| Catppuccin Frappé | `#DBE2F9` | `#BBC1D8` | `#B1B6C9` | `#000000` | `#99D1DB` |
| Catppuccin Latte | `#3E4056` | `#515363` | `#5C5D68` | `#FFFFFF` | `#10686D` |
| Gruvbox Dark | `#EBDBB2` | `#BBAF90` | `#ACA590` | `#000000` | `#8EC07C` |
| Gruvbox Light | `#3C3836` | `#575349` | `#615D50` | `#FFFFFF` | `#8F3F71` |
| Night Owl | `#D6DEEB` | `#9FAAB8` | `#8793A1` | `#000000` | `#7FDBCA` |
| Light Owl | `#403F53` | `#5A5967` | `#65646D` | `#FFFFFF` | `#067354` |
| Material | `#EEFFFF` | `#BACACB` | `#A6B4B6` | `#000000` | `#80CBC4` |
| Material Palenight | `#D0D3E4` | `#B1B5C8` | `#A7AABA` | `#000000` | `#89DDFF` |
| Material Darker | `#EEFFFF` | `#B9C5C5` | `#9AA4A4` | `#000000` | `#80CBC4` |
| Material Ocean | `#BABED8` | `#9497AC` | `#8A8D9D` | `#000000` | `#80CBC4` |
| Material Lighter | `#3A4B54` | `#505D63` | `#5D666A` | `#FFFFFF` | `#256F74` |
| Ayu Dark | `#BFBDB6` | `#989893` | `#8D8D8C` | `#000000` | `#E6B450` |
| Ayu Light | `#45494C` | `#585B5E` | `#636568` | `#FFFFFF` | `#895B00` |
| Ayu Mirage | `#CECCC4` | `#AFAFAB` | `#A3A4A4` | `#000000` | `#FFCC66` |
| Cobalt2 | `#FFFFFF` | `#C3CAD0` | `#A6B1B8` | `#000000` | `#FF9D00` |
| SynthWave '84 | `#F0EFF1` | `#BBBAC0` | `#A09EA6` | `#000000` | `#FF7EDB` |
| Aubergine | `#EEEEEC` | `#BDB3B8` | `#A0919A` | `#000000` | `#AE81A9` |
| Rosé Pine | `#E0DEF4` | `#ACAABE` | `#9896A7` | `#000000` | `#C4A7E7` |
| Rosé Pine Moon | `#E0DEF4` | `#AFADC3` | `#9F9EB0` | `#000000` | `#C4A7E7` |
| Rosé Pine Dawn | `#464261` | `#59556A` | `#64606E` | `#FFFFFF` | `#6C5B7F` |
| Everforest Dark | `#E8E1D3` | `#C7C2B5` | `#B9B7AD` | `#000000` | `#8AC1B9` |
| Everforest Light | `#404A4F` | `#555C5D` | `#626563` | `#FFFFFF` | `#247154` |
| Kanagawa Wave | `#DCD7BA` | `#ABA794` | `#9F9C90` | `#000000` | `#7AA89F` |
| Kanagawa Dragon | `#C5C9C5` | `#9D9F9D` | `#929491` | `#000000` | `#8EA4A2` |
| Kanagawa Lotus | `#3E3E4A` | `#525152` | `#5D5B55` | `#FFFFFF` | `#46605C` |
| Horizon | `#D5D8DA` | `#A5A8AB` | `#929598` | `#000000` | `#BB7CDC` |
| Horizon Bright | `#06060C` | `#464346` | `#635F61` | `#FFFFFF` | `#794E90` |
| Andromeda | `#D5CED9` | `#B1ADB7` | `#A5A2AA` | `#000000` | `#7CB7FF` |
| Poimandres | `#BEC3DB` | `#A3A8BC` | `#999DAD` | `#000000` | `#ADD7FF` |
| Poimandres Storm | `#CED2E4` | `#B0B4C6` | `#A5A9B8` | `#000000` | `#ADD7FF` |
| Vesper | `#FFFFFF` | `#C1C1C1` | `#9D9D9D` | `#000000` | `#FFC799` |
| Min Dark | `#C1C1C1` | `#A5A5A5` | `#9A9A9A` | `#000000` | `#B392F0` |
| Min Light | `#212121` | `#5B5B5B` | `#686868` | `#FFFFFF` | `#7F55AA` |
| Darcula | `#CCCCCC` | `#A8A8A8` | `#9D9D9D` | `#000000` | `#FFC66D` |

</details>

<details><summary>테두리와 구분선 / Borders</summary>

| 테마 / Theme | 카드<br>CardBorder | 창 틀<br>ShellBorder | 입력창<br>InputBorder | 구분선<br>Divider | 출력 안내선<br>OutputGuide |
| --- | --- | --- | --- | --- | --- |
| Dark | `#2B3137` | `#20252A` | `#63676C` | `#1D2227` | `#22272C` |
| Light | `#D7D9DC` | `#E4E5E7` | `#848587` | `#E7E9EA` | `#E2E4E5` |
| Plum Pink | `#4A4252` | `#3A3243` | `#746E7A` | `#362E3E` | `#3D3545` |
| Mono Light | `#CECECE` | `#DEDEDE` | `#8C8C8C` | `#E2E2E2` | `#DBDBDB` |
| Warm Ivory | `#CFCBC4` | `#DCD9D2` | `#8A8783` | `#E0DDD6` | `#DAD7D0` |
| VS Code Dark+ | `#464646` | `#393939` | `#777777` | `#363636` | `#3B3B3B` |
| VS Code Light+ | `#C7C7C7` | `#D9D9D9` | `#8B8B8B` | `#DEDEDE` | `#D6D6D6` |
| VS Code Dark Modern | `#454545` | `#393939` | `#787878` | `#353535` | `#3B3B3B` |
| VS Code Light Modern | `#D4D4D4` | `#E2E2E2` | `#8D8D8D` | `#E6E6E6` | `#E0E0E0` |
| VS Code Quiet Light | `#CACACA` | `#D8D8D8` | `#868686` | `#DCDCDC` | `#D6D6D6` |
| VS Code Abyss | `#162740` | `#0F1F33` | `#596577` | `#0D1C2F` | `#102035` |
| VS Code Kimbie Dark | `#493B29` | `#3D3021` | `#7B7164` | `#392D1E` | `#3E3222` |
| VS Code Red | `#633737` | `#562525` | `#8A6868` | `#522020` | `#582828` |
| VS Code Tomorrow Night Blue | `#385477` | `#26456B` | `#6C819B` | `#214068` | `#29476D` |
| Dracula | `#56575F` | `#474952` | `#85868C` | `#43454E` | `#494B54` |
| Monokai | `#555650` | `#464741` | `#82837F` | `#42433D` | `#484943` |
| Monokai Dimmed | `#434343` | `#373837` | `#767676` | `#343434` | `#393939` |
| Atom One Dark | `#454953` | `#3C4049` | `#7F8289` | `#393D46` | `#3D414A` |
| Atom One Light | `#CFD0D2` | `#DDDDDE` | `#898A8B` | `#E1E1E2` | `#DBDBDD` |
| One Dark Pro | `#454953` | `#3C4049` | `#7F8289` | `#393D46` | `#3D414A` |
| One Dark Pro Darker | `#41464E` | `#373C44` | `#7A7E83` | `#353941` | `#393D45` |
| GitHub Dark | `#363B42` | `#292E34` | `#676B70` | `#252A30` | `#2B3036` |
| GitHub Light | `#CFD0D1` | `#DEDFE0` | `#8C8C8D` | `#E3E3E4` | `#DCDDDE` |
| GitHub Dark Dimmed | `#414750` | `#373D45` | `#7A7E84` | `#343A42` | `#383F46` |
| Solarized Dark | `#20454E` | `#163D46` | `#667F86` | `#133A44` | `#183E47` |
| Solarized Light | `#DCDBCE` | `#E6E4D5` | `#898980` | `#E9E6D7` | `#E5E2D4` |
| Nord | `#535965` | `#484E59` | `#8A8E96` | `#444A56` | `#494F5B` |
| Tokyo Night | `#393C4D` | `#2F3240` | `#70727F` | `#2D2E3D` | `#313342` |
| Tokyo Night Storm | `#41465D` | `#383D52` | `#7B7F8F` | `#353A4F` | `#393E54` |
| Tokyo Night Light | `#B2B4BE` | `#BDBFC7` | `#717279` | `#C0C2CA` | `#BBBDC6` |
| Catppuccin Mocha | `#44465A` | `#383A4C` | `#757785` | `#353648` | `#3A3B4E` |
| Catppuccin Macchiato | `#494D63` | `#3D4156` | `#7C7F8F` | `#3A3D52` | `#3F4358` |
| Catppuccin Frappé | `#51566C` | `#464B60` | `#8B8E9D` | `#44485D` | `#484D62` |
| Catppuccin Latte | `#CBCDD6` | `#D7D9E0` | `#83848A` | `#DADCE3` | `#D5D7DF` |
| Gruvbox Dark | `#534F46` | `#45433D` | `#84817A` | `#413F3A` | `#47453E` |
| Gruvbox Light | `#D1C8A7` | `#DED5B1` | `#8A846E` | `#E2D9B4` | `#DCD3B0` |
| Night Owl | `#304252` | `#213444` | `#62707C` | `#1D3040` | `#233646` |
| Light Owl | `#D2D2D6` | `#DFDFE2` | `#8B8B8E` | `#E3E3E5` | `#DDDDE0` |
| Material | `#525F64` | `#445156` | `#848D90` | `#404D52` | `#465358` |
| Material Palenight | `#44495D` | `#3C4053` | `#808491` | `#393E51` | `#3D4155` |
| Material Darker | `#4E5252` | `#404242` | `#7A7D7D` | `#3C3E3E` | `#424545` |
| Material Ocean | `#353744` | `#292B36` | `#686A74` | `#252733` | `#2A2D38` |
| Material Lighter | `#D5DBDE` | `#E1E5E7` | `#878B8D` | `#E4E8E9` | `#DFE4E6` |
| Ayu Dark | `#333438` | `#26282C` | `#68696C` | `#222529` | `#282A2E` |
| Ayu Light | `#D6D8D9` | `#E1E2E4` | `#898A8B` | `#E4E5E7` | `#DFE1E2` |
| Ayu Mirage | `#454950` | `#393D46` | `#797C81` | `#353A43` | `#3B3F47` |
| Cobalt2 | `#4C6171` | `#3C5364` | `#81909B` | `#374F61` | `#3E5566` |
| SynthWave '84 | `#52505E` | `#444251` | `#7F7E88` | `#403E4D` | `#464453` |
| Aubergine | `#5A3C50` | `#4C2C42` | `#826B7B` | `#49283E` | `#4E2E44` |
| Rosé Pine | `#454352` | `#373543` | `#72717C` | `#33313F` | `#393745` |
| Rosé Pine Moon | `#4D4B60` | `#3F3D52` | `#7C7A8A` | `#3C3A4F` | `#413F54` |
| Rosé Pine Dawn | `#D6D0D3` | `#E2DCDC` | `#8A8688` | `#E5DFDE` | `#E0DADA` |
| Everforest Dark | `#525553` | `#464B4C` | `#8B8D8C` | `#434849` | `#484C4D` |
| Everforest Light | `#DAD7CA` | `#E5E1D2` | `#8A8980` | `#E8E4D4` | `#E3E0D1` |
| Kanagawa Wave | `#494748` | `#3B3B3E` | `#7A7879` | `#38373B` | `#3D3C3F` |
| Kanagawa Dragon | `#3E3D3C` | `#323130` | `#706F6E` | `#2E2D2D` | `#343332` |
| Kanagawa Lotus | `#CFCBA9` | `#DAD5AF` | `#83806B` | `#DDD8B1` | `#D9D4AE` |
| Horizon | `#45474E` | `#383A41` | `#75777C` | `#34363D` | `#3A3C43` |
| Horizon Bright | `#C7BDBC` | `#D8CDCB` | `#898282` | `#DDD2D0` | `#D5CBC9` |
| Andromeda | `#4A4B54` | `#3E3F48` | `#7D7E84` | `#3A3C44` | `#3F4149` |
| Poimandres | `#3A3D4C` | `#303341` | `#72757F` | `#2D303D` | `#313542` |
| Poimandres Storm | `#414758` | `#383E4E` | `#7D818C` | `#363C4A` | `#3A404F` |
| Vesper | `#454545` | `#343434` | `#6D6D6D` | `#2F2F2F` | `#363636` |
| Min Dark | `#363636` | `#2F2F2F` | `#747474` | `#2D2D2D` | `#303030` |
| Min Light | `#CECECE` | `#DEDEDE` | `#8C8C8C` | `#E2E2E2` | `#DBDBDB` |
| Darcula | `#494949` | `#3D3D3D` | `#7C7C7C` | `#3A3A3A` | `#3F3F3F` |

</details>

<details><summary>버튼, 그라데이션, 선택 / Buttons and selection</summary>

| 테마 / Theme | 시작<br>GradientStart | 끝<br>GradientEnd | hover 시작<br>GradientHoverStart | hover 끝<br>GradientHoverEnd | 체크·토글<br>ControlAccentFill | 선택 배경<br>SelectionBg | 선택 hover<br>SelectionBgHover |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Dark | `#2E7CD6` | `#14A79C` | `#3F86D9` | `#27AEA4` | `#2E7CD6` | `#121F2D` | `#132334` |
| Light | `#2570C8` | `#0B7C72` | `#2267B8` | `#0A7269` | `#2570C8` | `#D5DFEB` | `#CDDAE9` |
| Plum Pink | `#AE72FF` | `#FF509D` | `#B47DFF` | `#FF5EA5` | `#AE72FF` | `#2B1C3C` | `#301F44` |
| Mono Light | `#171717` | `#555555` | `#151515` | `#4E4E4E` | `#171717` | `#E4E4E4` | `#DCDCDC` |
| Warm Ivory | `#B54F2B` | `#914120` | `#A74928` | `#853C1D` | `#B54F2B` | `#ECE1D8` | `#EADBD1` |
| VS Code Dark+ | `#569CD6` | `#4EC9B0` | `#64A4D9` | `#5CCDB6` | `#569CD6` | `#242F38` | `#26333E` |
| VS Code Light+ | `#0450A4` | `#008476` | `#044B98` | `#007A6D` | `#0450A4` | `#E3E9F0` | `#DAE3ED` |
| VS Code Dark Modern | `#4DAAFC` | `#4EC9B0` | `#5BB1FC` | `#5CCDB6` | `#4DAAFC` | `#222F3A` | `#243442` |
| VS Code Light Modern | `#005EB6` | `#008376` | `#0057A9` | `#007A6D` | `#005EB6` | `#E2EAF1` | `#D9E4EF` |
| VS Code Quiet Light | `#705697` | `#4B69C6` | `#674F8B` | `#4561B6` | `#705697` | `#E2E0E5` | `#DDDAE2` |
| VS Code Abyss | `#80BAFF` | `#99FFFF` | `#8AC0FF` | `#A1FFFF` | `#80BAFF` | `#0F1F31` | `#142539` |
| VS Code Kimbie Dark | `#F79A32` | `#F06431` | `#F8A242` | `#F17041` | `#F79A32` | `#382612` | `#402B13` |
| VS Code Red | `#FF6262` | `#FEC758` | `#FF6F6F` | `#FECB65` | `#FF6262` | `#510F0F` | `#581212` |
| VS Code Tomorrow Night Blue | `#BBDAFF` | `#99FFFF` | `#C0DDFF` | `#A1FFFF` | `#BBDAFF` | `#1A3960` | `#203F66` |
| Dracula | `#BD93F9` | `#8BE9FD` | `#C29CF9` | `#94EBFD` | `#BD93F9` | `#3C364F` | `#413A56` |
| Monokai | `#F92672` | `#AE81FF` | `#F9377D` | `#B48BFF` | `#F92672` | `#3C2227` | `#44222A` |
| Monokai Dimmed | `#CE6700` | `#9872A2` | `#D27314` | `#A07DA9` | `#CE6700` | `#322416` | `#382715` |
| Atom One Dark | `#61AFEF` | `#56B6C2` | `#6EB5F0` | `#64BCC7` | `#61AFEF` | `#2B3B4A` | `#2D4051` |
| Atom One Light | `#3B6EDF` | `#017CB1` | `#3767D1` | `#0174A6` | `#3B6EDF` | `#E3E7F2` | `#DCE2F2` |
| One Dark Pro | `#61AFEF` | `#56B6C2` | `#6EB5F0` | `#64BCC7` | `#61AFEF` | `#2B3B4A` | `#2D4051` |
| One Dark Pro Darker | `#61AFEF` | `#56B6C2` | `#6EB5F0` | `#64BCC7` | `#61AFEF` | `#283645` | `#2A3B4C` |
| GitHub Dark | `#58A6FF` | `#BC8CFF` | `#65ADFF` | `#C195FF` | `#58A6FF` | `#152231` | `#182739` |
| GitHub Light | `#0969DA` | `#8250DF` | `#0861C9` | `#784ACD` | `#0969DA` | `#E3EBF5` | `#DAE6F4` |
| GitHub Dark Dimmed | `#539BF5` | `#B083F0` | `#61A3F6` | `#B68DF1` | `#539BF5` | `#253447` | `#27384E` |
| Solarized Dark | `#268BD2` | `#2AA198` | `#3794D6` | `#3BA9A0` | `#268BD2` | `#07374B` | `#083B51` |
| Solarized Light | `#2179B7` | `#21827B` | `#1F71AB` | `#1F7973` | `#2179B7` | `#E3E6DC` | `#DBE2DC` |
| Nord | `#88C0D0` | `#8FBCBB` | `#92C5D4` | `#98C1C0` | `#88C0D0` | `#394752` | `#3C4C57` |
| Tokyo Night | `#7AA2F7` | `#7DCFFF` | `#85A9F8` | `#87D3FF` | `#7AA2F7` | `#242A3E` | `#272F45` |
| Tokyo Night Storm | `#7AA2F7` | `#73DACA` | `#85A9F8` | `#7EDDCE` | `#7AA2F7` | `#2E3753` | `#313B5A` |
| Tokyo Night Light | `#34548A` | `#0F4B6E` | `#304D7F` | `#0E4565` | `#34548A` | `#C0C3CE` | `#BABECB` |
| Catppuccin Mocha | `#CBA6F7` | `#89DCEB` | `#CFADF8` | `#92DFED` | `#CBA6F7` | `#322D44` | `#38324B` |
| Catppuccin Macchiato | `#C6A0F6` | `#91D7E3` | `#CBA8F7` | `#9ADAE5` | `#C6A0F6` | `#38354F` | `#3E3956` |
| Catppuccin Frappé | `#CA9EE6` | `#99D1DB` | `#CEA6E8` | `#A1D5DE` | `#CA9EE6` | `#45415A` | `#4A4560` |
| Catppuccin Latte | `#8638EC` | `#158187` | `#7D34DC` | `#13797E` | `#8638EC` | `#DEDAED` | `#DBD4ED` |
| Gruvbox Dark | `#FABD2F` | `#8EC07C` | `#FAC240` | `#97C586` | `#FABD2F` | `#3D3524` | `#453A24` |
| Gruvbox Light | `#AF3A03` | `#8F3F71` | `#A13503` | `#843A68` | `#AF3A03` | `#ECDAB1` | `#EAD4AA` |
| Night Owl | `#82AAFF` | `#7FDBCA` | `#8CB1FF` | `#89DECE` | `#82AAFF` | `#12273F` | `#162C47` |
| Light Owl | `#4572CF` | `#078562` | `#406AC0` | `#067C5B` | `#4572CF` | `#E4E8F1` | `#DEE3F0` |
| Material | `#82AAFF` | `#80CBC4` | `#8CB1FF` | `#8ACFC9` | `#82AAFF` | `#324255` | `#35465C` |
| Material Palenight | `#C792EA` | `#89DDFF` | `#CB9BEC` | `#92E0FF` | `#C792EA` | `#3C3851` | `#423C57` |
| Material Darker | `#82AAFF` | `#80CBC4` | `#8CB1FF` | `#8ACFC9` | `#82AAFF` | `#2C323F` | `#2F3747` |
| Material Ocean | `#82AAFF` | `#80CBC4` | `#8CB1FF` | `#8ACFC9` | `#82AAFF` | `#1B2232` | `#1F273A` |
| Material Lighter | `#5875A6` | `#2A8086` | `#526D9B` | `#28787D` | `#5875A6` | `#E4E8ED` | `#DEE3EB` |
| Ayu Dark | `#E6B450` | `#F07178` | `#E8BA5E` | `#F17C83` | `#E6B450` | `#242019` | `#2C261B` |
| Ayu Light | `#9F6A00` | `#B95757` | `#946200` | `#AC5151` | `#9F6A00` | `#EBE6DD` | `#E9E1D3` |
| Ayu Mirage | `#FFCC66` | `#F28779` | `#FFD072` | `#F39184` | `#FFCC66` | `#363430` | `#3E3A32` |
| Cobalt2 | `#FFC600` | `#FF9D00` | `#FFCB14` | `#FFA514` | `#FFC600` | `#324037` | `#3A4535` |
| SynthWave '84 | `#FF7EDB` | `#F97E72` | `#FF88DE` | `#F9887D` | `#FF7EDB` | `#3F2B45` | `#472E4B` |
| Aubergine | `#E95420` | `#AD7FA8` | `#EB6232` | `#B489AF` | `#E95420` | `#40121F` | `#47151F` |
| Rosé Pine | `#EBBCBA` | `#C4A7E7` | `#EDC1C0` | `#C9AEE9` | `#EBBCBA` | `#302832` | `#372E37` |
| Rosé Pine Moon | `#EA9A97` | `#C4A7E7` | `#ECA29F` | `#C9AEE9` | `#EA9A97` | `#3C2E3D` | `#433241` |
| Rosé Pine Dawn | `#A46360` | `#806D96` | `#995C59` | `#78658C` | `#A46360` | `#EEDFDB` | `#EDD9D5` |
| Everforest Dark | `#A7C080` | `#7FBBB3` | `#AEC58A` | `#89C0B9` | `#A7C080` | `#3C4640` | `#404B43` |
| Everforest Light | `#6D7C01` | `#298361` | `#667401` | `#277A5B` | `#6D7C01` | `#EAE7C9` | `#E5E4BF` |
| Kanagawa Wave | `#7E9CD8` | `#7AA89F` | `#88A4DB` | `#85AFA7` | `#7E9CD8` | `#2B303F` | `#2E3445` |
| Kanagawa Dragon | `#8BA4B0` | `#8EA4A2` | `#94ABB6` | `#97ABA9` | `#8BA4B0` | `#26282A` | `#2A2D2F` |
| Kanagawa Lotus | `#4D699B` | `#597B75` | `#47618F` | `#52716C` | `#4D699B` | `#DDD9B5` | `#D7D4B4` |
| Horizon | `#E95678` | `#B877DB` | `#EB6483` | `#BE82DE` | `#E95678` | `#34222D` | `#3B2430` |
| Horizon Bright | `#C64966` | `#945FB0` | `#B94460` | `#8A59A5` | `#C64966` | `#F2DADA` | `#F2D3D5` |
| Andromeda | `#00E8C6` | `#7CB7FF` | `#14EACB` | `#86BDFF` | `#00E8C6` | `#1A393B` | `#194041` |
| Poimandres | `#5DE4C7` | `#ADD7FF` | `#6AE6CB` | `#B4DAFF` | `#5DE4C7` | `#1F3236` | `#21393C` |
| Poimandres Storm | `#5DE4C7` | `#ADD7FF` | `#6AE6CB` | `#B4DAFF` | `#5DE4C7` | `#273C41` | `#294346` |
| Vesper | `#FFC799` | `#FF8080` | `#FFCBA1` | `#FF8A8A` | `#FFC799` | `#2B241F` | `#332B24` |
| Min Dark | `#79B8FF` | `#B392F0` | `#84BEFF` | `#B99BF1` | `#79B8FF` | `#262E36` | `#29343E` |
| Min Light | `#5E66E6` | `#8F5EBE` | `#5760D7` | `#8558B2` | `#5E66E6` | `#EBEBF7` | `#E6E6F7` |
| Darcula | `#CC8242` | `#FFC66D` | `#D08C51` | `#FFCB79` | `#CC8242` | `#3B2F25` | `#413226` |

</details>

<details><summary>강조와 상태 / Accents and status</summary>

| 테마 / Theme | 주 강조<br>AccentBlue | 보조 강조<br>AccentTeal | 세 번째 강조<br>AccentViolet | 정상<br>StatusGreen | 대기·재시도<br>StatusAmber | 실패<br>StatusRed | 유휴<br>StatusIdle |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Dark | `#2BC7B5` | `#5BDCCB` | `#78A9EE` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#8D9195` |
| Light | `#0A6A62` | `#096A62` | `#1F5FAA` | `#156C46` | `#815600` | `#B91E29` | `#5C5F65` |
| Plum Pink | `#AE72FF` | `#FF509D` | `#E695FF` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#9D94A2` |
| Mono Light | `#171717` | `#555555` | `#454545` | `#166F48` | `#845800` | `#BD1F2A` | `#616161` |
| Warm Ivory | `#A14626` | `#914120` | `#915137` | `#167048` | `#855900` | `#BF1F2A` | `#65615D` |
| VS Code Dark+ | `#5B9FD7` | `#4EC9B0` | `#C586C0` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#999999` |
| VS Code Light+ | `#0451A5` | `#007165` | `#A800D2` | `#17734A` | `#895C00` | `#C4202C` | `#646464` |
| VS Code Dark Modern | `#4DAAFC` | `#4EC9B0` | `#C586C0` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#9A9A9A` |
| VS Code Light Modern | `#005FB8` | `#007266` | `#7749CD` | `#17734A` | `#8A5C00` | `#C5202C` | `#656565` |
| VS Code Quiet Light | `#6E5494` | `#356D1E` | `#7A3E9D` | `#166E47` | `#845800` | `#BC1F2A` | `#606060` |
| VS Code Abyss | `#80BAFF` | `#99FFFF` | `#D778FF` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#7A8BAA` |
| VS Code Kimbie Dark | `#F79A32` | `#8AB1B0` | `#B28D8F` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#A6937D` |
| VS Code Red | `#FF6262` | `#9DF39F` | `#FEC758` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#AA9292` |
| VS Code Tomorrow Night Blue | `#BBDAFF` | `#99FFFF` | `#EBBBFF` | `#66D9A6` | `#F6C76A` | `#FF838D` | `#9BAABC` |
| Dracula | `#BE95F9` | `#8BE9FD` | `#FF7AC6` | `#66D9A6` | `#F6C76A` | `#FF838D` | `#A8A9AA` |
| Monokai | `#FB76A6` | `#B68DFF` | `#66D9EF` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#A2A39D` |
| Monokai Dimmed | `#D67F28` | `#A989B1` | `#7397BD` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#939493` |
| Atom One Dark | `#61AFEF` | `#56B6C2` | `#D191E3` | `#66D9A6` | `#F6C76A` | `#FF838D` | `#A5A9B0` |
| Atom One Light | `#3360C2` | `#016B99` | `#A626A4` | `#17734A` | `#895C00` | `#C4202C` | `#646467` |
| One Dark Pro | `#61AFEF` | `#56B6C2` | `#D191E3` | `#66D9A6` | `#F6C76A` | `#FF838D` | `#A5A9B0` |
| One Dark Pro Darker | `#61AFEF` | `#56B6C2` | `#CD89E1` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#9EA3AA` |
| GitHub Dark | `#58A6FF` | `#3FB950` | `#BC8CFF` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#878D93` |
| GitHub Light | `#0963CE` | `#187633` | `#784ACE` | `#17754C` | `#8C5D00` | `#C7212C` | `#646769` |
| GitHub Dark Dimmed | `#5EA2F6` | `#62B165` | `#B68CF1` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#99A0A7` |
| Solarized Dark | `#58A6DC` | `#49AFA7` | `#979AD5` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#91A2A5` |
| Solarized Light | `#1C689D` | `#1D6F69` | `#595DA1` | `#167149` | `#875A00` | `#C2202B` | `#5F6563` |
| Nord | `#8BC1D1` | `#97C1C0` | `#CBB1C6` | `#66D9A6` | `#F6C76A` | `#FF9EA6` | `#B5B9C1` |
| Tokyo Night | `#7AA2F7` | `#7DCFFF` | `#BB9AF7` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#9196A9` |
| Tokyo Night Storm | `#7EA5F7` | `#73DACA` | `#BB9AF7` | `#66D9A6` | `#F6C76A` | `#FF7E88` | `#A0A5B8` |
| Tokyo Night Light | `#304D7F` | `#0F4B6E` | `#554672` | `#125939` | `#6A4700` | `#981922` | `#4A4D59` |
| Catppuccin Mocha | `#CBA6F7` | `#89DCEB` | `#F5C2E7` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#989DB1` |
| Catppuccin Macchiato | `#C6A0F6` | `#91D7E3` | `#F5BDE6` | `#66D9A6` | `#F6C76A` | `#FF808A` | `#A1A6BB` |
| Catppuccin Frappé | `#CFA8E8` | `#99D1DB` | `#F4B8E4` | `#66D9A6` | `#F6C76A` | `#FF9BA3` | `#B1B6C9` |
| Catppuccin Latte | `#7933D5` | `#10686D` | `#8B4679` | `#156B45` | `#805600` | `#B81E29` | `#5C5D68` |
| Gruvbox Dark | `#FABD2F` | `#8EC07C` | `#D792A5` | `#66D9A6` | `#F6C76A` | `#FF7C86` | `#ACA590` |
| Gruvbox Light | `#A73703` | `#37674A` | `#8F3F71` | `#156B45` | `#7F5500` | `#B61E28` | `#615D50` |
| Night Owl | `#82AAFF` | `#7FDBCA` | `#C792EA` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#8793A1` |
| Light Owl | `#3C63B3` | `#067354` | `#8C45B2` | `#17734A` | `#8A5C00` | `#C5202C` | `#65646D` |
| Material | `#8CB1FF` | `#80CBC4` | `#CEA0ED` | `#66D9A6` | `#F6C76A` | `#FF929B` | `#A6B4B6` |
| Material Palenight | `#C997EB` | `#89DDFF` | `#F38E94` | `#66D9A6` | `#F6C76A` | `#FF8791` | `#A7AABA` |
| Material Darker | `#82AAFF` | `#80CBC4` | `#C792EA` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#9AA4A4` |
| Material Ocean | `#82AAFF` | `#80CBC4` | `#C792EA` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#8A8D9D` |
| Material Lighter | `#4C6691` | `#256F74` | `#9039C9` | `#17734A` | `#8A5C00` | `#C5202C` | `#5D666A` |
| Ayu Dark | `#E6B450` | `#39BAE6` | `#D2A6FF` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#8D8D8C` |
| Ayu Light | `#895B00` | `#266999` | `#765893` | `#17734A` | `#895C00` | `#C4202C` | `#636568` |
| Ayu Mirage | `#FFCC66` | `#73D0FF` | `#D4BFFF` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#A3A4A4` |
| Cobalt2 | `#FFC600` | `#02BCFF` | `#FF9D00` | `#66D9A6` | `#F6C76A` | `#FF8F98` | `#A6B1B8` |
| SynthWave '84 | `#FF7EDB` | `#36F9F6` | `#B893CE` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#A09EA6` |
| Aubergine | `#EB6738` | `#AE81A9` | `#729FCF` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#A0919A` |
| Rosé Pine | `#EBBCBA` | `#9CCFD8` | `#C4A7E7` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#9896A7` |
| Rosé Pine Moon | `#EA9A97` | `#9CCFD8` | `#C4A7E7` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#9F9EB0` |
| Rosé Pine Dawn | `#895351` | `#3D6870` | `#6C5B7F` | `#166F48` | `#855900` | `#BE1F2A` | `#64606E` |
| Everforest Dark | `#A7C080` | `#8AC1B9` | `#DCA8C1` | `#66D9A6` | `#F6C76A` | `#FF9AA2` | `#B9B7AD` |
| Everforest Light | `#5E6B01` | `#247154` | `#994880` | `#17734A` | `#895C00` | `#C4202C` | `#626563` |
| Kanagawa Wave | `#7E9CD8` | `#7AA89F` | `#A694C3` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#9F9C90` |
| Kanagawa Dragon | `#8BA4B0` | `#8EA4A2` | `#8A93A8` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#929491` |
| Kanagawa Lotus | `#435B87` | `#46605C` | `#624C83` | `#156843` | `#7C5300` | `#B21D28` | `#5D5B55` |
| Horizon | `#EC6A88` | `#26BBD9` | `#EE64AC` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#929598` |
| Horizon Bright | `#A33C54` | `#15697A` | `#99406F` | `#166D46` | `#825700` | `#BB1F29` | `#635F61` |
| Andromeda | `#00E8C6` | `#7CB7FF` | `#FF6DCE` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#A5A2AA` |
| Poimandres | `#5DE4C7` | `#ADD7FF` | `#F087BD` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#999DAD` |
| Poimandres Storm | `#5DE4C7` | `#ADD7FF` | `#F088BE` | `#66D9A6` | `#F6C76A` | `#FF848E` | `#A5A9B8` |
| Vesper | `#FFC799` | `#99FFE4` | `#FF8080` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#9D9D9D` |
| Min Dark | `#79B8FF` | `#FFAB70` | `#B392F0` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#9A9A9A` |
| Min Light | `#545BCE` | `#2F745D` | `#7F55AA` | `#18774C` | `#8D5F00` | `#CA212D` | `#686868` |
| Darcula | `#D18E54` | `#7EA1C4` | `#AF93BE` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#9D9D9D` |

</details>

## 터미널 ANSI 색 / Terminal ANSI colors

원본 팔레트 값입니다. *기울임*은 터미널 배경과의 대비가 3:1보다 낮아, 그 배경 위 글자로 쓰일 때 화면에서만 밝기가 보정되는 색입니다. / Upstream values. *Italic* marks colors below 3:1 on the terminal background, which are lifted only while painting text.

<details><summary>일반색 0–7 / Normal</summary>

| 테마 / Theme | 검정 0 | 빨강 1 | 초록 2 | 노랑 3 | 파랑 4 | 자홍 5 | 청록 6 | 흰색 7 |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Dark | *`#111827`* | `#FF6B7A` | `#66D9A6` | `#F6C76A` | `#72A7FF` | `#C792EA` | `#6EE7D8` | `#D7E2F0` |
| Light | `#000000` | `#CD3131` | `#008000` | `#795E26` | `#0451A5` | `#BC05BC` | `#0598BC` | `#555555` |
| Plum Pink | *`#251930`* | `#FF7189` | `#66DFAD` | `#FFC86A` | `#91A6FF` | `#F77BDC` | `#67D9F0` | `#EADDF2` |
| Mono Light | `#000000` | `#CD3131` | `#008000` | `#795E26` | `#0451A5` | `#BC05BC` | `#0598BC` | `#555555` |
| Warm Ivory | `#302B26` | `#B63830` | `#367044` | `#865811` | `#315E99` | `#884A78` | `#176B70` | `#635B52` |
| VS Code Dark+ | *`#000000`* | `#CD3131` | `#0DBC79` | `#E5E510` | `#2472C8` | `#BC3FBC` | `#11A8CD` | `#E5E5E5` |
| VS Code Light+ | `#000000` | `#CD3131` | `#008000` | `#795E26` | `#0451A5` | `#BC05BC` | `#0598BC` | `#555555` |
| VS Code Dark Modern | *`#000000`* | `#CD3131` | `#0DBC79` | `#E5E510` | `#2472C8` | `#BC3FBC` | `#11A8CD` | `#E5E5E5` |
| VS Code Light Modern | `#000000` | `#CD3131` | `#008000` | `#795E26` | `#0451A5` | `#BC05BC` | `#0598BC` | `#555555` |
| VS Code Quiet Light | `#000000` | `#CD3131` | `#008000` | `#795E26` | `#0451A5` | `#BC05BC` | `#0598BC` | `#555555` |
| VS Code Abyss | *`#111111`* | `#FF9DA4` | `#D1F1A9` | `#FFEEAD` | `#BBDAFF` | `#EBBBFF` | `#99FFFF` | `#CCCCCC` |
| VS Code Kimbie Dark | *`#000000`* | `#CD3131` | `#0DBC79` | `#E5E510` | `#2472C8` | `#BC3FBC` | `#11A8CD` | `#E5E5E5` |
| VS Code Red | *`#000000`* | `#CD3131` | `#0DBC79` | `#E5E510` | `#2472C8` | `#BC3FBC` | `#11A8CD` | `#E5E5E5` |
| VS Code Tomorrow Night Blue | *`#111111`* | `#FF9DA4` | `#D1F1A9` | `#FFEEAD` | `#BBDAFF` | `#EBBBFF` | `#99FFFF` | `#CCCCCC` |
| Dracula | *`#21222C`* | `#FF5555` | `#50FA7B` | `#F1FA8C` | `#BD93F9` | `#FF79C6` | `#8BE9FD` | `#F8F8F2` |
| Monokai | *`#333333`* | *`#C4265E`* | `#86B42B` | `#B3B42B` | `#6A7EC8` | `#8C6BC8` | `#56ADBC` | `#E3E3DD` |
| Monokai Dimmed | *`#1E1E1E`* | `#C7444A` | `#98A64A` | `#D0B344` | `#6089B4` | `#9872A2` | `#5C9A9A` | `#C5C8C6` |
| Atom One Dark | *`#1E2127`* | `#E06C75` | `#98C379` | `#E5C07B` | `#61AFEF` | `#C678DD` | `#56B6C2` | `#ABB2BF` |
| Atom One Light | `#383A42` | `#E45649` | `#50A14F` | `#C18401` | `#4078F2` | `#A626A4` | `#0184BC` | *`#A0A1A7`* |
| One Dark Pro | *`#3F4451`* | `#E05561` | `#8CC265` | `#D18F52` | `#4AA5F0` | `#C162DE` | `#42B3C2` | `#D7DAE0` |
| One Dark Pro Darker | *`#3F4451`* | `#E05561` | `#8CC265` | `#D18F52` | `#4AA5F0` | `#C162DE` | `#42B3C2` | `#D7DAE0` |
| GitHub Dark | *`#484F58`* | `#FF7B72` | `#3FB950` | `#D29922` | `#58A6FF` | `#BC8CFF` | `#39C5CF` | `#B1BAC4` |
| GitHub Light | `#24292F` | `#CF222E` | `#116329` | `#4D2D00` | `#0969DA` | `#8250DF` | `#1B7C83` | `#6E7781` |
| GitHub Dark Dimmed | *`#545D68`* | `#F47067` | `#57AB5A` | `#C69026` | `#539BF5` | `#B083F0` | `#39C5CF` | `#909DAB` |
| Solarized Dark | *`#073642`* | `#DC322F` | `#859900` | `#B58900` | `#268BD2` | `#D33682` | `#2AA198` | `#EEE8D5` |
| Solarized Light | `#073642` | `#DC322F` | *`#859900`* | *`#B58900`* | `#268BD2` | `#D33682` | *`#2AA198`* | *`#EEE8D5`* |
| Nord | *`#3B4252`* | `#BF616A` | `#A3BE8C` | `#EBCB8B` | `#81A1C1` | `#B48EAD` | `#88C0D0` | `#E5E9F0` |
| Tokyo Night | *`#15161E`* | `#F7768E` | `#9ECE6A` | `#E0AF68` | `#7AA2F7` | `#BB9AF7` | `#7DCFFF` | `#A9B1D6` |
| Tokyo Night Storm | *`#15161E`* | `#F7768E` | `#9ECE6A` | `#E0AF68` | `#7AA2F7` | `#BB9AF7` | `#7DCFFF` | `#A9B1D6` |
| Tokyo Night Light | `#0F0F14` | `#8C4351` | `#485E30` | `#8F5E15` | `#34548A` | `#5A4A78` | `#0F4B6E` | *`#9699A3`* |
| Catppuccin Mocha | *`#45475A`* | `#F38BA8` | `#A6E3A1` | `#F9E2AF` | `#89B4FA` | `#F5C2E7` | `#94E2D5` | `#BAC2DE` |
| Catppuccin Macchiato | *`#494D64`* | `#ED8796` | `#A6DA95` | `#EED49F` | `#8AADF4` | `#F5BDE6` | `#8BD5CA` | `#B8C0E0` |
| Catppuccin Frappé | *`#51576D`* | `#E78284` | `#A6D189` | `#E5C890` | `#8CAAEE` | `#F4B8E4` | `#81C8BE` | `#B5BFE2` |
| Catppuccin Latte | `#5C5F77` | `#D20F39` | *`#40A02B`* | *`#DF8E1D`* | `#1E66F5` | *`#EA76CB`* | `#179299` | *`#ACB0BE`* |
| Gruvbox Dark | *`#282828`* | *`#CC241D`* | `#98971A` | `#D79921` | `#458588` | `#B16286` | `#689D6A` | `#A89984` |
| Gruvbox Light | *`#FBF1C7`* | `#CC241D` | *`#98971A`* | *`#D79921`* | `#458588` | `#B16286` | *`#689D6A`* | `#7C6F64` |
| Night Owl | *`#011627`* | `#EF5350` | `#22DA6E` | `#ADDB67` | `#82AAFF` | `#C792EA` | `#21C7A8` | `#FFFFFF` |
| Light Owl | `#403F53` | `#DE3D3B` | `#08916A` | *`#E0AF02`* | `#4876D6` | `#994CC3` | `#0C969B` | *`#90A7B2`* |
| Material | *`#263238`* | `#F07178` | `#C3E88D` | `#FFCB6B` | `#82AAFF` | `#C792EA` | `#89DDFF` | `#EEFFFF` |
| Material Palenight | *`#292D3E`* | `#F07178` | `#C3E88D` | `#FFCB6B` | `#82AAFF` | `#C792EA` | `#89DDFF` | `#A6ACCD` |
| Material Darker | *`#000000`* | `#F07178` | `#C3E88D` | `#FFCB6B` | `#82AAFF` | `#C792EA` | `#89DDFF` | `#EEFFFF` |
| Material Ocean | *`#000000`* | `#F07178` | `#C3E88D` | `#FFCB6B` | `#82AAFF` | `#C792EA` | `#89DDFF` | `#EEFFFF` |
| Material Lighter | `#000000` | `#E53935` | *`#91B859`* | *`#E2931D`* | `#6182B8` | `#9C3EDA` | *`#39ADB5`* | *`#90A4AE`* |
| Ayu Dark | *`#01060E`* | `#F07178` | `#AAD94C` | `#FFB454` | `#59C2FF` | `#D2A6FF` | `#95E6CB` | `#BFBDB6` |
| Ayu Light | `#5C6166` | *`#F07171`* | *`#86B300`* | *`#F2AE49`* | *`#399EE6`* | `#A37ACC` | *`#4CBF99`* | *`#ABB0B6`* |
| Ayu Mirage | *`#191E2A`* | `#F28779` | `#D5FF80` | `#FFD173` | `#73D0FF` | `#D4BFFF` | `#95E6CB` | `#CCCAC2` |
| Cobalt2 | *`#000000`* | `#FF0000` | `#3AD900` | `#FFC600` | `#0088FF` | `#FF628C` | `#80FCFF` | `#FFFFFF` |
| SynthWave '84 | *`#241B2F`* | `#FE4450` | `#72F1B8` | `#F97E72` | `#03EDF9` | `#FF7EDB` | `#36F9F6` | `#F0EFF1` |
| Aubergine | *`#2E3436`* | *`#CC0000`* | `#4E9A06` | `#C4A000` | *`#3465A4`* | *`#75507B`* | `#06989A` | `#D3D7CF` |
| Rosé Pine | *`#26233A`* | `#EB6F92` | `#31748F` | `#F6C177` | `#9CCFD8` | `#C4A7E7` | `#EBBCBA` | `#E0DEF4` |
| Rosé Pine Moon | *`#393552`* | `#EB6F92` | `#3E8FB0` | `#F6C177` | `#9CCFD8` | `#C4A7E7` | `#EA9A97` | `#E0DEF4` |
| Rosé Pine Dawn | *`#F2E9E1`* | `#B4637A` | `#286983` | *`#EA9D34`* | `#56949F` | `#907AA9` | *`#D7827E`* | `#575279` |
| Everforest Dark | *`#343F44`* | `#E67E80` | `#A7C080` | `#DBBC7F` | `#7FBBB3` | `#D699B6` | `#83C092` | `#D3C6AA` |
| Everforest Light | `#5C6A72` | `#F85552` | *`#8DA101`* | *`#DFA000`* | `#3A94C5` | *`#DF69BA`* | *`#35A77C`* | *`#939F91`* |
| Kanagawa Wave | *`#16161D`* | `#C34043` | `#76946A` | `#C0A36E` | `#7E9CD8` | `#957FB8` | `#6A9589` | `#C8C093` |
| Kanagawa Dragon | *`#0D0C0C`* | `#C4746E` | `#8A9A7B` | `#C4B28A` | `#8BA4B0` | `#A292A3` | `#8EA4A2` | `#C8C093` |
| Kanagawa Lotus | `#1F1F28` | `#C84053` | `#6F894E` | `#77713F` | `#4D699B` | `#B35B79` | `#597B75` | `#545464` |
| Horizon | *`#000000`* | `#E95678` | `#29D398` | `#FAB795` | `#26BBD9` | `#EE64AC` | `#59E1E3` | `#E5E5E5` |
| Horizon Bright | `#000000` | `#E95678` | *`#29D398`* | *`#FAB795`* | *`#26BBD9`* | *`#EE64AC`* | *`#59E1E3`* | `#555555` |
| Andromeda | *`#000000`* | `#EE5D43` | `#96E072` | `#FFE66D` | `#7CB7FF` | `#FF00AA` | `#00E8C6` | `#E5E5E5` |
| Poimandres | *`#1B1E28`* | `#D0679D` | `#5DE4C7` | `#FFFAC2` | `#89DDFF` | `#F087BD` | `#89DDFF` | `#FFFFFF` |
| Poimandres Storm | *`#252B37`* | `#D0679D` | `#5DE4C7` | `#FFFAC2` | `#89DDFF` | `#F087BD` | `#89DDFF` | `#FFFFFF` |
| Vesper | *`#000000`* | `#CD3131` | `#0DBC79` | `#E5E510` | `#2472C8` | `#BC3FBC` | `#11A8CD` | `#E5E5E5` |
| Min Dark | *`#000000`* | `#CD3131` | `#0DBC79` | `#E5E510` | `#2472C8` | `#BC3FBC` | `#11A8CD` | `#E5E5E5` |
| Min Light | `#333333` | `#D32F2F` | *`#77CC00`* | *`#F29718`* | *`#E0E0E0`* | `#9966CC` | *`#4DBF99`* | *`#C7C7C7`* |
| Darcula | *`#000000`* | `#CD3131` | `#0DBC79` | `#E5E510` | `#2472C8` | `#BC3FBC` | `#11A8CD` | `#E5E5E5` |

</details>

<details><summary>밝은색 8–15 / Bright</summary>

| 테마 / Theme | 검정 8 | 빨강 9 | 초록 10 | 노랑 11 | 파랑 12 | 자홍 13 | 청록 14 | 흰색 15 |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Dark | `#637083` | `#FF8793` | `#83E6BB` | `#FFDC8A` | `#93BDFF` | `#DDB3F4` | `#99F6E4` | `#FFFFFF` |
| Light | `#666666` | `#CD3131` | `#008000` | `#795E26` | `#0451A5` | `#BC05BC` | `#0598BC` | *`#A5A5A5`* |
| Plum Pink | `#95849F` | `#FF97A8` | `#93F1CA` | `#FFDB96` | `#B3C0FF` | `#FFA1E2` | `#98EFFA` | `#FFFFFF` |
| Mono Light | `#666666` | `#CD3131` | `#008000` | `#795E26` | `#0451A5` | `#BC05BC` | `#0598BC` | *`#A5A5A5`* |
| Warm Ivory | `#766C61` | `#C33D27` | `#447634` | `#94521E` | `#4165A5` | `#994A73` | `#147077` | `#81776C` |
| VS Code Dark+ | *`#666666`* | `#F14C4C` | `#23D18B` | `#F5F543` | `#3B8EEA` | `#D670D6` | `#29B8DB` | `#FFFFFF` |
| VS Code Light+ | `#666666` | `#CD3131` | `#008000` | `#795E26` | `#0451A5` | `#BC05BC` | `#0598BC` | *`#A5A5A5`* |
| VS Code Dark Modern | *`#666666`* | `#F14C4C` | `#23D18B` | `#F5F543` | `#3B8EEA` | `#D670D6` | `#29B8DB` | `#FFFFFF` |
| VS Code Light Modern | `#666666` | `#CD3131` | `#008000` | `#795E26` | `#0451A5` | `#BC05BC` | `#0598BC` | *`#A5A5A5`* |
| VS Code Quiet Light | `#666666` | `#CD3131` | `#008000` | `#795E26` | `#0451A5` | `#BC05BC` | `#0598BC` | *`#A5A5A5`* |
| VS Code Abyss | *`#333333`* | `#FF7882` | `#B8F171` | `#FFE580` | `#80BAFF` | `#D778FF` | `#78FFFF` | `#FFFFFF` |
| VS Code Kimbie Dark | *`#666666`* | `#F14C4C` | `#23D18B` | `#F5F543` | `#3B8EEA` | `#D670D6` | `#29B8DB` | `#FFFFFF` |
| VS Code Red | `#666666` | `#F14C4C` | `#23D18B` | `#F5F543` | `#3B8EEA` | `#D670D6` | `#29B8DB` | `#FFFFFF` |
| VS Code Tomorrow Night Blue | *`#333333`* | `#FF7882` | `#B8F171` | `#FFE580` | `#80BAFF` | `#D778FF` | `#78FFFF` | `#FFFFFF` |
| Dracula | `#6272A4` | `#FF6E6E` | `#69FF94` | `#FFFFA5` | `#D6ACFF` | `#FF92DF` | `#A4FFFF` | `#FFFFFF` |
| Monokai | *`#666666`* | `#F92672` | `#A6E22E` | `#E2E22E` | `#819AFF` | `#AE81FF` | `#66D9EF` | `#F8F8F2` |
| Monokai Dimmed | *`#666666`* | `#D8797C` | `#B3BE68` | `#E5CE78` | `#81A2BE` | `#B294BB` | `#8ABEB7` | `#F8F8F2` |
| Atom One Dark | *`#5C6370`* | `#E06C75` | `#98C379` | `#E5C07B` | `#61AFEF` | `#C678DD` | `#56B6C2` | `#FFFFFF` |
| Atom One Light | `#696C77` | `#E45649` | `#50A14F` | `#C18401` | `#4078F2` | `#A626A4` | `#0184BC` | *`#F0F0F0`* |
| One Dark Pro | *`#4F5666`* | `#FF616E` | `#A5E075` | `#F0A45D` | `#4DC4FF` | `#DE73FF` | `#4CD1E0` | `#E6E6E6` |
| One Dark Pro Darker | *`#4F5666`* | `#FF616E` | `#A5E075` | `#F0A45D` | `#4DC4FF` | `#DE73FF` | `#4CD1E0` | `#E6E6E6` |
| GitHub Dark | `#6E7681` | `#FFA198` | `#56D364` | `#E3B341` | `#79C0FF` | `#D2A8FF` | `#56D4DD` | `#F0F6FC` |
| GitHub Light | `#57606A` | `#A40E26` | `#1A7F37` | `#633C01` | `#218BFF` | `#A475F9` | `#3192AA` | `#8C959F` |
| GitHub Dark Dimmed | *`#636E7B`* | `#FF938A` | `#6BC46D` | `#DAAB44` | `#6CB6FF` | `#DCBDFB` | `#56D4DD` | `#CDD9E5` |
| Solarized Dark | *`#002B36`* | `#CB4B16` | *`#586E75`* | `#657B83` | `#839496` | `#6C71C4` | `#93A1A1` | `#FDF6E3` |
| Solarized Light | `#002B36` | `#CB4B16` | `#586E75` | `#657B83` | *`#839496`* | `#6C71C4` | *`#93A1A1`* | *`#FDF6E3`* |
| Nord | *`#4C566A`* | `#BF616A` | `#A3BE8C` | `#EBCB8B` | `#81A1C1` | `#B48EAD` | `#8FBCBB` | `#ECEFF4` |
| Tokyo Night | *`#414868`* | `#F7768E` | `#9ECE6A` | `#E0AF68` | `#7AA2F7` | `#BB9AF7` | `#7DCFFF` | `#C0CAF5` |
| Tokyo Night Storm | *`#414868`* | `#F7768E` | `#9ECE6A` | `#E0AF68` | `#7AA2F7` | `#BB9AF7` | `#7DCFFF` | `#C0CAF5` |
| Tokyo Night Light | *`#9699A3`* | `#8C4351` | `#485E30` | `#8F5E15` | `#34548A` | `#5A4A78` | `#0F4B6E` | *`#D5D6DB`* |
| Catppuccin Mocha | *`#585B70`* | `#F38BA8` | `#A6E3A1` | `#F9E2AF` | `#89B4FA` | `#F5C2E7` | `#94E2D5` | `#A6ADC8` |
| Catppuccin Macchiato | *`#5B6078`* | `#ED8796` | `#A6DA95` | `#EED49F` | `#8AADF4` | `#F5BDE6` | `#8BD5CA` | `#A5ADCB` |
| Catppuccin Frappé | *`#626880`* | `#E78284` | `#A6D189` | `#E5C890` | `#8CAAEE` | `#F4B8E4` | `#81C8BE` | `#A5ADCE` |
| Catppuccin Latte | `#6C6F85` | `#D20F39` | *`#40A02B`* | *`#DF8E1D`* | `#1E66F5` | *`#EA76CB`* | `#179299` | *`#BCC0CC`* |
| Gruvbox Dark | `#928374` | `#FB4934` | `#B8BB26` | `#FABD2F` | `#83A598` | `#D3869B` | `#8EC07C` | `#EBDBB2` |
| Gruvbox Light | `#928374` | `#9D0006` | `#79740E` | `#B57614` | `#076678` | `#8F3F71` | `#427B58` | `#3C3836` |
| Night Owl | *`#575656`* | `#EF5350` | `#22DA6E` | `#FAD430` | `#82AAFF` | `#C792EA` | `#7FDBCA` | `#FFFFFF` |
| Light Owl | *`#989FB1`* | `#DE3D3B` | `#08916A` | *`#E0AF02`* | `#4876D6` | `#994CC3` | `#0C969B` | *`#D6DEEB`* |
| Material | *`#546E7A`* | `#F07178` | `#C3E88D` | `#FFCB6B` | `#82AAFF` | `#C792EA` | `#89DDFF` | `#FFFFFF` |
| Material Palenight | *`#676E95`* | `#F07178` | `#C3E88D` | `#FFCB6B` | `#82AAFF` | `#C792EA` | `#89DDFF` | `#FFFFFF` |
| Material Darker | *`#546E7A`* | `#F07178` | `#C3E88D` | `#FFCB6B` | `#82AAFF` | `#C792EA` | `#89DDFF` | `#FFFFFF` |
| Material Ocean | `#546E7A` | `#F07178` | `#C3E88D` | `#FFCB6B` | `#82AAFF` | `#C792EA` | `#89DDFF` | `#FFFFFF` |
| Material Lighter | `#546E7A` | `#E53935` | *`#91B859`* | *`#E2931D`* | `#6182B8` | `#945EB8` | *`#39ADB5`* | *`#FFFFFF`* |
| Ayu Dark | *`#565B66`* | `#F07178` | `#AAD94C` | `#FFB454` | `#59C2FF` | `#D2A6FF` | `#95E6CB` | `#F3F4F5` |
| Ayu Light | `#8A9199` | *`#F07171`* | *`#86B300`* | *`#F2AE49`* | *`#399EE6`* | `#A37ACC` | *`#4CBF99`* | *`#F8F9FA`* |
| Ayu Mirage | `#707A8C` | `#F28779` | `#D5FF80` | `#FFD173` | `#73D0FF` | `#D4BFFF` | `#95E6CB` | `#F3F4F5` |
| Cobalt2 | *`#555555`* | `#FF628C` | `#A5FF90` | `#FFFF00` | `#9EFFFF` | `#FF9D00` | `#80FCFF` | `#FFFFFF` |
| SynthWave '84 | *`#614D85`* | `#FE4450` | `#72F1B8` | `#FFEA00` | `#03EDF9` | `#FF7EDB` | `#36F9F6` | `#FFFFFF` |
| Aubergine | *`#555753`* | `#EF2929` | `#8AE234` | `#FCE94F` | `#729FCF` | `#AD7FA8` | `#34E2E2` | `#EEEEEC` |
| Rosé Pine | `#908CAA` | `#EB6F92` | `#31748F` | `#F6C177` | `#9CCFD8` | `#C4A7E7` | `#EBBCBA` | `#E0DEF4` |
| Rosé Pine Moon | `#908CAA` | `#EB6F92` | `#3E8FB0` | `#F6C177` | `#9CCFD8` | `#C4A7E7` | `#EA9A97` | `#E0DEF4` |
| Rosé Pine Dawn | `#797593` | `#B4637A` | `#286983` | *`#EA9D34`* | `#56949F` | `#907AA9` | *`#D7827E`* | `#575279` |
| Everforest Dark | `#859289` | `#E67E80` | `#A7C080` | `#DBBC7F` | `#7FBBB3` | `#D699B6` | `#83C092` | `#D3C6AA` |
| Everforest Light | `#5C6A72` | `#F85552` | *`#8DA101`* | *`#DFA000`* | `#3A94C5` | *`#DF69BA`* | *`#35A77C`* | *`#F4F0D9`* |
| Kanagawa Wave | `#727169` | `#E82424` | `#98BB6C` | `#E6C384` | `#7FB4CA` | `#938AA9` | `#7AA89F` | `#DCD7BA` |
| Kanagawa Dragon | `#A6A69C` | `#E46876` | `#87A987` | `#E6C384` | `#7FB4CA` | `#938AA9` | `#7AA89F` | `#C5C9C5` |
| Kanagawa Lotus | *`#8A8980`* | `#D7474B` | *`#6E915F`* | `#836F4A` | *`#6693BF`* | `#624C83` | `#5E857A` | `#43436C` |
| Horizon | *`#666666`* | `#EC6A88` | `#3FDAA4` | `#FBC3A7` | `#3FC4DE` | `#F075B5` | `#6BE4E6` | `#FFFFFF` |
| Horizon Bright | `#666666` | *`#EC6A88`* | *`#3FDAA4`* | *`#FBC3A7`* | *`#3FC4DE`* | *`#F075B5`* | *`#6BE4E6`* | *`#A5A5A5`* |
| Andromeda | *`#666666`* | `#EE5D43` | `#96E072` | `#FFE66D` | `#7CB7FF` | `#FF00AA` | `#00E8C6` | `#FFFFFF` |
| Poimandres | `#A6ACCD` | `#D0679D` | `#5DE4C7` | `#FFFAC2` | `#ADD7FF` | `#F087BD` | `#ADD7FF` | `#FFFFFF` |
| Poimandres Storm | `#A6ACCD` | `#D0679D` | `#5DE4C7` | `#FFFAC2` | `#ADD7FF` | `#F087BD` | `#ADD7FF` | `#FFFFFF` |
| Vesper | `#666666` | `#F14C4C` | `#23D18B` | `#F5F543` | `#3B8EEA` | `#D670D6` | `#29B8DB` | `#FFFFFF` |
| Min Dark | *`#5C5C5C`* | `#F14C4C` | `#23D18B` | `#F5F543` | `#3B8EEA` | `#D670D6` | `#29B8DB` | `#FFFFFF` |
| Min Light | *`#A1A1A1`* | `#D6656A` | *`#A3D900`* | *`#E7C547`* | `#6871FF` | `#A37ACC` | *`#57D9AD`* | `#7E7E7E` |
| Darcula | *`#666666`* | `#F14C4C` | `#23D18B` | `#F5F543` | `#3B8EEA` | `#D670D6` | `#29B8DB` | `#FFFFFF` |

</details>
