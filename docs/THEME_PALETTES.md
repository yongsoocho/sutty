# Theme palette reference / 테마 색 팔레트

테마 96개의 실제 색상 값입니다. 처음 66개는 2026-12-22에 `ThemeCatalog`와 `ApplicationPalette`의 계산 결과를 그대로 내보냈고, 2026-12-28에 추가한 30개는 같은 계산 규칙으로 구했습니다. 같은 날 테마 60개의 이름을 바꿨으며 색은 그대로입니다. 값이 코드와 다르면 **코드가 기준**입니다. 색을 바꾸는 방법은 [Theme palettes](THEMES.md#changing-colors), 점검 결과와 설계 근거는 [테마 색상 점검](THEME_COLOR_AUDIT.md)에 있습니다.

These are the computed colors of all 96 themes. The first 66 were exported from the code on 2026-12-22; the 30 added on 2026-12-28 were computed with the same rules. Sixty themes were renamed that day and kept their colors. The code is authoritative if the two differ.

## 전체 미리보기 / Gallery

앱 스크린샷이 아니라 아래 값으로 그린 브라우저 미리보기입니다. 각 칸 아래의 색 띠는 터미널 ANSI 16색입니다. / Browser previews drawn from these values, not app screenshots.

<details open><summary>1. Dark, Light, Plum Pink, Mono Light, Warm Ivory, Graphite Blue, Paper Blue, Charcoal Sky, White Azure</summary>

![Dark – White Azure](images/themes/catalog-1.webp)

</details>

<details><summary>2. Soft Lilac, Deep Sea Blue, Roasted Amber, Crimson Dark, Royal Navy, Violet Dusk, Olive Neon, Rust Charcoal, Slate Blue</summary>

![Soft Lilac – Slate Blue](images/themes/catalog-2.webp)

</details>

<details><summary>3. Slate Blue Light, Slate Vivid, Slate Vivid Deep, Ink Blue, Ink Blue Light, Ink Blue Soft, Tidepool Dark, Tidepool Light, Glacier Blue</summary>

![Slate Blue Light – Glacier Blue](images/themes/catalog-3.webp)

</details>

<details><summary>4. Neon Indigo, Indigo Slate, Indigo Mist, Pastel Dusk, Pastel Twilight, Pastel Haze, Pastel Dawn, Harvest Dark, Harvest Light</summary>

![Neon Indigo – Harvest Light](images/themes/catalog-4.webp)

</details>

<details><summary>5. Midnight Harbor, Daylight Harbor, Steel Teal, Dusk Lavender, Steel Carbon, Steel Midnight, Steel Paper, Amber Night, Amber Day</summary>

![Midnight Harbor – Amber Day](images/themes/catalog-5.webp)

</details>

<details><summary>6. Amber Dusk, Sapphire Gold, Neon Sunset, Aubergine, Rose Dusk, Rose Twilight, Rose Morning, Moss Dark, Moss Light</summary>

![Amber Dusk – Moss Light](images/themes/catalog-6.webp)

</details>

<details><summary>7. Sumi Indigo, Sumi Ash, Sumi Parchment, Coral Night, Coral Day, Electric Mint, Seafoam Night, Seafoam Slate, Peach Noir</summary>

![Sumi Indigo – Peach Noir](images/themes/catalog-7.webp)

</details>

<details><summary>8. Plain Graphite, Plain Paper, Umber Graphite, Midnight Orchid, Ember Coal, Pine Shadow, Frozen Lake, Berry Wine, Copper Patina</summary>

![Plain Graphite – Copper Patina](images/themes/catalog-8.webp)

</details>

<details><summary>9. Pitch Black, Lavender Fog, Golden Hour, Open Sea, Matcha Night, Graphite Mono, Cyber Lime, Northern Glow, Sakura Night</summary>

![Pitch Black – Sakura Night](images/themes/catalog-9.webp)

</details>

<details><summary>10. Deep Teal, Dark Cocoa, Ultraviolet, Morning Mist, Linen, Mint Cream, Peach Blossom, Sky Paper, Lavender Milk</summary>

![Deep Teal – Lavender Milk](images/themes/catalog-10.webp)

</details>

<details><summary>11. Desert Sage, Lemon Chiffon, Slate Day, Sea Glass, Orchid Day, Cocoa Cream</summary>

![Desert Sage – Cocoa Cream](images/themes/catalog-11.webp)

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
| Graphite Blue | Dark | `#1E1E1E` | `#D4D4D4` | `#569CD6` | `#4EC9B0` | `#569CD6` → `#4EC9B0` |
| Paper Blue | Light | `#FFFFFF` | `#000000` | `#0451A5` | `#008577` | `#0450A4` → `#008476` |
| Charcoal Sky | Dark | `#1F1F1F` | `#CCCCCC` | `#4DAAFC` | `#4EC9B0` | `#4DAAFC` → `#4EC9B0` |
| White Azure | Light | `#FFFFFF` | `#3B3B3B` | `#005FB8` | `#008577` | `#005EB6` → `#008376` |
| Soft Lilac | Light | `#F5F5F5` | `#333333` | `#705697` | `#448C27` | `#705697` → **`#4B69C6`** |
| Deep Sea Blue | Dark | `#000C18` | `#6688CC` | `#80BAFF` | `#99FFFF` | `#80BAFF` → `#99FFFF` |
| Roasted Amber | Dark | `#221A0F` | `#D3AF86` | `#F79A32` | `#8AB1B0` | `#F79A32` → **`#F06431`** |
| Crimson Dark | Dark | `#390000` | `#F8F8F8` | `#FF6262` | `#9DF39F` | `#FF6262` → **`#FEC758`** |
| Royal Navy | Dark | `#002451` | `#FFFFFF` | `#BBDAFF` | `#99FFFF` | `#BBDAFF` → `#99FFFF` |
| Violet Dusk | Dark | `#282A36` | `#F8F8F2` | `#BD93F9` | `#8BE9FD` | `#BD93F9` → `#8BE9FD` |
| Olive Neon | Dark | `#272822` | `#F8F8F2` | `#F92672` | `#AE81FF` | `#F92672` → `#AE81FF` |
| Rust Charcoal | Dark | `#1E1E1E` | `#C5C8C6` | `#CE6700` | `#9872A2` | `#CE6700` → `#9872A2` |
| Slate Blue | Dark | `#282C34` | `#ABB2BF` | `#61AFEF` | `#56B6C2` | `#61AFEF` → `#56B6C2` |
| Slate Blue Light | Light | `#FAFAFA` | `#383A42` | `#4078F2` | `#0184BC` | `#3B6EDF` → `#017CB1` |
| Slate Vivid | Dark | `#282C34` | `#ABB2BF` | `#61AFEF` | `#56B6C2` | `#61AFEF` → `#56B6C2` |
| Slate Vivid Deep | Dark | `#23272E` | `#ABB2BF` | `#61AFEF` | `#56B6C2` | `#61AFEF` → `#56B6C2` |
| Ink Blue | Dark | `#0D1117` | `#C9D1D9` | `#58A6FF` | `#3FB950` | `#58A6FF` → **`#BC8CFF`** |
| Ink Blue Light | Light | `#FFFFFF` | `#24292F` | `#0969DA` | `#1A7F37` | `#0969DA` → **`#8250DF`** |
| Ink Blue Soft | Dark | `#22272E` | `#ADBAC7` | `#539BF5` | `#57AB5A` | `#539BF5` → **`#B083F0`** |
| Tidepool Dark | Dark | `#002B36` | `#93A1A1` | `#268BD2` | `#2AA198` | `#268BD2` → `#2AA198` |
| Tidepool Light | Light | `#FDF6E3` | `#657B83` | `#268BD2` | `#2AA198` | `#2179B7` → `#21827B` |
| Glacier Blue | Dark | `#2E3440` | `#D8DEE9` | `#88C0D0` | `#8FBCBB` | `#88C0D0` → `#8FBCBB` |
| Neon Indigo | Dark | `#1A1B26` | `#A9B1D6` | `#7AA2F7` | `#7DCFFF` | `#7AA2F7` → `#7DCFFF` |
| Indigo Slate | Dark | `#24283B` | `#A9B1D6` | `#7AA2F7` | `#73DACA` | `#7AA2F7` → `#73DACA` |
| Indigo Mist | Light | `#D5D6DB` | `#343B58` | `#34548A` | `#0F4B6E` | `#34548A` → `#0F4B6E` |
| Pastel Dusk | Dark | `#1E1E2E` | `#CDD6F4` | `#CBA6F7` | `#89DCEB` | `#CBA6F7` → `#89DCEB` |
| Pastel Twilight | Dark | `#24273A` | `#CAD3F5` | `#C6A0F6` | `#91D7E3` | `#C6A0F6` → `#91D7E3` |
| Pastel Haze | Dark | `#303446` | `#C6D0F5` | `#CA9EE6` | `#99D1DB` | `#CA9EE6` → `#99D1DB` |
| Pastel Dawn | Light | `#EFF1F5` | `#4C4F69` | `#8839EF` | `#179299` | `#8638EC` → `#158187` |
| Harvest Dark | Dark | `#282828` | `#EBDBB2` | `#FABD2F` | `#8EC07C` | `#FABD2F` → `#8EC07C` |
| Harvest Light | Light | `#FBF1C7` | `#3C3836` | `#AF3A03` | `#427B58` | `#AF3A03` → **`#8F3F71`** |
| Midnight Harbor | Dark | `#011627` | `#D6DEEB` | `#82AAFF` | `#7FDBCA` | `#82AAFF` → `#7FDBCA` |
| Daylight Harbor | Light | `#FBFBFB` | `#403F53` | `#4876D6` | `#08916A` | `#4572CF` → `#078562` |
| Steel Teal | Dark | `#263238` | `#EEFFFF` | `#82AAFF` | `#80CBC4` | `#82AAFF` → `#80CBC4` |
| Dusk Lavender | Dark | `#292D3E` | `#A6ACCD` | `#C792EA` | `#89DDFF` | `#C792EA` → `#89DDFF` |
| Steel Carbon | Dark | `#212121` | `#EEFFFF` | `#82AAFF` | `#80CBC4` | `#82AAFF` → `#80CBC4` |
| Steel Midnight | Dark | `#0F111A` | `#BABED8` | `#82AAFF` | `#80CBC4` | `#82AAFF` → `#80CBC4` |
| Steel Paper | Light | `#FAFAFA` | `#546E7A` | `#6182B8` | `#39ADB5` | `#5875A6` → `#2A8086` |
| Amber Night | Dark | `#0B0E14` | `#BFBDB6` | `#E6B450` | `#39BAE6` | `#E6B450` → **`#F07178`** |
| Amber Day | Light | `#F8F9FA` | `#5C6166` | `#BF7F00` | `#399EE6` | `#9F6A00` → **`#B95757`** |
| Amber Dusk | Dark | `#1F2430` | `#CCCAC2` | `#FFCC66` | `#73D0FF` | `#FFCC66` → **`#F28779`** |
| Sapphire Gold | Dark | `#193549` | `#FFFFFF` | `#FFC600` | `#00BBFF` | `#FFC600` → **`#FF9D00`** |
| Neon Sunset | Dark | `#262335` | `#F0EFF1` | `#FF7EDB` | `#36F9F6` | `#FF7EDB` → **`#F97E72`** |
| Aubergine | Dark | `#300A24` | `#EEEEEC` | `#E95420` | `#AD7FA8` | `#E95420` → `#AD7FA8` |
| Rose Dusk | Dark | `#191724` | `#E0DEF4` | `#EBBCBA` | `#9CCFD8` | `#EBBCBA` → **`#C4A7E7`** |
| Rose Twilight | Dark | `#232136` | `#E0DEF4` | `#EA9A97` | `#9CCFD8` | `#EA9A97` → **`#C4A7E7`** |
| Rose Morning | Light | `#FAF4ED` | `#575279` | `#D7827E` | `#56949F` | `#A46360` → **`#806D96`** |
| Moss Dark | Dark | `#2D353B` | `#D3C6AA` | `#A7C080` | `#7FBBB3` | `#A7C080` → `#7FBBB3` |
| Moss Light | Light | `#FDF6E3` | `#5C6A72` | `#8DA101` | `#35A77C` | `#6D7C01` → `#298361` |
| Sumi Indigo | Dark | `#1F1F28` | `#DCD7BA` | `#7E9CD8` | `#7AA89F` | `#7E9CD8` → `#7AA89F` |
| Sumi Ash | Dark | `#181616` | `#C5C9C5` | `#8BA4B0` | `#8EA4A2` | `#8BA4B0` → `#8EA4A2` |
| Sumi Parchment | Light | `#F2ECBC` | `#545464` | `#4D699B` | `#597B75` | `#4D699B` → `#597B75` |
| Coral Night | Dark | `#1C1E26` | `#D5D8DA` | `#E95678` | `#26BBD9` | `#E95678` → **`#B877DB`** |
| Coral Day | Light | `#FDF0ED` | `#06060C` | `#E95678` | `#26BBD9` | `#C64966` → **`#945FB0`** |
| Electric Mint | Dark | `#23262E` | `#D5CED9` | `#00E8C6` | `#7CB7FF` | `#00E8C6` → `#7CB7FF` |
| Seafoam Night | Dark | `#1B1E28` | `#A6ACCD` | `#5DE4C7` | `#ADD7FF` | `#5DE4C7` → `#ADD7FF` |
| Seafoam Slate | Dark | `#252B37` | `#A6ACCD` | `#5DE4C7` | `#ADD7FF` | `#5DE4C7` → `#ADD7FF` |
| Peach Noir | Dark | `#101010` | `#FFFFFF` | `#FFC799` | `#99FFE4` | `#FFC799` → **`#FF8080`** |
| Plain Graphite | Dark | `#1F1F1F` | `#888888` | `#79B8FF` | `#FFAB70` | `#79B8FF` → **`#B392F0`** |
| Plain Paper | Light | `#FFFFFF` | `#212121` | `#6871FF` | `#4DBF99` | `#5E66E6` → **`#8F5EBE`** |
| Umber Graphite | Dark | `#242424` | `#CCCCCC` | `#CC8242` | `#7A9EC2` | `#CC8242` → **`#FFC66D`** |
| Midnight Orchid | Dark | `#15121C` | `#DCD6EA` | `#B58CFF` | `#FF8FC7` | `#B58CFF` → `#FF8FC7` |
| Ember Coal | Dark | `#17120F` | `#E6D9CC` | `#FF8A4C` | `#FFC25C` | `#FF8A4C` → `#FFC25C` |
| Pine Shadow | Dark | `#101915` | `#CFE0D3` | `#5FD39A` | `#8FD8C8` | `#5FD39A` → `#8FD8C8` |
| Frozen Lake | Dark | `#0E141B` | `#C9D6E5` | `#6FB7FF` | `#7FE0E6` | `#6FB7FF` → `#7FE0E6` |
| Berry Wine | Dark | `#1A1017` | `#EBD9E4` | `#E777C8` | `#FF9E8A` | `#E777C8` → `#FF9E8A` |
| Copper Patina | Dark | `#121817` | `#D6E0DC` | `#4FC9B5` | `#E0A068` | `#4FC9B5` → `#8FD98A` |
| Pitch Black | Dark | `#000000` | `#D0D0D0` | `#7AB8FF` | `#9AE6C0` | `#7AB8FF` → `#9AE6C0` |
| Lavender Fog | Dark | `#2A2B3A` | `#D9DAEA` | `#A9A5FF` | `#86D6E8` | `#A9A5FF` → `#86D6E8` |
| Golden Hour | Dark | `#1C1810` | `#EADFC8` | `#F2B33D` | `#F28B5B` | `#F2B33D` → `#F28B5B` |
| Open Sea | Dark | `#071A2B` | `#C5DCEE` | `#3FB8F0` | `#4FE0C8` | `#3FB8F0` → `#4FE0C8` |
| Matcha Night | Dark | `#181C14` | `#DCE3CC` | `#A8CF5A` | `#6FCFA0` | `#A8CF5A` → `#6FCFA0` |
| Graphite Mono | Dark | `#161616` | `#C8C8C8` | `#E0E0E0` | `#A0A0A0` | `#E0E0E0` → `#A0A0A0` |
| Cyber Lime | Dark | `#0D1110` | `#D5E5DA` | `#B6F03C` | `#3CE6C0` | `#B6F03C` → `#3CE6C0` |
| Northern Glow | Dark | `#0F1420` | `#D3DAEA` | `#5EE6B0` | `#6FB0FF` | `#5EE6B0` → `#5ED6E6` |
| Sakura Night | Dark | `#1B1418` | `#F0DDE4` | `#F5A3C0` | `#C9A5F5` | `#F5A3C0` → `#C9A5F5` |
| Deep Teal | Dark | `#0B1F22` | `#CBE3E3` | `#4DD6C8` | `#8FE38F` | `#4DD6C8` → `#8FE38F` |
| Dark Cocoa | Dark | `#211A17` | `#E3D5C8` | `#D9A066` | `#A8C686` | `#D9A066` → `#A8C686` |
| Ultraviolet | Dark | `#120F24` | `#DAD6F5` | `#8C7CFF` | `#5CC8FF` | `#8C7CFF` → `#5CC8FF` |
| Morning Mist | Light | `#F4F7F9` | `#34424F` | `#2F7FBF` | `#1F8F86` | `#2D79B6` → `#1D827A` |
| Linen | Light | `#F7F1E5` | `#4A4238` | `#9C5A1C` | `#2E7D6B` | `#9A591C` → `#A16926` |
| Mint Cream | Light | `#F1F8F3` | `#2F4638` | `#1F8A5B` | `#1C7F8F` | `#1E8558` → `#1C7E8D` |
| Peach Blossom | Light | `#FDF3EE` | `#4D3A36` | `#B8478A` | `#C7622B` | `#B74689` → `#B95A28` |
| Sky Paper | Light | `#FFFFFF` | `#2A3440` | `#1F6FEB` | `#0E8FB0` | `#1F6EE8` → `#0D7F9D` |
| Lavender Milk | Light | `#F6F3FB` | `#3D3654` | `#7447D1` | `#3F6FD8` | `#7447D1` → `#3F6FD8` |
| Desert Sage | Light | `#F0EBDD` | `#444032` | `#5B7B2A` | `#2E7F74` | `#5B7B2A` → `#2E7F74` |
| Lemon Chiffon | Light | `#FBF7DC` | `#45412A` | `#8A6A00` | `#5F7A1A` | `#8A6A00` → `#5F7A1A` |
| Slate Day | Light | `#E9EDF1` | `#2F3A46` | `#3559A8` | `#1F7F88` | `#3559A8` → `#1F7F88` |
| Sea Glass | Light | `#EFF7F6` | `#2C4345` | `#0F8A8A` | `#2A78C2` | `#0E8282` → `#2A77C0` |
| Orchid Day | Light | `#FAF5FA` | `#43324A` | `#A23DB0` | `#6A4FD6` | `#A23DB0` → `#6A4FD6` |
| Cocoa Cream | Light | `#F3ECE6` | `#3F322B` | `#7A4A2A` | `#9A5E1A` | `#7A4A2A` → `#9A5E1A` |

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
| Graphite Blue | `#1A1A1A` | `#1E1E1E` | `#242424` | `#282828` | `#2E2E2E` | `#2A2A2A` | `#1C1C1C` |
| Paper Blue | `#F6F6F6` | `#FFFFFF` | `#FBFBFB` | `#FCFCFC` | `#F1F1F1` | `#FCFCFC` | `#FFFFFF` |
| Charcoal Sky | `#1B1B1B` | `#1F1F1F` | `#252525` | `#292929` | `#2F2F2F` | `#2A2A2A` | `#1D1D1D` |
| White Azure | `#F6F6F6` | `#FFFFFF` | `#FCFCFC` | `#FDFDFD` | `#F4F4F4` | `#FDFDFD` | `#FFFFFF` |
| Soft Lilac | `#ECECEC` | `#F5F5F5` | `#F2F2F2` | `#F3F3F3` | `#EAEAEA` | `#F3F3F3` | `#F5F5F5` |
| Deep Sea Blue | `#000A15` | `#000C18` | `#04101E` | `#061322` | `#0A1829` | `#071424` | `#000B16` |
| Roasted Amber | `#1D160D` | `#221A0F` | `#281F13` | `#2C2216` | `#33281A` | `#2E2417` | `#1F180E` |
| Crimson Dark | `#310000` | `#390000` | `#400909` | `#440E0E` | `#4A1616` | `#451010` | `#340000` |
| Royal Navy | `#001F46` | `#002451` | `#092C57` | `#0E305B` | `#163760` | `#11325C` | `#00214B` |
| Violet Dusk | `#22242E` | `#282A36` | `#2F313D` | `#333540` | `#3A3C46` | `#363742` | `#252732` |
| Olive Neon | `#22221D` | `#272822` | `#2E2F29` | `#32332D` | `#393A34` | `#353630` | `#24251F` |
| Rust Charcoal | `#1A1A1A` | `#1E1E1E` | `#242424` | `#272727` | `#2D2D2D` | `#292929` | `#1C1C1C` |
| Slate Blue | `#22262D` | `#282C34` | `#2D3139` | `#2F333C` | `#343941` | `#31353D` | `#252830` |
| Slate Blue Light | `#F1F1F2` | `#FAFAFA` | `#F7F7F7` | `#F8F8F8` | `#EFEFF0` | `#F8F8F8` | `#FAFAFA` |
| Slate Vivid | `#22262D` | `#282C34` | `#2D3139` | `#2F333C` | `#343941` | `#31353D` | `#252830` |
| Slate Vivid Deep | `#1E2228` | `#23272E` | `#282C33` | `#2A2F36` | `#31353C` | `#2C3037` | `#20242A` |
| Ink Blue | `#0B0F14` | `#0D1117` | `#14181E` | `#171C22` | `#1D2127` | `#191D24` | `#0C1015` |
| Ink Blue Light | `#F6F6F7` | `#FFFFFF` | `#FCFCFC` | `#FDFDFD` | `#F3F3F4` | `#FDFDFD` | `#FFFFFF` |
| Ink Blue Soft | `#1D2228` | `#22272E` | `#272C33` | `#2A2F36` | `#2F353D` | `#2B3138` | `#1F242A` |
| Tidepool Dark | `#00252E` | `#002B36` | `#052F3A` | `#08313C` | `#0F3741` | `#0A333D` | `#002832` |
| Tidepool Light | `#F3EEDD` | `#FDF6E3` | `#FBF4E2` | `#FBF5E2` | `#F2EDDC` | `#FBF5E2` | `#FDF6E3` |
| Glacier Blue | `#282D37` | `#2E3440` | `#343A46` | `#373D49` | `#3D434F` | `#393F4B` | `#2A303B` |
| Neon Indigo | `#161721` | `#1A1B26` | `#1F202C` | `#222330` | `#282937` | `#232531` | `#181923` |
| Indigo Slate | `#1F2233` | `#24283B` | `#292D40` | `#2B3044` | `#31364A` | `#2D3145` | `#212536` |
| Indigo Mist | `#CCCDD4` | `#D5D6DB` | `#D3D4D9` | `#D3D4DA` | `#CBCDD3` | `#D3D4DA` | `#D5D6DB` |
| Pastel Dusk | `#1A1A28` | `#1E1E2E` | `#242435` | `#282839` | `#2D2E3F` | `#292A3B` | `#1C1C2A` |
| Pastel Twilight | `#1F2232` | `#24273A` | `#2A2D41` | `#2D3044` | `#32364A` | `#2F3246` | `#212435` |
| Pastel Haze | `#292D3C` | `#303446` | `#35394C` | `#383D50` | `#3E4357` | `#3A3E51` | `#2C3040` |
| Pastel Dawn | `#E6E8ED` | `#EFF1F5` | `#EDEFF3` | `#EDEFF4` | `#E5E7ED` | `#EDEFF4` | `#EFF1F5` |
| Harvest Dark | `#222222` | `#282828` | `#2F2E2D` | `#333230` | `#3A3834` | `#353431` | `#252525` |
| Harvest Light | `#F1E8C0` | `#FBF1C7` | `#F8EEC5` | `#F9EFC6` | `#F0E7BF` | `#F9EFC6` | `#FBF1C7` |
| Midnight Harbor | `#011322` | `#011627` | `#081D2E` | `#0D2132` | `#132738` | `#0F2334` | `#011424` |
| Daylight Harbor | `#F2F2F3` | `#FBFBFB` | `#F8F8F8` | `#F9F9F9` | `#F1F1F2` | `#F9F9F9` | `#FBFBFB` |
| Steel Teal | `#212B30` | `#263238` | `#2D393F` | `#313D43` | `#374349` | `#333F45` | `#232E34` |
| Dusk Lavender | `#232735` | `#292D3E` | `#2D3143` | `#303446` | `#363A4C` | `#313547` | `#262939` |
| Steel Carbon | `#1C1C1C` | `#212121` | `#282929` | `#2C2D2D` | `#323434` | `#2E2F2F` | `#1E1E1E` |
| Steel Midnight | `#0D0F16` | `#0F111A` | `#151721` | `#181B24` | `#1E202A` | `#1A1C26` | `#0E1018` |
| Steel Paper | `#F0F2F2` | `#FAFAFA` | `#F8F8F8` | `#F8F9F9` | `#EFF1F2` | `#F8F9F9` | `#FAFAFA` |
| Amber Night | `#090C11` | `#0B0E14` | `#11141A` | `#15181D` | `#1B1E23` | `#17191F` | `#0A0D12` |
| Amber Day | `#EFF0F1` | `#F8F9FA` | `#F6F7F8` | `#F6F7F9` | `#EEEFF0` | `#F6F7F9` | `#F8F9FA` |
| Amber Dusk | `#1B1F29` | `#1F2430` | `#252A35` | `#292D38` | `#2F333D` | `#2A2F39` | `#1D212C` |
| Sapphire Gold | `#162E3F` | `#193549` | `#213C4F` | `#264053` | `#2D4658` | `#284255` | `#173143` |
| Neon Sunset | `#211E2E` | `#262335` | `#2D2A3C` | `#312E3F` | `#373445` | `#333041` | `#232031` |
| Aubergine | `#29091F` | `#300A24` | `#37122B` | `#3A172F` | `#401D35` | `#3C1931` | `#2C0921` |
| Rose Dusk | `#16141F` | `#191724` | `#201E2B` | `#24222F` | `#2A2836` | `#262432` | `#171521` |
| Rose Twilight | `#1E1C2E` | `#232136` | `#2A283D` | `#2D2B40` | `#333146` | `#2F2D42` | `#201E32` |
| Rose Morning | `#F1EBE7` | `#FAF4ED` | `#F8F2EB` | `#F8F2EC` | `#F0EAE6` | `#F8F2EC` | `#FAF4ED` |
| Moss Dark | `#272E33` | `#2D353B` | `#333A3F` | `#363D41` | `#3D4346` | `#383E42` | `#293136` |
| Moss Light | `#F3EEDC` | `#FDF6E3` | `#FBF4E1` | `#FBF5E2` | `#F3EDDC` | `#FBF5E2` | `#FDF6E3` |
| Sumi Indigo | `#1B1B22` | `#1F1F28` | `#26252D` | `#292930` | `#2F2F34` | `#2B2B31` | `#1D1D25` |
| Sumi Ash | `#151313` | `#181616` | `#1E1C1C` | `#222020` | `#282626` | `#232221` | `#161414` |
| Sumi Parchment | `#E9E3B7` | `#F2ECBC` | `#F0EABB` | `#F0EABB` | `#E8E2B6` | `#F0EABB` | `#F2ECBC` |
| Coral Night | `#181A21` | `#1C1E26` | `#22252C` | `#262830` | `#2C2E35` | `#282A32` | `#1A1C23` |
| Coral Day | `#F3E7E4` | `#FDF0ED` | `#F9ECEA` | `#FBEEEB` | `#EFE3E1` | `#FBEEEB` | `#FDF0ED` |
| Electric Mint | `#1E2128` | `#23262E` | `#292C34` | `#2D2F37` | `#33353D` | `#2F3139` | `#20232A` |
| Seafoam Night | `#171A22` | `#1B1E28` | `#20232E` | `#232631` | `#292C38` | `#242733` | `#191C25` |
| Seafoam Slate | `#20252F` | `#252B37` | `#2A303C` | `#2C323F` | `#323846` | `#2D3341` | `#222833` |
| Peach Noir | `#0E0E0E` | `#101010` | `#181818` | `#1D1D1D` | `#242424` | `#202020` | `#0F0F0F` |
| Plain Graphite | `#1B1B1B` | `#1F1F1F` | `#232323` | `#252525` | `#2B2B2B` | `#262626` | `#1D1D1D` |
| Plain Paper | `#F6F6F6` | `#FFFFFF` | `#FCFCFC` | `#FDFDFD` | `#F3F3F3` | `#FDFDFD` | `#FFFFFF` |
| Umber Graphite | `#1F1F1F` | `#242424` | `#2A2A2A` | `#2D2D2D` | `#333333` | `#2F2F2F` | `#212121` |
| Midnight Orchid | `#120F18` | `#15121C` | `#1C1923` | `#201D27` | `#26232E` | `#221F29` | `#13111A` |
| Ember Coal | `#140F0D` | `#17120F` | `#1E1916` | `#221D19` | `#29231F` | `#241F1B` | `#15110E` |
| Pine Shadow | `#0E1612` | `#101915` | `#17201C` | `#1B241F` | `#202A25` | `#1C2621` | `#0F1713` |
| Frozen Lake | `#0C1117` | `#0E141B` | `#151B22` | `#181F26` | `#1E242C` | `#1A2128` | `#0D1219` |
| Berry Wine | `#160E14` | `#1A1017` | `#21171E` | `#251B22` | `#2C2128` | `#281D24` | `#180F15` |
| Copper Patina | `#0F1514` | `#121817` | `#191F1E` | `#1D2322` | `#232928` | `#1F2524` | `#111615` |
| Pitch Black | `#000000` | `#000000` | `#070707` | `#0B0B0B` | `#121212` | `#0E0E0E` | `#000000` |
| Lavender Fog | `#242532` | `#2A2B3A` | `#303140` | `#343544` | `#3A3B4A` | `#353645` | `#272835` |
| Golden Hour | `#18150E` | `#1C1810` | `#231F16` | `#27231A` | `#2E2920` | `#29251C` | `#1A160F` |
| Open Sea | `#061625` | `#071A2B` | `#0E2132` | `#112536` | `#182B3D` | `#132738` | `#061828` |
| Matcha Night | `#151811` | `#181C14` | `#1F231A` | `#23271E` | `#292D24` | `#252920` | `#161A12` |
| Graphite Mono | `#131313` | `#161616` | `#1C1C1C` | `#202020` | `#262626` | `#222222` | `#141414` |
| Cyber Lime | `#0B0F0E` | `#0D1110` | `#141817` | `#181D1B` | `#1E2321` | `#1A1F1D` | `#0C100F` |
| Northern Glow | `#0D111C` | `#0F1420` | `#161B27` | `#1A1F2B` | `#202531` | `#1C212D` | `#0E121D` |
| Sakura Night | `#171115` | `#1B1418` | `#221B1F` | `#271F23` | `#2D2529` | `#292125` | `#191216` |
| Deep Teal | `#091B1D` | `#0B1F22` | `#122629` | `#162A2D` | `#1B3032` | `#172C2F` | `#0A1D1F` |
| Dark Cocoa | `#1C1614` | `#211A17` | `#28211D` | `#2C2421` | `#312A26` | `#2E2623` | `#1E1815` |
| Ultraviolet | `#0F0D1F` | `#120F24` | `#19162B` | `#1D1A2F` | `#232036` | `#1F1C32` | `#110E21` |
| Morning Mist | `#EAEEF0` | `#F4F7F9` | `#F1F4F6` | `#F2F5F7` | `#E9EDF0` | `#F2F5F7` | `#F4F7F9` |
| Linen | `#EEE8DC` | `#F7F1E5` | `#F4EEE2` | `#F5EFE3` | `#EDE7DB` | `#F5EFE3` | `#F7F1E5` |
| Mint Cream | `#E7EFEA` | `#F1F8F3` | `#EEF5F0` | `#EFF6F1` | `#E6EEE9` | `#EFF6F1` | `#F1F8F3` |
| Peach Blossom | `#F4EAE5` | `#FDF3EE` | `#FAF0EB` | `#FBF1EC` | `#F3E9E4` | `#FBF1EC` | `#FDF3EE` |
| Sky Paper | `#F5F6F6` | `#FFFFFF` | `#FCFCFC` | `#FDFDFD` | `#F3F4F4` | `#FDFDFD` | `#FFFFFF` |
| Lavender Milk | `#EEEAF3` | `#F6F3FB` | `#F3F0F8` | `#F4F1F9` | `#ECE9F2` | `#F4F1F9` | `#F6F3FB` |
| Desert Sage | `#E7E2D4` | `#F0EBDD` | `#EDE8DA` | `#EEE9DB` | `#E6E1D3` | `#EEE9DB` | `#F0EBDD` |
| Lemon Chiffon | `#F2EED3` | `#FBF7DC` | `#F8F4D9` | `#F9F5DA` | `#F1EDD2` | `#F9F5DA` | `#FBF7DC` |
| Slate Day | `#E0E4E8` | `#E9EDF1` | `#E6EAEE` | `#E7EBEF` | `#DFE3E8` | `#E7EBEF` | `#E9EDF1` |
| Sea Glass | `#E5EEED` | `#EFF7F6` | `#ECF4F3` | `#EDF5F4` | `#E4EDEC` | `#EDF5F4` | `#EFF7F6` |
| Orchid Day | `#F2ECF2` | `#FAF5FA` | `#F7F2F7` | `#F8F3F8` | `#F0EAF0` | `#F8F3F8` | `#FAF5FA` |
| Cocoa Cream | `#EAE3DD` | `#F3ECE6` | `#F0E9E3` | `#F1EAE4` | `#E9E2DC` | `#F1EAE4` | `#F3ECE6` |

</details>

<details><summary>글자 / Text</summary>

| 테마 / Theme | 본문<br>TextPrimary | 보조<br>TextMuted | 흐린 글자<br>TextFaint | 버튼 글자<br>AccentForeground | 선택 위 아이콘<br>SelectionForeground |
| --- | --- | --- | --- | --- | --- |
| Dark | `#E8EDF2` | `#AEB3B7` | `#8D9195` | `#000000` | `#5BDCCB` |
| Light | `#1C2530` | `#4F565E` | `#5C5F65` | `#FFFFFF` | `#096A62` |
| Plum Pink | `#F8EFFB` | `#BEB5C3` | `#9D94A2` | `#000000` | `#FF509D` |
| Mono Light | `#212121` | `#575757` | `#616161` | `#FFFFFF` | `#171717` |
| Warm Ivory | `#352F29` | `#5C5752` | `#65615D` | `#FFFFFF` | `#914120` |
| Graphite Blue | `#D4D4D4` | `#A5A5A5` | `#999999` | `#000000` | `#4EC9B0` |
| Paper Blue | `#000000` | `#424242` | `#646464` | `#FFFFFF` | `#007165` |
| Charcoal Sky | `#CCCCCC` | `#A5A5A5` | `#9A9A9A` | `#000000` | `#4EC9B0` |
| White Azure | `#3B3B3B` | `#5B5B5B` | `#656565` | `#FFFFFF` | `#007266` |
| Soft Lilac | `#333333` | `#565656` | `#606060` | `#FFFFFF` | `#425CAE` |
| Deep Sea Blue | `#98AFDD` | `#8195BB` | `#7A8BAA` | `#000000` | `#99FFFF` |
| Roasted Amber | `#D7B791` | `#B59C80` | `#A6937D` | `#000000` | `#F79A32` |
| Crimson Dark | `#F8F8F8` | `#C6B8B8` | `#AA9292` | `#000000` | `#FEC758` |
| Royal Navy | `#FFFFFF` | `#BDC6D2` | `#9BAABC` | `#000000` | `#99FFFF` |
| Violet Dusk | `#F8F8F2` | `#C2C2C1` | `#A8A9AA` | `#000000` | `#8BE9FD` |
| Olive Neon | `#F8F8F2` | `#C2C2BC` | `#A2A39D` | `#000000` | `#B68DFF` |
| Rust Charcoal | `#C5C8C6` | `#9EA09E` | `#939493` | `#000000` | `#A989B1` |
| Slate Blue | `#CED2D9` | `#B0B4BC` | `#A5A9B0` | `#000000` | `#56B6C2` |
| Slate Blue Light | `#383A42` | `#585A60` | `#646467` | `#FFFFFF` | `#016B99` |
| Slate Vivid | `#CED2D9` | `#B0B4BC` | `#A5A9B0` | `#000000` | `#56B6C2` |
| Slate Vivid Deep | `#C6CBD4` | `#A9AEB6` | `#9EA3AA` | `#000000` | `#56B6C2` |
| Ink Blue | `#C9D1D9` | `#989FA7` | `#878D93` | `#000000` | `#BC8CFF` |
| Ink Blue Light | `#24292F` | `#595D61` | `#646769` | `#FFFFFF` | `#784ACE` |
| Ink Blue Soft | `#BDC8D2` | `#A2ABB5` | `#99A0A7` | `#000000` | `#B68CF1` |
| Tidepool Dark | `#BFC8C8` | `#9FACAE` | `#91A2A5` | `#000000` | `#49AFA7` |
| Tidepool Light | `#3C494E` | `#535B5D` | `#5F6563` | `#FFFFFF` | `#1D6F69` |
| Glacier Blue | `#E0E5ED` | `#C0C5CD` | `#B5B9C1` | `#000000` | `#97C1C0` |
| Neon Indigo | `#B4BBDB` | `#9BA0B9` | `#9196A9` | `#000000` | `#7DCFFF` |
| Indigo Slate | `#C9CEE5` | `#ABB0C7` | `#A0A5B8` | `#000000` | `#73DACA` |
| Indigo Mist | `#2A3048` | `#404355` | `#4A4D59` | `#FFFFFF` | `#0F4B6E` |
| Pastel Dusk | `#CDD6F4` | `#A1A7C2` | `#989DB1` | `#000000` | `#89DCEB` |
| Pastel Twilight | `#CAD3F5` | `#AAB1CC` | `#A1A6BB` | `#000000` | `#91D7E3` |
| Pastel Haze | `#DBE2F9` | `#BBC1D8` | `#B1B6C9` | `#000000` | `#99D1DB` |
| Pastel Dawn | `#3E4056` | `#515363` | `#5C5D68` | `#FFFFFF` | `#10686D` |
| Harvest Dark | `#EBDBB2` | `#BBAF90` | `#ACA590` | `#000000` | `#8EC07C` |
| Harvest Light | `#3C3836` | `#575349` | `#615D50` | `#FFFFFF` | `#8F3F71` |
| Midnight Harbor | `#D6DEEB` | `#9FAAB8` | `#8793A1` | `#000000` | `#7FDBCA` |
| Daylight Harbor | `#403F53` | `#5A5967` | `#65646D` | `#FFFFFF` | `#067354` |
| Steel Teal | `#EEFFFF` | `#BACACB` | `#A6B4B6` | `#000000` | `#80CBC4` |
| Dusk Lavender | `#D0D3E4` | `#B1B5C8` | `#A7AABA` | `#000000` | `#89DDFF` |
| Steel Carbon | `#EEFFFF` | `#B9C5C5` | `#9AA4A4` | `#000000` | `#80CBC4` |
| Steel Midnight | `#BABED8` | `#9497AC` | `#8A8D9D` | `#000000` | `#80CBC4` |
| Steel Paper | `#3A4B54` | `#505D63` | `#5D666A` | `#FFFFFF` | `#256F74` |
| Amber Night | `#BFBDB6` | `#989893` | `#8D8D8C` | `#000000` | `#E6B450` |
| Amber Day | `#45494C` | `#585B5E` | `#636568` | `#FFFFFF` | `#895B00` |
| Amber Dusk | `#CECCC4` | `#AFAFAB` | `#A3A4A4` | `#000000` | `#FFCC66` |
| Sapphire Gold | `#FFFFFF` | `#C3CAD0` | `#A6B1B8` | `#000000` | `#FF9D00` |
| Neon Sunset | `#F0EFF1` | `#BBBAC0` | `#A09EA6` | `#000000` | `#FF7EDB` |
| Aubergine | `#EEEEEC` | `#BDB3B8` | `#A0919A` | `#000000` | `#AE81A9` |
| Rose Dusk | `#E0DEF4` | `#ACAABE` | `#9896A7` | `#000000` | `#C4A7E7` |
| Rose Twilight | `#E0DEF4` | `#AFADC3` | `#9F9EB0` | `#000000` | `#C4A7E7` |
| Rose Morning | `#464261` | `#59556A` | `#64606E` | `#FFFFFF` | `#6C5B7F` |
| Moss Dark | `#E8E1D3` | `#C7C2B5` | `#B9B7AD` | `#000000` | `#8AC1B9` |
| Moss Light | `#404A4F` | `#555C5D` | `#626563` | `#FFFFFF` | `#247154` |
| Sumi Indigo | `#DCD7BA` | `#ABA794` | `#9F9C90` | `#000000` | `#7AA89F` |
| Sumi Ash | `#C5C9C5` | `#9D9F9D` | `#929491` | `#000000` | `#8EA4A2` |
| Sumi Parchment | `#3E3E4A` | `#525152` | `#5D5B55` | `#FFFFFF` | `#46605C` |
| Coral Night | `#D5D8DA` | `#A5A8AB` | `#929598` | `#000000` | `#BB7CDC` |
| Coral Day | `#06060C` | `#464346` | `#635F61` | `#FFFFFF` | `#794E90` |
| Electric Mint | `#D5CED9` | `#B1ADB7` | `#A5A2AA` | `#000000` | `#7CB7FF` |
| Seafoam Night | `#BEC3DB` | `#A3A8BC` | `#999DAD` | `#000000` | `#ADD7FF` |
| Seafoam Slate | `#CED2E4` | `#B0B4C6` | `#A5A9B8` | `#000000` | `#ADD7FF` |
| Peach Noir | `#FFFFFF` | `#C1C1C1` | `#9D9D9D` | `#000000` | `#FFC799` |
| Plain Graphite | `#C1C1C1` | `#A5A5A5` | `#9A9A9A` | `#000000` | `#B392F0` |
| Plain Paper | `#212121` | `#5B5B5B` | `#686868` | `#FFFFFF` | `#7F55AA` |
| Umber Graphite | `#CCCCCC` | `#A8A8A8` | `#9D9D9D` | `#000000` | `#FFC66D` |
| Midnight Orchid | `#DCD6EA` | `#A8A3B4` | `#908C9B` | `#000000` | `#FF8FC7` |
| Ember Coal | `#E6D9CC` | `#B0A59B` | `#958C84` | `#000000` | `#FFC25C` |
| Pine Shadow | `#CFE0D3` | `#9DACA2` | `#8D9990` | `#000000` | `#8FD8C8` |
| Frozen Lake | `#C9D6E5` | `#98A4B0` | `#89929D` | `#000000` | `#7FE0E6` |
| Berry Wine | `#EBD9E4` | `#B5A5AF` | `#988A93` | `#000000` | `#E777C8` |
| Copper Patina | `#D6E0DC` | `#A3ACA9` | `#8E9693` | `#000000` | `#8FD98A` |
| Pitch Black | `#D0D0D0` | `#9A9A9A` | `#838383` | `#000000` | `#9AE6C0` |
| Lavender Fog | `#D9DAEA` | `#B5B6C4` | `#AAABB7` | `#000000` | `#86D6E8` |
| Golden Hour | `#EADFC8` | `#B4AB98` | `#9E9687` | `#000000` | `#F2B33D` |
| Open Sea | `#C5DCEE` | `#94AABB` | `#879AA9` | `#000000` | `#4FE0C8` |
| Matcha Night | `#DCE3CC` | `#A9AF9C` | `#969B8C` | `#000000` | `#6FCFA0` |
| Graphite Mono | `#C8C8C8` | `#A6A6A6` | `#9B9B9B` | `#000000` | `#A0A0A0` |
| Cyber Lime | `#D5E5DA` | `#A1AEA5` | `#8E9891` | `#000000` | `#3CE6C0` |
| Northern Glow | `#D3DAEA` | `#A0A7B5` | `#8F95A1` | `#000000` | `#5ED6E6` |
| Sakura Night | `#F0DDE4` | `#B9A9AF` | `#9E9196` | `#000000` | `#C9A5F5` |
| Deep Teal | `#CBE3E3` | `#99B0B1` | `#8BA0A1` | `#000000` | `#8FE38F` |
| Dark Cocoa | `#E3D5C8` | `#B1A49A` | `#A1978F` | `#000000` | `#A8C686` |
| Ultraviolet | `#DAD6F5` | `#A6A2BF` | `#8E8AA4` | `#000000` | `#5CC8FF` |
| Morning Mist | `#34424F` | `#505A62` | `#5D636A` | `#FFFFFF` | `#186E68` |
| Linen | `#494138` | `#5A544C` | `#635E57` | `#FFFFFF` | `#83551E` |
| Mint Cream | `#2F4638` | `#4D5C53` | `#5A655E` | `#FFFFFF` | `#186C7A` |
| Peach Blossom | `#4D3A36` | `#635451` | `#6A5F5C` | `#FFFFFF` | `#994B21` |
| Sky Paper | `#2A3440` | `#565D67` | `#63676D` | `#FFFFFF` | `#0B708A` |
| Lavender Milk | `#3D3654` | `#595369` | `#625E6D` | `#FFFFFF` | `#345CB4` |
| Desert Sage | `#433F32` | `#555146` | `#5F5B52` | `#FFFFFF` | `#25655C` |
| Lemon Chiffon | `#45412A` | `#5C5845` | `#656251` | `#FFFFFF` | `#536A17` |
| Slate Day | `#2F3A46` | `#4B535A` | `#575C63` | `#FFFFFF` | `#19656C` |
| Sea Glass | `#2C4345` | `#4B5B5C` | `#586465` | `#FFFFFF` | `#2364A2` |
| Orchid Day | `#43324A` | `#605466` | `#685F6B` | `#FFFFFF` | `#654BCC` |
| Cocoa Cream | `#3F322B` | `#5A504A` | `#625A56` | `#FFFFFF` | `#825016` |

</details>

<details><summary>테두리와 구분선 / Borders</summary>

| 테마 / Theme | 카드<br>CardBorder | 창 틀<br>ShellBorder | 입력창<br>InputBorder | 구분선<br>Divider | 출력 안내선<br>OutputGuide |
| --- | --- | --- | --- | --- | --- |
| Dark | `#2B3137` | `#20252A` | `#63676C` | `#1D2227` | `#22272C` |
| Light | `#D7D9DC` | `#E4E5E7` | `#848587` | `#E7E9EA` | `#E2E4E5` |
| Plum Pink | `#4A4252` | `#3A3243` | `#746E7A` | `#362E3E` | `#3D3545` |
| Mono Light | `#CECECE` | `#DEDEDE` | `#8C8C8C` | `#E2E2E2` | `#DBDBDB` |
| Warm Ivory | `#CFCBC4` | `#DCD9D2` | `#8A8783` | `#E0DDD6` | `#DAD7D0` |
| Graphite Blue | `#464646` | `#393939` | `#777777` | `#363636` | `#3B3B3B` |
| Paper Blue | `#C7C7C7` | `#D9D9D9` | `#8B8B8B` | `#DEDEDE` | `#D6D6D6` |
| Charcoal Sky | `#454545` | `#393939` | `#787878` | `#353535` | `#3B3B3B` |
| White Azure | `#D4D4D4` | `#E2E2E2` | `#8D8D8D` | `#E6E6E6` | `#E0E0E0` |
| Soft Lilac | `#CACACA` | `#D8D8D8` | `#868686` | `#DCDCDC` | `#D6D6D6` |
| Deep Sea Blue | `#162740` | `#0F1F33` | `#596577` | `#0D1C2F` | `#102035` |
| Roasted Amber | `#493B29` | `#3D3021` | `#7B7164` | `#392D1E` | `#3E3222` |
| Crimson Dark | `#633737` | `#562525` | `#8A6868` | `#522020` | `#582828` |
| Royal Navy | `#385477` | `#26456B` | `#6C819B` | `#214068` | `#29476D` |
| Violet Dusk | `#56575F` | `#474952` | `#85868C` | `#43454E` | `#494B54` |
| Olive Neon | `#555650` | `#464741` | `#82837F` | `#42433D` | `#484943` |
| Rust Charcoal | `#434343` | `#373837` | `#767676` | `#343434` | `#393939` |
| Slate Blue | `#454953` | `#3C4049` | `#7F8289` | `#393D46` | `#3D414A` |
| Slate Blue Light | `#CFD0D2` | `#DDDDDE` | `#898A8B` | `#E1E1E2` | `#DBDBDD` |
| Slate Vivid | `#454953` | `#3C4049` | `#7F8289` | `#393D46` | `#3D414A` |
| Slate Vivid Deep | `#41464E` | `#373C44` | `#7A7E83` | `#353941` | `#393D45` |
| Ink Blue | `#363B42` | `#292E34` | `#676B70` | `#252A30` | `#2B3036` |
| Ink Blue Light | `#CFD0D1` | `#DEDFE0` | `#8C8C8D` | `#E3E3E4` | `#DCDDDE` |
| Ink Blue Soft | `#414750` | `#373D45` | `#7A7E84` | `#343A42` | `#383F46` |
| Tidepool Dark | `#20454E` | `#163D46` | `#667F86` | `#133A44` | `#183E47` |
| Tidepool Light | `#DCDBCE` | `#E6E4D5` | `#898980` | `#E9E6D7` | `#E5E2D4` |
| Glacier Blue | `#535965` | `#484E59` | `#8A8E96` | `#444A56` | `#494F5B` |
| Neon Indigo | `#393C4D` | `#2F3240` | `#70727F` | `#2D2E3D` | `#313342` |
| Indigo Slate | `#41465D` | `#383D52` | `#7B7F8F` | `#353A4F` | `#393E54` |
| Indigo Mist | `#B2B4BE` | `#BDBFC7` | `#717279` | `#C0C2CA` | `#BBBDC6` |
| Pastel Dusk | `#44465A` | `#383A4C` | `#757785` | `#353648` | `#3A3B4E` |
| Pastel Twilight | `#494D63` | `#3D4156` | `#7C7F8F` | `#3A3D52` | `#3F4358` |
| Pastel Haze | `#51566C` | `#464B60` | `#8B8E9D` | `#44485D` | `#484D62` |
| Pastel Dawn | `#CBCDD6` | `#D7D9E0` | `#83848A` | `#DADCE3` | `#D5D7DF` |
| Harvest Dark | `#534F46` | `#45433D` | `#84817A` | `#413F3A` | `#47453E` |
| Harvest Light | `#D1C8A7` | `#DED5B1` | `#8A846E` | `#E2D9B4` | `#DCD3B0` |
| Midnight Harbor | `#304252` | `#213444` | `#62707C` | `#1D3040` | `#233646` |
| Daylight Harbor | `#D2D2D6` | `#DFDFE2` | `#8B8B8E` | `#E3E3E5` | `#DDDDE0` |
| Steel Teal | `#525F64` | `#445156` | `#848D90` | `#404D52` | `#465358` |
| Dusk Lavender | `#44495D` | `#3C4053` | `#808491` | `#393E51` | `#3D4155` |
| Steel Carbon | `#4E5252` | `#404242` | `#7A7D7D` | `#3C3E3E` | `#424545` |
| Steel Midnight | `#353744` | `#292B36` | `#686A74` | `#252733` | `#2A2D38` |
| Steel Paper | `#D5DBDE` | `#E1E5E7` | `#878B8D` | `#E4E8E9` | `#DFE4E6` |
| Amber Night | `#333438` | `#26282C` | `#68696C` | `#222529` | `#282A2E` |
| Amber Day | `#D6D8D9` | `#E1E2E4` | `#898A8B` | `#E4E5E7` | `#DFE1E2` |
| Amber Dusk | `#454950` | `#393D46` | `#797C81` | `#353A43` | `#3B3F47` |
| Sapphire Gold | `#4C6171` | `#3C5364` | `#81909B` | `#374F61` | `#3E5566` |
| Neon Sunset | `#52505E` | `#444251` | `#7F7E88` | `#403E4D` | `#464453` |
| Aubergine | `#5A3C50` | `#4C2C42` | `#826B7B` | `#49283E` | `#4E2E44` |
| Rose Dusk | `#454352` | `#373543` | `#72717C` | `#33313F` | `#393745` |
| Rose Twilight | `#4D4B60` | `#3F3D52` | `#7C7A8A` | `#3C3A4F` | `#413F54` |
| Rose Morning | `#D6D0D3` | `#E2DCDC` | `#8A8688` | `#E5DFDE` | `#E0DADA` |
| Moss Dark | `#525553` | `#464B4C` | `#8B8D8C` | `#434849` | `#484C4D` |
| Moss Light | `#DAD7CA` | `#E5E1D2` | `#8A8980` | `#E8E4D4` | `#E3E0D1` |
| Sumi Indigo | `#494748` | `#3B3B3E` | `#7A7879` | `#38373B` | `#3D3C3F` |
| Sumi Ash | `#3E3D3C` | `#323130` | `#706F6E` | `#2E2D2D` | `#343332` |
| Sumi Parchment | `#CFCBA9` | `#DAD5AF` | `#83806B` | `#DDD8B1` | `#D9D4AE` |
| Coral Night | `#45474E` | `#383A41` | `#75777C` | `#34363D` | `#3A3C43` |
| Coral Day | `#C7BDBC` | `#D8CDCB` | `#898282` | `#DDD2D0` | `#D5CBC9` |
| Electric Mint | `#4A4B54` | `#3E3F48` | `#7D7E84` | `#3A3C44` | `#3F4149` |
| Seafoam Night | `#3A3D4C` | `#303341` | `#72757F` | `#2D303D` | `#313542` |
| Seafoam Slate | `#414758` | `#383E4E` | `#7D818C` | `#363C4A` | `#3A404F` |
| Peach Noir | `#454545` | `#343434` | `#6D6D6D` | `#2F2F2F` | `#363636` |
| Plain Graphite | `#363636` | `#2F2F2F` | `#747474` | `#2D2D2D` | `#303030` |
| Plain Paper | `#CECECE` | `#DEDEDE` | `#8C8C8C` | `#E2E2E2` | `#DBDBDB` |
| Umber Graphite | `#494949` | `#3D3D3D` | `#7C7C7C` | `#3A3A3A` | `#3F3F3F` |
| Midnight Orchid | `#413D49` | `#332F3B` | `#706D76` | `#2F2B37` | `#35313D` |
| Ember Coal | `#453E39` | `#36302B` | `#726D69` | `#322C28` | `#38322D` |
| Pine Shadow | `#3A453F` | `#2D3732` | `#6B736E` | `#29332E` | `#2F3933` |
| Frozen Lake | `#373F47` | `#2A3139` | `#686E74` | `#262D35` | `#2C333B` |
| Berry Wine | `#483C44` | `#392E36` | `#746B71` | `#352A32` | `#3B3038` |
| Copper Patina | `#3D4442` | `#2F3635` | `#6D7271` | `#2B3231` | `#313837` |
| Pitch Black | `#2E2E2E` | `#1F1F1F` | `#616161` | `#1B1B1B` | `#212121` |
| Lavender Fog | `#505261` | `#444554` | `#83858F` | `#414251` | `#464756` |
| Golden Hour | `#494438` | `#3B362C` | `#767269` | `#373228` | `#3D382D` |
| Open Sea | `#314556` | `#243748` | `#657480` | `#203344` | `#25394A` |
| Matcha Night | `#43483C` | `#353A30` | `#72766D` | `#31362C` | `#373C31` |
| Graphite Mono | `#3D3D3D` | `#313131` | `#6F6F6F` | `#2D2D2D` | `#323232` |
| Cyber Lime | `#39403C` | `#2B312E` | `#686D6A` | `#272D2A` | `#2D3330` |
| Northern Glow | `#3A404C` | `#2C323E` | `#6A6E78` | `#282E3A` | `#2E3440` |
| Sakura Night | `#4A4045` | `#3B3237` | `#756E71` | `#372E33` | `#3D3439` |
| Deep Teal | `#354A4C` | `#283C3F` | `#68787A` | `#24383B` | `#2A3E41` |
| Dark Cocoa | `#4C433E` | `#3E3632` | `#7A736F` | `#3A322E` | `#403833` |
| Ultraviolet | `#3E3B52` | `#302D43` | `#6D6B7C` | `#2C293F` | `#322F45` |
| Morning Mist | `#CACFD4` | `#D7DCE0` | `#85888C` | `#DBDFE3` | `#D5DADE` |
| Linen | `#D1CABF` | `#DDD7CB` | `#89847D` | `#E1DACF` | `#DBD5C9` |
| Mint Cream | `#C6D1CA` | `#D4DDD7` | `#828A85` | `#D8E1DB` | `#D2DCD5` |
| Peach Blossom | `#D6CAC6` | `#E3D7D2` | `#8D8582` | `#E6DBD6` | `#E1D5D1` |
| Sky Paper | `#D0D2D5` | `#DFE1E2` | `#8B8D8F` | `#E3E5E6` | `#DDDFE0` |
| Lavender Milk | `#CDC9D6` | `#DAD7E2` | `#88858E` | `#DEDAE5` | `#D8D5E0` |
| Desert Sage | `#CAC5B7` | `#D6D1C3` | `#838077` | `#DAD5C7` | `#D4D0C2` |
| Lemon Chiffon | `#D3CFB5` | `#E0DCC1` | `#8B8877` | `#E3DFC5` | `#DEDAC0` |
| Slate Day | `#C0C6CB` | `#CDD2D7` | `#7E8286` | `#D1D6DB` | `#CBD0D6` |
| Sea Glass | `#C4CFCF` | `#D2DCDB` | `#818888` | `#D6E0DF` | `#D0DADA` |
| Orchid Day | `#D2CAD3` | `#DFD8E0` | `#8B868C` | `#E2DCE3` | `#DDD6DE` |
| Cocoa Cream | `#CBC3BD` | `#D8D0CA` | `#86807D` | `#DCD4CE` | `#D6CEC8` |

</details>

<details><summary>버튼, 그라데이션, 선택 / Buttons and selection</summary>

| 테마 / Theme | 시작<br>GradientStart | 끝<br>GradientEnd | hover 시작<br>GradientHoverStart | hover 끝<br>GradientHoverEnd | 체크·토글<br>ControlAccentFill | 선택 배경<br>SelectionBg | 선택 hover<br>SelectionBgHover |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Dark | `#2E7CD6` | `#14A79C` | `#3F86D9` | `#27AEA4` | `#2E7CD6` | `#121F2D` | `#132334` |
| Light | `#2570C8` | `#0B7C72` | `#2267B8` | `#0A7269` | `#2570C8` | `#D5DFEB` | `#CDDAE9` |
| Plum Pink | `#AE72FF` | `#FF509D` | `#B47DFF` | `#FF5EA5` | `#AE72FF` | `#2B1C3C` | `#301F44` |
| Mono Light | `#171717` | `#555555` | `#151515` | `#4E4E4E` | `#171717` | `#E4E4E4` | `#DCDCDC` |
| Warm Ivory | `#B54F2B` | `#914120` | `#A74928` | `#853C1D` | `#B54F2B` | `#ECE1D8` | `#EADBD1` |
| Graphite Blue | `#569CD6` | `#4EC9B0` | `#64A4D9` | `#5CCDB6` | `#569CD6` | `#242F38` | `#26333E` |
| Paper Blue | `#0450A4` | `#008476` | `#044B98` | `#007A6D` | `#0450A4` | `#E3E9F0` | `#DAE3ED` |
| Charcoal Sky | `#4DAAFC` | `#4EC9B0` | `#5BB1FC` | `#5CCDB6` | `#4DAAFC` | `#222F3A` | `#243442` |
| White Azure | `#005EB6` | `#008376` | `#0057A9` | `#007A6D` | `#005EB6` | `#E2EAF1` | `#D9E4EF` |
| Soft Lilac | `#705697` | `#4B69C6` | `#674F8B` | `#4561B6` | `#705697` | `#E2E0E5` | `#DDDAE2` |
| Deep Sea Blue | `#80BAFF` | `#99FFFF` | `#8AC0FF` | `#A1FFFF` | `#80BAFF` | `#0F1F31` | `#142539` |
| Roasted Amber | `#F79A32` | `#F06431` | `#F8A242` | `#F17041` | `#F79A32` | `#382612` | `#402B13` |
| Crimson Dark | `#FF6262` | `#FEC758` | `#FF6F6F` | `#FECB65` | `#FF6262` | `#510F0F` | `#581212` |
| Royal Navy | `#BBDAFF` | `#99FFFF` | `#C0DDFF` | `#A1FFFF` | `#BBDAFF` | `#1A3960` | `#203F66` |
| Violet Dusk | `#BD93F9` | `#8BE9FD` | `#C29CF9` | `#94EBFD` | `#BD93F9` | `#3C364F` | `#413A56` |
| Olive Neon | `#F92672` | `#AE81FF` | `#F9377D` | `#B48BFF` | `#F92672` | `#3C2227` | `#44222A` |
| Rust Charcoal | `#CE6700` | `#9872A2` | `#D27314` | `#A07DA9` | `#CE6700` | `#322416` | `#382715` |
| Slate Blue | `#61AFEF` | `#56B6C2` | `#6EB5F0` | `#64BCC7` | `#61AFEF` | `#2B3B4A` | `#2D4051` |
| Slate Blue Light | `#3B6EDF` | `#017CB1` | `#3767D1` | `#0174A6` | `#3B6EDF` | `#E3E7F2` | `#DCE2F2` |
| Slate Vivid | `#61AFEF` | `#56B6C2` | `#6EB5F0` | `#64BCC7` | `#61AFEF` | `#2B3B4A` | `#2D4051` |
| Slate Vivid Deep | `#61AFEF` | `#56B6C2` | `#6EB5F0` | `#64BCC7` | `#61AFEF` | `#283645` | `#2A3B4C` |
| Ink Blue | `#58A6FF` | `#BC8CFF` | `#65ADFF` | `#C195FF` | `#58A6FF` | `#152231` | `#182739` |
| Ink Blue Light | `#0969DA` | `#8250DF` | `#0861C9` | `#784ACD` | `#0969DA` | `#E3EBF5` | `#DAE6F4` |
| Ink Blue Soft | `#539BF5` | `#B083F0` | `#61A3F6` | `#B68DF1` | `#539BF5` | `#253447` | `#27384E` |
| Tidepool Dark | `#268BD2` | `#2AA198` | `#3794D6` | `#3BA9A0` | `#268BD2` | `#07374B` | `#083B51` |
| Tidepool Light | `#2179B7` | `#21827B` | `#1F71AB` | `#1F7973` | `#2179B7` | `#E3E6DC` | `#DBE2DC` |
| Glacier Blue | `#88C0D0` | `#8FBCBB` | `#92C5D4` | `#98C1C0` | `#88C0D0` | `#394752` | `#3C4C57` |
| Neon Indigo | `#7AA2F7` | `#7DCFFF` | `#85A9F8` | `#87D3FF` | `#7AA2F7` | `#242A3E` | `#272F45` |
| Indigo Slate | `#7AA2F7` | `#73DACA` | `#85A9F8` | `#7EDDCE` | `#7AA2F7` | `#2E3753` | `#313B5A` |
| Indigo Mist | `#34548A` | `#0F4B6E` | `#304D7F` | `#0E4565` | `#34548A` | `#C0C3CE` | `#BABECB` |
| Pastel Dusk | `#CBA6F7` | `#89DCEB` | `#CFADF8` | `#92DFED` | `#CBA6F7` | `#322D44` | `#38324B` |
| Pastel Twilight | `#C6A0F6` | `#91D7E3` | `#CBA8F7` | `#9ADAE5` | `#C6A0F6` | `#38354F` | `#3E3956` |
| Pastel Haze | `#CA9EE6` | `#99D1DB` | `#CEA6E8` | `#A1D5DE` | `#CA9EE6` | `#45415A` | `#4A4560` |
| Pastel Dawn | `#8638EC` | `#158187` | `#7D34DC` | `#13797E` | `#8638EC` | `#DEDAED` | `#DBD4ED` |
| Harvest Dark | `#FABD2F` | `#8EC07C` | `#FAC240` | `#97C586` | `#FABD2F` | `#3D3524` | `#453A24` |
| Harvest Light | `#AF3A03` | `#8F3F71` | `#A13503` | `#843A68` | `#AF3A03` | `#ECDAB1` | `#EAD4AA` |
| Midnight Harbor | `#82AAFF` | `#7FDBCA` | `#8CB1FF` | `#89DECE` | `#82AAFF` | `#12273F` | `#162C47` |
| Daylight Harbor | `#4572CF` | `#078562` | `#406AC0` | `#067C5B` | `#4572CF` | `#E4E8F1` | `#DEE3F0` |
| Steel Teal | `#82AAFF` | `#80CBC4` | `#8CB1FF` | `#8ACFC9` | `#82AAFF` | `#324255` | `#35465C` |
| Dusk Lavender | `#C792EA` | `#89DDFF` | `#CB9BEC` | `#92E0FF` | `#C792EA` | `#3C3851` | `#423C57` |
| Steel Carbon | `#82AAFF` | `#80CBC4` | `#8CB1FF` | `#8ACFC9` | `#82AAFF` | `#2C323F` | `#2F3747` |
| Steel Midnight | `#82AAFF` | `#80CBC4` | `#8CB1FF` | `#8ACFC9` | `#82AAFF` | `#1B2232` | `#1F273A` |
| Steel Paper | `#5875A6` | `#2A8086` | `#526D9B` | `#28787D` | `#5875A6` | `#E4E8ED` | `#DEE3EB` |
| Amber Night | `#E6B450` | `#F07178` | `#E8BA5E` | `#F17C83` | `#E6B450` | `#242019` | `#2C261B` |
| Amber Day | `#9F6A00` | `#B95757` | `#946200` | `#AC5151` | `#9F6A00` | `#EBE6DD` | `#E9E1D3` |
| Amber Dusk | `#FFCC66` | `#F28779` | `#FFD072` | `#F39184` | `#FFCC66` | `#363430` | `#3E3A32` |
| Sapphire Gold | `#FFC600` | `#FF9D00` | `#FFCB14` | `#FFA514` | `#FFC600` | `#324037` | `#3A4535` |
| Neon Sunset | `#FF7EDB` | `#F97E72` | `#FF88DE` | `#F9887D` | `#FF7EDB` | `#3F2B45` | `#472E4B` |
| Aubergine | `#E95420` | `#AD7FA8` | `#EB6232` | `#B489AF` | `#E95420` | `#40121F` | `#47151F` |
| Rose Dusk | `#EBBCBA` | `#C4A7E7` | `#EDC1C0` | `#C9AEE9` | `#EBBCBA` | `#302832` | `#372E37` |
| Rose Twilight | `#EA9A97` | `#C4A7E7` | `#ECA29F` | `#C9AEE9` | `#EA9A97` | `#3C2E3D` | `#433241` |
| Rose Morning | `#A46360` | `#806D96` | `#995C59` | `#78658C` | `#A46360` | `#EEDFDB` | `#EDD9D5` |
| Moss Dark | `#A7C080` | `#7FBBB3` | `#AEC58A` | `#89C0B9` | `#A7C080` | `#3C4640` | `#404B43` |
| Moss Light | `#6D7C01` | `#298361` | `#667401` | `#277A5B` | `#6D7C01` | `#EAE7C9` | `#E5E4BF` |
| Sumi Indigo | `#7E9CD8` | `#7AA89F` | `#88A4DB` | `#85AFA7` | `#7E9CD8` | `#2B303F` | `#2E3445` |
| Sumi Ash | `#8BA4B0` | `#8EA4A2` | `#94ABB6` | `#97ABA9` | `#8BA4B0` | `#26282A` | `#2A2D2F` |
| Sumi Parchment | `#4D699B` | `#597B75` | `#47618F` | `#52716C` | `#4D699B` | `#DDD9B5` | `#D7D4B4` |
| Coral Night | `#E95678` | `#B877DB` | `#EB6483` | `#BE82DE` | `#E95678` | `#34222D` | `#3B2430` |
| Coral Day | `#C64966` | `#945FB0` | `#B94460` | `#8A59A5` | `#C64966` | `#F2DADA` | `#F2D3D5` |
| Electric Mint | `#00E8C6` | `#7CB7FF` | `#14EACB` | `#86BDFF` | `#00E8C6` | `#1A393B` | `#194041` |
| Seafoam Night | `#5DE4C7` | `#ADD7FF` | `#6AE6CB` | `#B4DAFF` | `#5DE4C7` | `#1F3236` | `#21393C` |
| Seafoam Slate | `#5DE4C7` | `#ADD7FF` | `#6AE6CB` | `#B4DAFF` | `#5DE4C7` | `#273C41` | `#294346` |
| Peach Noir | `#FFC799` | `#FF8080` | `#FFCBA1` | `#FF8A8A` | `#FFC799` | `#2B241F` | `#332B24` |
| Plain Graphite | `#79B8FF` | `#B392F0` | `#84BEFF` | `#B99BF1` | `#79B8FF` | `#262E36` | `#29343E` |
| Plain Paper | `#5E66E6` | `#8F5EBE` | `#5760D7` | `#8558B2` | `#5E66E6` | `#EBEBF7` | `#E6E6F7` |
| Umber Graphite | `#CC8242` | `#FFC66D` | `#D08C51` | `#FFCB79` | `#CC8242` | `#3B2F25` | `#413226` |
| Midnight Orchid | `#B58CFF` | `#FF8FC7` | `#BB95FF` | `#FF98CB` | `#B58CFF` | `#271F36` | `#2D233E` |
| Ember Coal | `#FF8A4C` | `#FFC25C` | `#FF935A` | `#FFC769` | `#FF8A4C` | `#301E15` | `#382217` |
| Pine Shadow | `#5FD39A` | `#8FD8C8` | `#6CD7A2` | `#98DBCC` | `#5FD39A` | `#182D22` | `#1B3427` |
| Frozen Lake | `#6FB7FF` | `#7FE0E6` | `#7BBDFF` | `#89E2E8` | `#6FB7FF` | `#182634` | `#1B2C3C` |
| Berry Wine | `#E777C8` | `#FF9E8A` | `#E982CC` | `#FFA693` | `#E777C8` | `#311C2B` | `#382031` |
| Copper Patina | `#4FC9B5` | `#8FD98A` | `#5DCDBB` | `#98DC93` | `#4FC9B5` | `#172C28` | `#19322E` |
| Pitch Black | `#7AB8FF` | `#9AE6C0` | `#85BEFF` | `#A2E8C5` | `#7AB8FF` | `#0F161F` | `#131C28` |
| Lavender Fog | `#A9A5FF` | `#86D6E8` | `#B0ACFF` | `#90D9EA` | `#A9A5FF` | `#3A3A54` | `#3E3E5B` |
| Golden Hour | `#F2B33D` | `#F28B5B` | `#F3B94D` | `#F39468` | `#F2B33D` | `#322814` | `#3A2E16` |
| Open Sea | `#3FB8F0` | `#4FE0C8` | `#4EBEF1` | `#5DE2CC` | `#3FB8F0` | `#0E2D41` | `#103348` |
| Matcha Night | `#A8CF5A` | `#6FCFA0` | `#AFD367` | `#7BD3A8` | `#A8CF5A` | `#272F1A` | `#2C351D` |
| Graphite Mono | `#E0E0E0` | `#A0A0A0` | `#E2E2E2` | `#A8A8A8` | `#E0E0E0` | `#2C2C2C` | `#333333` |
| Cyber Lime | `#B6F03C` | `#3CE6C0` | `#BCF14C` | `#4CE8C5` | `#B6F03C` | `#202A14` | `#263216` |
| Northern Glow | `#5EE6B0` | `#5ED6E6` | `#6BE8B6` | `#6BD9E8` | `#5EE6B0` | `#172B2E` | `#1A3233` |
| Sakura Night | `#F5A3C0` | `#C9A5F5` | `#F6AAC5` | `#CDACF6` | `#F5A3C0` | `#33232A` | `#3B2830` |
| Deep Teal | `#4DD6C8` | `#8FE38F` | `#5BD9CC` | `#98E598` | `#4DD6C8` | `#123333` | `#143A39` |
| Dark Cocoa | `#D9A066` | `#A8C686` | `#DCA872` | `#AFCB90` | `#D9A066` | `#372A20` | `#3D2F23` |
| Ultraviolet | `#8C7CFF` | `#5CC8FF` | `#9586FF` | `#69CCFF` | `#8C7CFF` | `#211D3F` | `#252147` |
| Morning Mist | `#2D79B6` | `#1D827A` | `#2A71AA` | `#1B7972` | `#2D79B6` | `#DBE5EC` | `#D3E0EA` |
| Linen | `#9A591C` | `#A16926` | `#90531A` | `#966223` | `#9A591C` | `#E7DDCD` | `#E4D7C5` |
| Mint Cream | `#1E8558` | `#1C7E8D` | `#1C7C52` | `#1A7584` | `#1E8558` | `#D7E7DF` | `#D0E3DA` |
| Peach Blossom | `#B74689` | `#B95A28` | `#A9417F` | `#AB5425` | `#B74689` | `#EFDDDE` | `#EDD7DB` |
| Sky Paper | `#1F6EE8` | `#0D7F9D` | `#1D66D8` | `#0C7792` | `#1F6EE8` | `#E4EBF5` | `#DCE6F5` |
| Lavender Milk | `#7447D1` | `#3F6FD8` | `#6B41C0` | `#3A66C7` | `#7447D1` | `#E4DDF0` | `#E0D7EF` |
| Desert Sage | `#5B7B2A` | `#2E7F74` | `#547127` | `#2A756B` | `#5B7B2A` | `#DBD9C6` | `#D5D5BF` |
| Lemon Chiffon | `#8A6A00` | `#5F7A1A` | `#7F6200` | `#577018` | `#8A6A00` | `#EAE3C2` | `#E6DEBA` |
| Slate Day | `#3559A8` | `#1F7F88` | `#31529B` | `#1D757D` | `#3559A8` | `#D2D9E3` | `#CCD4E1` |
| Sea Glass | `#0E8282` | `#2A77C0` | `#0D7979` | `#276EB2` | `#0E8282` | `#D4E6E5` | `#CCE2E1` |
| Orchid Day | `#A23DB0` | `#6A4FD6` | `#9538A2` | `#6249C5` | `#A23DB0` | `#ECDEED` | `#E9D8EB` |
| Cocoa Cream | `#7A4A2A` | `#9A5E1A` | `#704427` | `#8E5618` | `#7A4A2A` | `#E1D7CF` | `#DDD1C8` |

</details>

<details><summary>강조와 상태 / Accents and status</summary>

| 테마 / Theme | 주 강조<br>AccentBlue | 보조 강조<br>AccentTeal | 세 번째 강조<br>AccentViolet | 정상<br>StatusGreen | 대기·재시도<br>StatusAmber | 실패<br>StatusRed | 유휴<br>StatusIdle |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Dark | `#2BC7B5` | `#5BDCCB` | `#78A9EE` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#8D9195` |
| Light | `#0A6A62` | `#096A62` | `#1F5FAA` | `#156C46` | `#815600` | `#B91E29` | `#5C5F65` |
| Plum Pink | `#AE72FF` | `#FF509D` | `#E695FF` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#9D94A2` |
| Mono Light | `#171717` | `#555555` | `#454545` | `#166F48` | `#845800` | `#BD1F2A` | `#616161` |
| Warm Ivory | `#A14626` | `#914120` | `#915137` | `#167048` | `#855900` | `#BF1F2A` | `#65615D` |
| Graphite Blue | `#5B9FD7` | `#4EC9B0` | `#C586C0` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#999999` |
| Paper Blue | `#0451A5` | `#007165` | `#A800D2` | `#17734A` | `#895C00` | `#C4202C` | `#646464` |
| Charcoal Sky | `#4DAAFC` | `#4EC9B0` | `#C586C0` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#9A9A9A` |
| White Azure | `#005FB8` | `#007266` | `#7749CD` | `#17734A` | `#8A5C00` | `#C5202C` | `#656565` |
| Soft Lilac | `#6E5494` | `#356D1E` | `#7A3E9D` | `#166E47` | `#845800` | `#BC1F2A` | `#606060` |
| Deep Sea Blue | `#80BAFF` | `#99FFFF` | `#D778FF` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#7A8BAA` |
| Roasted Amber | `#F79A32` | `#8AB1B0` | `#B28D8F` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#A6937D` |
| Crimson Dark | `#FF6262` | `#9DF39F` | `#FEC758` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#AA9292` |
| Royal Navy | `#BBDAFF` | `#99FFFF` | `#EBBBFF` | `#66D9A6` | `#F6C76A` | `#FF838D` | `#9BAABC` |
| Violet Dusk | `#BE95F9` | `#8BE9FD` | `#FF7AC6` | `#66D9A6` | `#F6C76A` | `#FF838D` | `#A8A9AA` |
| Olive Neon | `#FB76A6` | `#B68DFF` | `#66D9EF` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#A2A39D` |
| Rust Charcoal | `#D67F28` | `#A989B1` | `#7397BD` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#939493` |
| Slate Blue | `#61AFEF` | `#56B6C2` | `#D191E3` | `#66D9A6` | `#F6C76A` | `#FF838D` | `#A5A9B0` |
| Slate Blue Light | `#3360C2` | `#016B99` | `#A626A4` | `#17734A` | `#895C00` | `#C4202C` | `#646467` |
| Slate Vivid | `#61AFEF` | `#56B6C2` | `#D191E3` | `#66D9A6` | `#F6C76A` | `#FF838D` | `#A5A9B0` |
| Slate Vivid Deep | `#61AFEF` | `#56B6C2` | `#CD89E1` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#9EA3AA` |
| Ink Blue | `#58A6FF` | `#3FB950` | `#BC8CFF` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#878D93` |
| Ink Blue Light | `#0963CE` | `#187633` | `#784ACE` | `#17754C` | `#8C5D00` | `#C7212C` | `#646769` |
| Ink Blue Soft | `#5EA2F6` | `#62B165` | `#B68CF1` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#99A0A7` |
| Tidepool Dark | `#58A6DC` | `#49AFA7` | `#979AD5` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#91A2A5` |
| Tidepool Light | `#1C689D` | `#1D6F69` | `#595DA1` | `#167149` | `#875A00` | `#C2202B` | `#5F6563` |
| Glacier Blue | `#8BC1D1` | `#97C1C0` | `#CBB1C6` | `#66D9A6` | `#F6C76A` | `#FF9EA6` | `#B5B9C1` |
| Neon Indigo | `#7AA2F7` | `#7DCFFF` | `#BB9AF7` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#9196A9` |
| Indigo Slate | `#7EA5F7` | `#73DACA` | `#BB9AF7` | `#66D9A6` | `#F6C76A` | `#FF7E88` | `#A0A5B8` |
| Indigo Mist | `#304D7F` | `#0F4B6E` | `#554672` | `#125939` | `#6A4700` | `#981922` | `#4A4D59` |
| Pastel Dusk | `#CBA6F7` | `#89DCEB` | `#F5C2E7` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#989DB1` |
| Pastel Twilight | `#C6A0F6` | `#91D7E3` | `#F5BDE6` | `#66D9A6` | `#F6C76A` | `#FF808A` | `#A1A6BB` |
| Pastel Haze | `#CFA8E8` | `#99D1DB` | `#F4B8E4` | `#66D9A6` | `#F6C76A` | `#FF9BA3` | `#B1B6C9` |
| Pastel Dawn | `#7933D5` | `#10686D` | `#8B4679` | `#156B45` | `#805600` | `#B81E29` | `#5C5D68` |
| Harvest Dark | `#FABD2F` | `#8EC07C` | `#D792A5` | `#66D9A6` | `#F6C76A` | `#FF7C86` | `#ACA590` |
| Harvest Light | `#A73703` | `#37674A` | `#8F3F71` | `#156B45` | `#7F5500` | `#B61E28` | `#615D50` |
| Midnight Harbor | `#82AAFF` | `#7FDBCA` | `#C792EA` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#8793A1` |
| Daylight Harbor | `#3C63B3` | `#067354` | `#8C45B2` | `#17734A` | `#8A5C00` | `#C5202C` | `#65646D` |
| Steel Teal | `#8CB1FF` | `#80CBC4` | `#CEA0ED` | `#66D9A6` | `#F6C76A` | `#FF929B` | `#A6B4B6` |
| Dusk Lavender | `#C997EB` | `#89DDFF` | `#F38E94` | `#66D9A6` | `#F6C76A` | `#FF8791` | `#A7AABA` |
| Steel Carbon | `#82AAFF` | `#80CBC4` | `#C792EA` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#9AA4A4` |
| Steel Midnight | `#82AAFF` | `#80CBC4` | `#C792EA` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#8A8D9D` |
| Steel Paper | `#4C6691` | `#256F74` | `#9039C9` | `#17734A` | `#8A5C00` | `#C5202C` | `#5D666A` |
| Amber Night | `#E6B450` | `#39BAE6` | `#D2A6FF` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#8D8D8C` |
| Amber Day | `#895B00` | `#266999` | `#765893` | `#17734A` | `#895C00` | `#C4202C` | `#636568` |
| Amber Dusk | `#FFCC66` | `#73D0FF` | `#D4BFFF` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#A3A4A4` |
| Sapphire Gold | `#FFC600` | `#02BCFF` | `#FF9D00` | `#66D9A6` | `#F6C76A` | `#FF8F98` | `#A6B1B8` |
| Neon Sunset | `#FF7EDB` | `#36F9F6` | `#B893CE` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#A09EA6` |
| Aubergine | `#EB6738` | `#AE81A9` | `#729FCF` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#A0919A` |
| Rose Dusk | `#EBBCBA` | `#9CCFD8` | `#C4A7E7` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#9896A7` |
| Rose Twilight | `#EA9A97` | `#9CCFD8` | `#C4A7E7` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#9F9EB0` |
| Rose Morning | `#895351` | `#3D6870` | `#6C5B7F` | `#166F48` | `#855900` | `#BE1F2A` | `#64606E` |
| Moss Dark | `#A7C080` | `#8AC1B9` | `#DCA8C1` | `#66D9A6` | `#F6C76A` | `#FF9AA2` | `#B9B7AD` |
| Moss Light | `#5E6B01` | `#247154` | `#994880` | `#17734A` | `#895C00` | `#C4202C` | `#626563` |
| Sumi Indigo | `#7E9CD8` | `#7AA89F` | `#A694C3` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#9F9C90` |
| Sumi Ash | `#8BA4B0` | `#8EA4A2` | `#8A93A8` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#929491` |
| Sumi Parchment | `#435B87` | `#46605C` | `#624C83` | `#156843` | `#7C5300` | `#B21D28` | `#5D5B55` |
| Coral Night | `#EC6A88` | `#26BBD9` | `#EE64AC` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#929598` |
| Coral Day | `#A33C54` | `#15697A` | `#99406F` | `#166D46` | `#825700` | `#BB1F29` | `#635F61` |
| Electric Mint | `#00E8C6` | `#7CB7FF` | `#FF6DCE` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#A5A2AA` |
| Seafoam Night | `#5DE4C7` | `#ADD7FF` | `#F087BD` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#999DAD` |
| Seafoam Slate | `#5DE4C7` | `#ADD7FF` | `#F088BE` | `#66D9A6` | `#F6C76A` | `#FF848E` | `#A5A9B8` |
| Peach Noir | `#FFC799` | `#99FFE4` | `#FF8080` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#9D9D9D` |
| Plain Graphite | `#79B8FF` | `#FFAB70` | `#B392F0` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#9A9A9A` |
| Plain Paper | `#545BCE` | `#2F745D` | `#7F55AA` | `#18774C` | `#8D5F00` | `#CA212D` | `#686868` |
| Umber Graphite | `#D18E54` | `#7EA1C4` | `#AF93BE` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#9D9D9D` |
| Midnight Orchid | `#B58CFF` | `#FF8FC7` | `#8FA8FF` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#908C9B` |
| Ember Coal | `#FF8A4C` | `#FFC25C` | `#E58FB0` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#958C84` |
| Pine Shadow | `#5FD39A` | `#8FD8C8` | `#9DB7F0` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#8D9990` |
| Frozen Lake | `#6FB7FF` | `#7FE0E6` | `#A9A2FF` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#89929D` |
| Berry Wine | `#E777C8` | `#FF9E8A` | `#B49CFF` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#988A93` |
| Copper Patina | `#4FC9B5` | `#E0A068` | `#8FB4E8` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#8E9693` |
| Pitch Black | `#7AB8FF` | `#9AE6C0` | `#C7A6FF` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#838383` |
| Lavender Fog | `#A9A5FF` | `#86D6E8` | `#E3A3E0` | `#66D9A6` | `#F6C76A` | `#FF8993` | `#AAABB7` |
| Golden Hour | `#F2B33D` | `#F28B5B` | `#D9A0C8` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#9E9687` |
| Open Sea | `#3FB8F0` | `#4FE0C8` | `#8FA0FF` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#879AA9` |
| Matcha Night | `#A8CF5A` | `#6FCFA0` | `#C9A8E0` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#969B8C` |
| Graphite Mono | `#E0E0E0` | `#A0A0A0` | `#B8B8B8` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#9B9B9B` |
| Cyber Lime | `#B6F03C` | `#3CE6C0` | `#7FB0FF` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#8E9891` |
| Northern Glow | `#5EE6B0` | `#6FB0FF` | `#C58CFF` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#8F95A1` |
| Sakura Night | `#F5A3C0` | `#C9A5F5` | `#9FC0F5` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#9E9196` |
| Deep Teal | `#4DD6C8` | `#8FE38F` | `#8FB8F5` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#8BA0A1` |
| Dark Cocoa | `#D9A066` | `#A8C686` | `#C9A0C0` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#A1978F` |
| Ultraviolet | `#8C7CFF` | `#5CC8FF` | `#E08CFF` | `#66D9A6` | `#F6C76A` | `#FF7B86` | `#8E8AA4` |
| Morning Mist | `#26669A` | `#186E68` | `#6D52AC` | `#167048` | `#855900` | `#BF1F2A` | `#5D636A` |
| Linen | `#8B5019` | `#27695A` | `#784E8A` | `#156C46` | `#815600` | `#B91E29` | `#635E57` |
| Mint Cream | `#19704A` | `#186C7A` | `#6059A7` | `#167048` | `#865A00` | `#C0202B` | `#5A655E` |
| Peach Blossom | `#9F3D77` | `#994B21` | `#6C52A6` | `#166F48` | `#845800` | `#BD1F2A` | `#6A5F5C` |
| Sky Paper | `#1B62D0` | `#0B708A` | `#774AD2` | `#17754C` | `#8C5D00` | `#C7212C` | `#63676D` |
| Lavender Milk | `#6F44C9` | `#345CB4` | `#943E8E` | `#166E47` | `#835800` | `#BB1F29` | `#625E6D` |
| Desert Sage | `#4A6322` | `#25655C` | `#734E7F` | `#156843` | `#7C5300` | `#B31D28` | `#5F5B52` |
| Lemon Chiffon | `#7B5E00` | `#536A17` | `#7E5283` | `#167048` | `#855900` | `#BF1F2A` | `#656251` |
| Slate Day | `#3558A7` | `#19656C` | `#6A49A6` | `#156843` | `#7C5300` | `#B31D28` | `#575C63` |
| Sea Glass | `#0C6D6D` | `#2364A2` | `#6354B3` | `#167048` | `#855900` | `#BF1F2A` | `#586465` |
| Orchid Day | `#9739A4` | `#654BCC` | `#A6396E` | `#166F48` | `#855900` | `#BE1F2A` | `#685F6B` |
| Cocoa Cream | `#7A4A2A` | `#825016` | `#704F7C` | `#156843` | `#7C5300` | `#B21D28` | `#625A56` |

</details>

## 터미널 ANSI 색 / Terminal ANSI colors

`ThemeCatalog`에 적힌 팔레트 값입니다. *기울임*은 터미널 배경과의 대비가 3:1보다 낮아, 그 배경 위 글자로 쓰일 때 화면에서만 밝기가 보정되는 색입니다. / Values as written in `ThemeCatalog`. *Italic* marks colors below 3:1 on the terminal background, which are lifted only while painting text.

<details><summary>일반색 0–7 / Normal</summary>

| 테마 / Theme | 검정 0 | 빨강 1 | 초록 2 | 노랑 3 | 파랑 4 | 자홍 5 | 청록 6 | 흰색 7 |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Dark | *`#111827`* | `#FF6B7A` | `#66D9A6` | `#F6C76A` | `#72A7FF` | `#C792EA` | `#6EE7D8` | `#D7E2F0` |
| Light | `#000000` | `#CD3131` | `#008000` | `#795E26` | `#0451A5` | `#BC05BC` | `#0598BC` | `#555555` |
| Plum Pink | *`#251930`* | `#FF7189` | `#66DFAD` | `#FFC86A` | `#91A6FF` | `#F77BDC` | `#67D9F0` | `#EADDF2` |
| Mono Light | `#000000` | `#CD3131` | `#008000` | `#795E26` | `#0451A5` | `#BC05BC` | `#0598BC` | `#555555` |
| Warm Ivory | `#302B26` | `#B63830` | `#367044` | `#865811` | `#315E99` | `#884A78` | `#176B70` | `#635B52` |
| Graphite Blue | *`#000000`* | `#CD3131` | `#0DBC79` | `#E5E510` | `#2472C8` | `#BC3FBC` | `#11A8CD` | `#E5E5E5` |
| Paper Blue | `#000000` | `#CD3131` | `#008000` | `#795E26` | `#0451A5` | `#BC05BC` | `#0598BC` | `#555555` |
| Charcoal Sky | *`#000000`* | `#CD3131` | `#0DBC79` | `#E5E510` | `#2472C8` | `#BC3FBC` | `#11A8CD` | `#E5E5E5` |
| White Azure | `#000000` | `#CD3131` | `#008000` | `#795E26` | `#0451A5` | `#BC05BC` | `#0598BC` | `#555555` |
| Soft Lilac | `#000000` | `#CD3131` | `#008000` | `#795E26` | `#0451A5` | `#BC05BC` | `#0598BC` | `#555555` |
| Deep Sea Blue | *`#111111`* | `#FF9DA4` | `#D1F1A9` | `#FFEEAD` | `#BBDAFF` | `#EBBBFF` | `#99FFFF` | `#CCCCCC` |
| Roasted Amber | *`#000000`* | `#CD3131` | `#0DBC79` | `#E5E510` | `#2472C8` | `#BC3FBC` | `#11A8CD` | `#E5E5E5` |
| Crimson Dark | *`#000000`* | `#CD3131` | `#0DBC79` | `#E5E510` | `#2472C8` | `#BC3FBC` | `#11A8CD` | `#E5E5E5` |
| Royal Navy | *`#111111`* | `#FF9DA4` | `#D1F1A9` | `#FFEEAD` | `#BBDAFF` | `#EBBBFF` | `#99FFFF` | `#CCCCCC` |
| Violet Dusk | *`#21222C`* | `#FF5555` | `#50FA7B` | `#F1FA8C` | `#BD93F9` | `#FF79C6` | `#8BE9FD` | `#F8F8F2` |
| Olive Neon | *`#333333`* | *`#C4265E`* | `#86B42B` | `#B3B42B` | `#6A7EC8` | `#8C6BC8` | `#56ADBC` | `#E3E3DD` |
| Rust Charcoal | *`#1E1E1E`* | `#C7444A` | `#98A64A` | `#D0B344` | `#6089B4` | `#9872A2` | `#5C9A9A` | `#C5C8C6` |
| Slate Blue | *`#1E2127`* | `#E06C75` | `#98C379` | `#E5C07B` | `#61AFEF` | `#C678DD` | `#56B6C2` | `#ABB2BF` |
| Slate Blue Light | `#383A42` | `#E45649` | `#50A14F` | `#C18401` | `#4078F2` | `#A626A4` | `#0184BC` | *`#A0A1A7`* |
| Slate Vivid | *`#3F4451`* | `#E05561` | `#8CC265` | `#D18F52` | `#4AA5F0` | `#C162DE` | `#42B3C2` | `#D7DAE0` |
| Slate Vivid Deep | *`#3F4451`* | `#E05561` | `#8CC265` | `#D18F52` | `#4AA5F0` | `#C162DE` | `#42B3C2` | `#D7DAE0` |
| Ink Blue | *`#484F58`* | `#FF7B72` | `#3FB950` | `#D29922` | `#58A6FF` | `#BC8CFF` | `#39C5CF` | `#B1BAC4` |
| Ink Blue Light | `#24292F` | `#CF222E` | `#116329` | `#4D2D00` | `#0969DA` | `#8250DF` | `#1B7C83` | `#6E7781` |
| Ink Blue Soft | *`#545D68`* | `#F47067` | `#57AB5A` | `#C69026` | `#539BF5` | `#B083F0` | `#39C5CF` | `#909DAB` |
| Tidepool Dark | *`#073642`* | `#DC322F` | `#859900` | `#B58900` | `#268BD2` | `#D33682` | `#2AA198` | `#EEE8D5` |
| Tidepool Light | `#073642` | `#DC322F` | *`#859900`* | *`#B58900`* | `#268BD2` | `#D33682` | *`#2AA198`* | *`#EEE8D5`* |
| Glacier Blue | *`#3B4252`* | `#BF616A` | `#A3BE8C` | `#EBCB8B` | `#81A1C1` | `#B48EAD` | `#88C0D0` | `#E5E9F0` |
| Neon Indigo | *`#15161E`* | `#F7768E` | `#9ECE6A` | `#E0AF68` | `#7AA2F7` | `#BB9AF7` | `#7DCFFF` | `#A9B1D6` |
| Indigo Slate | *`#15161E`* | `#F7768E` | `#9ECE6A` | `#E0AF68` | `#7AA2F7` | `#BB9AF7` | `#7DCFFF` | `#A9B1D6` |
| Indigo Mist | `#0F0F14` | `#8C4351` | `#485E30` | `#8F5E15` | `#34548A` | `#5A4A78` | `#0F4B6E` | *`#9699A3`* |
| Pastel Dusk | *`#45475A`* | `#F38BA8` | `#A6E3A1` | `#F9E2AF` | `#89B4FA` | `#F5C2E7` | `#94E2D5` | `#BAC2DE` |
| Pastel Twilight | *`#494D64`* | `#ED8796` | `#A6DA95` | `#EED49F` | `#8AADF4` | `#F5BDE6` | `#8BD5CA` | `#B8C0E0` |
| Pastel Haze | *`#51576D`* | `#E78284` | `#A6D189` | `#E5C890` | `#8CAAEE` | `#F4B8E4` | `#81C8BE` | `#B5BFE2` |
| Pastel Dawn | `#5C5F77` | `#D20F39` | *`#40A02B`* | *`#DF8E1D`* | `#1E66F5` | *`#EA76CB`* | `#179299` | *`#ACB0BE`* |
| Harvest Dark | *`#282828`* | *`#CC241D`* | `#98971A` | `#D79921` | `#458588` | `#B16286` | `#689D6A` | `#A89984` |
| Harvest Light | *`#FBF1C7`* | `#CC241D` | *`#98971A`* | *`#D79921`* | `#458588` | `#B16286` | *`#689D6A`* | `#7C6F64` |
| Midnight Harbor | *`#011627`* | `#EF5350` | `#22DA6E` | `#ADDB67` | `#82AAFF` | `#C792EA` | `#21C7A8` | `#FFFFFF` |
| Daylight Harbor | `#403F53` | `#DE3D3B` | `#08916A` | *`#E0AF02`* | `#4876D6` | `#994CC3` | `#0C969B` | *`#90A7B2`* |
| Steel Teal | *`#263238`* | `#F07178` | `#C3E88D` | `#FFCB6B` | `#82AAFF` | `#C792EA` | `#89DDFF` | `#EEFFFF` |
| Dusk Lavender | *`#292D3E`* | `#F07178` | `#C3E88D` | `#FFCB6B` | `#82AAFF` | `#C792EA` | `#89DDFF` | `#A6ACCD` |
| Steel Carbon | *`#000000`* | `#F07178` | `#C3E88D` | `#FFCB6B` | `#82AAFF` | `#C792EA` | `#89DDFF` | `#EEFFFF` |
| Steel Midnight | *`#000000`* | `#F07178` | `#C3E88D` | `#FFCB6B` | `#82AAFF` | `#C792EA` | `#89DDFF` | `#EEFFFF` |
| Steel Paper | `#000000` | `#E53935` | *`#91B859`* | *`#E2931D`* | `#6182B8` | `#9C3EDA` | *`#39ADB5`* | *`#90A4AE`* |
| Amber Night | *`#01060E`* | `#F07178` | `#AAD94C` | `#FFB454` | `#59C2FF` | `#D2A6FF` | `#95E6CB` | `#BFBDB6` |
| Amber Day | `#5C6166` | *`#F07171`* | *`#86B300`* | *`#F2AE49`* | *`#399EE6`* | `#A37ACC` | *`#4CBF99`* | *`#ABB0B6`* |
| Amber Dusk | *`#191E2A`* | `#F28779` | `#D5FF80` | `#FFD173` | `#73D0FF` | `#D4BFFF` | `#95E6CB` | `#CCCAC2` |
| Sapphire Gold | *`#000000`* | `#FF0000` | `#3AD900` | `#FFC600` | `#0088FF` | `#FF628C` | `#80FCFF` | `#FFFFFF` |
| Neon Sunset | *`#241B2F`* | `#FE4450` | `#72F1B8` | `#F97E72` | `#03EDF9` | `#FF7EDB` | `#36F9F6` | `#F0EFF1` |
| Aubergine | *`#2E3436`* | *`#CC0000`* | `#4E9A06` | `#C4A000` | *`#3465A4`* | *`#75507B`* | `#06989A` | `#D3D7CF` |
| Rose Dusk | *`#26233A`* | `#EB6F92` | `#31748F` | `#F6C177` | `#9CCFD8` | `#C4A7E7` | `#EBBCBA` | `#E0DEF4` |
| Rose Twilight | *`#393552`* | `#EB6F92` | `#3E8FB0` | `#F6C177` | `#9CCFD8` | `#C4A7E7` | `#EA9A97` | `#E0DEF4` |
| Rose Morning | *`#F2E9E1`* | `#B4637A` | `#286983` | *`#EA9D34`* | `#56949F` | `#907AA9` | *`#D7827E`* | `#575279` |
| Moss Dark | *`#343F44`* | `#E67E80` | `#A7C080` | `#DBBC7F` | `#7FBBB3` | `#D699B6` | `#83C092` | `#D3C6AA` |
| Moss Light | `#5C6A72` | `#F85552` | *`#8DA101`* | *`#DFA000`* | `#3A94C5` | *`#DF69BA`* | *`#35A77C`* | *`#939F91`* |
| Sumi Indigo | *`#16161D`* | `#C34043` | `#76946A` | `#C0A36E` | `#7E9CD8` | `#957FB8` | `#6A9589` | `#C8C093` |
| Sumi Ash | *`#0D0C0C`* | `#C4746E` | `#8A9A7B` | `#C4B28A` | `#8BA4B0` | `#A292A3` | `#8EA4A2` | `#C8C093` |
| Sumi Parchment | `#1F1F28` | `#C84053` | `#6F894E` | `#77713F` | `#4D699B` | `#B35B79` | `#597B75` | `#545464` |
| Coral Night | *`#000000`* | `#E95678` | `#29D398` | `#FAB795` | `#26BBD9` | `#EE64AC` | `#59E1E3` | `#E5E5E5` |
| Coral Day | `#000000` | `#E95678` | *`#29D398`* | *`#FAB795`* | *`#26BBD9`* | *`#EE64AC`* | *`#59E1E3`* | `#555555` |
| Electric Mint | *`#000000`* | `#EE5D43` | `#96E072` | `#FFE66D` | `#7CB7FF` | `#FF00AA` | `#00E8C6` | `#E5E5E5` |
| Seafoam Night | *`#1B1E28`* | `#D0679D` | `#5DE4C7` | `#FFFAC2` | `#89DDFF` | `#F087BD` | `#89DDFF` | `#FFFFFF` |
| Seafoam Slate | *`#252B37`* | `#D0679D` | `#5DE4C7` | `#FFFAC2` | `#89DDFF` | `#F087BD` | `#89DDFF` | `#FFFFFF` |
| Peach Noir | *`#000000`* | `#CD3131` | `#0DBC79` | `#E5E510` | `#2472C8` | `#BC3FBC` | `#11A8CD` | `#E5E5E5` |
| Plain Graphite | *`#000000`* | `#CD3131` | `#0DBC79` | `#E5E510` | `#2472C8` | `#BC3FBC` | `#11A8CD` | `#E5E5E5` |
| Plain Paper | `#333333` | `#D32F2F` | *`#77CC00`* | *`#F29718`* | *`#E0E0E0`* | `#9966CC` | *`#4DBF99`* | *`#C7C7C7`* |
| Umber Graphite | *`#000000`* | `#CD3131` | `#0DBC79` | `#E5E510` | `#2472C8` | `#BC3FBC` | `#11A8CD` | `#E5E5E5` |
| Midnight Orchid | *`#221D2C`* | `#FF6B8B` | `#7EDCA2` | `#F2C879` | `#8FA8FF` | `#C99BFF` | `#72D6E3` | `#DCD6EA` |
| Ember Coal | *`#241C17`* | `#F0605A` | `#9CCB6B` | `#F2B84B` | `#6FA8DC` | `#C78BD1` | `#5FBFB0` | `#E6D9CC` |
| Pine Shadow | *`#18241E`* | `#E86B6B` | `#6FCF8E` | `#E0C36A` | `#6CA8E8` | `#B58AD6` | `#5CCFC0` | `#CFE0D3` |
| Frozen Lake | *`#17202B`* | `#F26D78` | `#78D19B` | `#EAC46E` | `#6FB7FF` | `#B79BF2` | `#63D3DE` | `#C9D6E5` |
| Berry Wine | *`#271823`* | `#F2667A` | `#7FD4A0` | `#EFC06E` | `#7FA6F5` | `#E079C9` | `#6FD0DC` | `#EBD9E4` |
| Copper Patina | *`#1B2422`* | `#E5716A` | `#7FCB8C` | `#E0A068` | `#6FA9D8` | `#B690D0` | `#4FC9B5` | `#D6E0DC` |
| Pitch Black | *`#1A1A1A`* | `#FF6B6B` | `#6BDB8F` | `#F0CF6B` | `#7AB8FF` | `#C7A6FF` | `#6BD6E0` | `#D0D0D0` |
| Lavender Fog | *`#363748`* | `#F08A9A` | `#9FD9A8` | `#EBCB8E` | `#8FB2F5` | `#C3A2F2` | `#86D6E8` | `#D9DAEA` |
| Golden Hour | *`#29231A`* | `#E8625A` | `#A6C96A` | `#F2B33D` | `#78A9D6` | `#C990C8` | `#6EC2AE` | `#EADFC8` |
| Open Sea | *`#0F2740`* | `#F2707A` | `#5FD6A0` | `#EBCB70` | `#3FB8F0` | `#A894F5` | `#4FE0C8` | `#C5DCEE` |
| Matcha Night | *`#222819`* | `#E5736B` | `#A8CF5A` | `#E3C567` | `#7FAEDB` | `#BF94D4` | `#6FCFA0` | `#DCE3CC` |
| Graphite Mono | *`#242424`* | `#E06C6C` | `#7CC48A` | `#D8BE6C` | `#7CA6D8` | `#B08CCB` | `#6CC4C4` | `#C8C8C8` |
| Cyber Lime | *`#151B19`* | `#FF5F7A` | `#B6F03C` | `#F5D547` | `#4FA8FF` | `#D27CFF` | `#3CE6C0` | `#D5E5DA` |
| Northern Glow | *`#18202F`* | `#F2708A` | `#5EE6B0` | `#F0D070` | `#6FB0FF` | `#C58CFF` | `#5ED6E6` | `#D3DAEA` |
| Sakura Night | *`#281E24`* | `#F0708A` | `#8FD6A8` | `#F0CB80` | `#8FB4F5` | `#C9A5F5` | `#7FD3D8` | `#F0DDE4` |
| Deep Teal | *`#12292D`* | `#EF7376` | `#8FE38F` | `#E8CB72` | `#62B4EB` | `#B49AE8` | `#4DD6C8` | `#CBE3E3` |
| Dark Cocoa | *`#2E2521`* | `#D9695F` | `#A8C686` | `#E0B870` | `#7FA4C9` | `#BD8FB8` | `#78BDAE` | `#E3D5C8` |
| Ultraviolet | *`#1C1833`* | `#FF6B8E` | `#6FE0A8` | `#F2D06B` | `#6F9CFF` | `#B58CFF` | `#5CC8FF` | `#DAD6F5` |
| Morning Mist | `#2B3640` | `#C23B45` | `#2E8552` | `#946A12` | `#2F6FB5` | `#8650B0` | `#1C8088` | *`#9AA7B2`* |
| Linen | `#3D362E` | `#B8433A` | `#4F7F36` | `#97690F` | `#3C6E9E` | `#8A5A9E` | `#2E7D6B` | *`#A89E8E`* |
| Mint Cream | `#25382D` | `#BF4048` | `#1F8A5B` | `#8C6D14` | `#2D72B0` | `#8553AE` | `#1C7F8F` | *`#98AC9F`* |
| Peach Blossom | `#3F302C` | `#C03A45` | `#3F8250` | `#9A6812` | `#3A6FB0` | `#B8478A` | `#22818A` | *`#AD9A94`* |
| Sky Paper | `#1F2933` | `#C7303D` | `#1E8449` | `#8F6A0A` | `#1F6FEB` | `#8A46C8` | `#0E8298` | *`#9BA6B2`* |
| Lavender Milk | `#322C45` | `#C2384F` | `#2F8558` | `#936B14` | `#3F6FD8` | `#7447D1` | `#1F8296` | *`#A29CB8`* |
| Desert Sage | `#37342A` | `#B5453C` | `#5B7B2A` | `#946C10` | `#3D6F9C` | `#8B5E99` | `#2E7F74` | *`#A39E8B`* |
| Lemon Chiffon | `#38351F` | `#B8442F` | `#5F7A1A` | `#8A6A00` | `#35709C` | `#8A5A8F` | `#2B7F70` | *`#A8A37C`* |
| Slate Day | `#26303A` | `#B93845` | `#2C7F4E` | `#8C6610` | `#3559A8` | `#7B4CAE` | `#1F7F88` | *`#93A0AD`* |
| Sea Glass | `#233638` | `#BE3C48` | `#2B8A55` | `#8C6C12` | `#2A78C2` | `#8452B0` | `#0F8A8A` | *`#96ADAD`* |
| Orchid Day | `#372A3D` | `#C23650` | `#34855A` | `#946A14` | `#4470CC` | `#A23DB0` | `#20828F` | *`#A898AE`* |
| Cocoa Cream | `#33281F` | `#B3423A` | `#4E7D3A` | `#936712` | `#3E6C99` | `#7F5A8C` | `#2D7C72` | *`#A5978B`* |

</details>

<details><summary>밝은색 8–15 / Bright</summary>

| 테마 / Theme | 검정 8 | 빨강 9 | 초록 10 | 노랑 11 | 파랑 12 | 자홍 13 | 청록 14 | 흰색 15 |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Dark | `#637083` | `#FF8793` | `#83E6BB` | `#FFDC8A` | `#93BDFF` | `#DDB3F4` | `#99F6E4` | `#FFFFFF` |
| Light | `#666666` | `#CD3131` | `#008000` | `#795E26` | `#0451A5` | `#BC05BC` | `#0598BC` | *`#A5A5A5`* |
| Plum Pink | `#95849F` | `#FF97A8` | `#93F1CA` | `#FFDB96` | `#B3C0FF` | `#FFA1E2` | `#98EFFA` | `#FFFFFF` |
| Mono Light | `#666666` | `#CD3131` | `#008000` | `#795E26` | `#0451A5` | `#BC05BC` | `#0598BC` | *`#A5A5A5`* |
| Warm Ivory | `#766C61` | `#C33D27` | `#447634` | `#94521E` | `#4165A5` | `#994A73` | `#147077` | `#81776C` |
| Graphite Blue | *`#666666`* | `#F14C4C` | `#23D18B` | `#F5F543` | `#3B8EEA` | `#D670D6` | `#29B8DB` | `#FFFFFF` |
| Paper Blue | `#666666` | `#CD3131` | `#008000` | `#795E26` | `#0451A5` | `#BC05BC` | `#0598BC` | *`#A5A5A5`* |
| Charcoal Sky | *`#666666`* | `#F14C4C` | `#23D18B` | `#F5F543` | `#3B8EEA` | `#D670D6` | `#29B8DB` | `#FFFFFF` |
| White Azure | `#666666` | `#CD3131` | `#008000` | `#795E26` | `#0451A5` | `#BC05BC` | `#0598BC` | *`#A5A5A5`* |
| Soft Lilac | `#666666` | `#CD3131` | `#008000` | `#795E26` | `#0451A5` | `#BC05BC` | `#0598BC` | *`#A5A5A5`* |
| Deep Sea Blue | *`#333333`* | `#FF7882` | `#B8F171` | `#FFE580` | `#80BAFF` | `#D778FF` | `#78FFFF` | `#FFFFFF` |
| Roasted Amber | *`#666666`* | `#F14C4C` | `#23D18B` | `#F5F543` | `#3B8EEA` | `#D670D6` | `#29B8DB` | `#FFFFFF` |
| Crimson Dark | `#666666` | `#F14C4C` | `#23D18B` | `#F5F543` | `#3B8EEA` | `#D670D6` | `#29B8DB` | `#FFFFFF` |
| Royal Navy | *`#333333`* | `#FF7882` | `#B8F171` | `#FFE580` | `#80BAFF` | `#D778FF` | `#78FFFF` | `#FFFFFF` |
| Violet Dusk | `#6272A4` | `#FF6E6E` | `#69FF94` | `#FFFFA5` | `#D6ACFF` | `#FF92DF` | `#A4FFFF` | `#FFFFFF` |
| Olive Neon | *`#666666`* | `#F92672` | `#A6E22E` | `#E2E22E` | `#819AFF` | `#AE81FF` | `#66D9EF` | `#F8F8F2` |
| Rust Charcoal | *`#666666`* | `#D8797C` | `#B3BE68` | `#E5CE78` | `#81A2BE` | `#B294BB` | `#8ABEB7` | `#F8F8F2` |
| Slate Blue | *`#5C6370`* | `#E06C75` | `#98C379` | `#E5C07B` | `#61AFEF` | `#C678DD` | `#56B6C2` | `#FFFFFF` |
| Slate Blue Light | `#696C77` | `#E45649` | `#50A14F` | `#C18401` | `#4078F2` | `#A626A4` | `#0184BC` | *`#F0F0F0`* |
| Slate Vivid | *`#4F5666`* | `#FF616E` | `#A5E075` | `#F0A45D` | `#4DC4FF` | `#DE73FF` | `#4CD1E0` | `#E6E6E6` |
| Slate Vivid Deep | *`#4F5666`* | `#FF616E` | `#A5E075` | `#F0A45D` | `#4DC4FF` | `#DE73FF` | `#4CD1E0` | `#E6E6E6` |
| Ink Blue | `#6E7681` | `#FFA198` | `#56D364` | `#E3B341` | `#79C0FF` | `#D2A8FF` | `#56D4DD` | `#F0F6FC` |
| Ink Blue Light | `#57606A` | `#A40E26` | `#1A7F37` | `#633C01` | `#218BFF` | `#A475F9` | `#3192AA` | `#8C959F` |
| Ink Blue Soft | *`#636E7B`* | `#FF938A` | `#6BC46D` | `#DAAB44` | `#6CB6FF` | `#DCBDFB` | `#56D4DD` | `#CDD9E5` |
| Tidepool Dark | *`#002B36`* | `#CB4B16` | *`#586E75`* | `#657B83` | `#839496` | `#6C71C4` | `#93A1A1` | `#FDF6E3` |
| Tidepool Light | `#002B36` | `#CB4B16` | `#586E75` | `#657B83` | *`#839496`* | `#6C71C4` | *`#93A1A1`* | *`#FDF6E3`* |
| Glacier Blue | *`#4C566A`* | `#BF616A` | `#A3BE8C` | `#EBCB8B` | `#81A1C1` | `#B48EAD` | `#8FBCBB` | `#ECEFF4` |
| Neon Indigo | *`#414868`* | `#F7768E` | `#9ECE6A` | `#E0AF68` | `#7AA2F7` | `#BB9AF7` | `#7DCFFF` | `#C0CAF5` |
| Indigo Slate | *`#414868`* | `#F7768E` | `#9ECE6A` | `#E0AF68` | `#7AA2F7` | `#BB9AF7` | `#7DCFFF` | `#C0CAF5` |
| Indigo Mist | *`#9699A3`* | `#8C4351` | `#485E30` | `#8F5E15` | `#34548A` | `#5A4A78` | `#0F4B6E` | *`#D5D6DB`* |
| Pastel Dusk | *`#585B70`* | `#F38BA8` | `#A6E3A1` | `#F9E2AF` | `#89B4FA` | `#F5C2E7` | `#94E2D5` | `#A6ADC8` |
| Pastel Twilight | *`#5B6078`* | `#ED8796` | `#A6DA95` | `#EED49F` | `#8AADF4` | `#F5BDE6` | `#8BD5CA` | `#A5ADCB` |
| Pastel Haze | *`#626880`* | `#E78284` | `#A6D189` | `#E5C890` | `#8CAAEE` | `#F4B8E4` | `#81C8BE` | `#A5ADCE` |
| Pastel Dawn | `#6C6F85` | `#D20F39` | *`#40A02B`* | *`#DF8E1D`* | `#1E66F5` | *`#EA76CB`* | `#179299` | *`#BCC0CC`* |
| Harvest Dark | `#928374` | `#FB4934` | `#B8BB26` | `#FABD2F` | `#83A598` | `#D3869B` | `#8EC07C` | `#EBDBB2` |
| Harvest Light | `#928374` | `#9D0006` | `#79740E` | `#B57614` | `#076678` | `#8F3F71` | `#427B58` | `#3C3836` |
| Midnight Harbor | *`#575656`* | `#EF5350` | `#22DA6E` | `#FAD430` | `#82AAFF` | `#C792EA` | `#7FDBCA` | `#FFFFFF` |
| Daylight Harbor | *`#989FB1`* | `#DE3D3B` | `#08916A` | *`#E0AF02`* | `#4876D6` | `#994CC3` | `#0C969B` | *`#D6DEEB`* |
| Steel Teal | *`#546E7A`* | `#F07178` | `#C3E88D` | `#FFCB6B` | `#82AAFF` | `#C792EA` | `#89DDFF` | `#FFFFFF` |
| Dusk Lavender | *`#676E95`* | `#F07178` | `#C3E88D` | `#FFCB6B` | `#82AAFF` | `#C792EA` | `#89DDFF` | `#FFFFFF` |
| Steel Carbon | *`#546E7A`* | `#F07178` | `#C3E88D` | `#FFCB6B` | `#82AAFF` | `#C792EA` | `#89DDFF` | `#FFFFFF` |
| Steel Midnight | `#546E7A` | `#F07178` | `#C3E88D` | `#FFCB6B` | `#82AAFF` | `#C792EA` | `#89DDFF` | `#FFFFFF` |
| Steel Paper | `#546E7A` | `#E53935` | *`#91B859`* | *`#E2931D`* | `#6182B8` | `#945EB8` | *`#39ADB5`* | *`#FFFFFF`* |
| Amber Night | *`#565B66`* | `#F07178` | `#AAD94C` | `#FFB454` | `#59C2FF` | `#D2A6FF` | `#95E6CB` | `#F3F4F5` |
| Amber Day | `#8A9199` | *`#F07171`* | *`#86B300`* | *`#F2AE49`* | *`#399EE6`* | `#A37ACC` | *`#4CBF99`* | *`#F8F9FA`* |
| Amber Dusk | `#707A8C` | `#F28779` | `#D5FF80` | `#FFD173` | `#73D0FF` | `#D4BFFF` | `#95E6CB` | `#F3F4F5` |
| Sapphire Gold | *`#555555`* | `#FF628C` | `#A5FF90` | `#FFFF00` | `#9EFFFF` | `#FF9D00` | `#80FCFF` | `#FFFFFF` |
| Neon Sunset | *`#614D85`* | `#FE4450` | `#72F1B8` | `#FFEA00` | `#03EDF9` | `#FF7EDB` | `#36F9F6` | `#FFFFFF` |
| Aubergine | *`#555753`* | `#EF2929` | `#8AE234` | `#FCE94F` | `#729FCF` | `#AD7FA8` | `#34E2E2` | `#EEEEEC` |
| Rose Dusk | `#908CAA` | `#EB6F92` | `#31748F` | `#F6C177` | `#9CCFD8` | `#C4A7E7` | `#EBBCBA` | `#E0DEF4` |
| Rose Twilight | `#908CAA` | `#EB6F92` | `#3E8FB0` | `#F6C177` | `#9CCFD8` | `#C4A7E7` | `#EA9A97` | `#E0DEF4` |
| Rose Morning | `#797593` | `#B4637A` | `#286983` | *`#EA9D34`* | `#56949F` | `#907AA9` | *`#D7827E`* | `#575279` |
| Moss Dark | `#859289` | `#E67E80` | `#A7C080` | `#DBBC7F` | `#7FBBB3` | `#D699B6` | `#83C092` | `#D3C6AA` |
| Moss Light | `#5C6A72` | `#F85552` | *`#8DA101`* | *`#DFA000`* | `#3A94C5` | *`#DF69BA`* | *`#35A77C`* | *`#F4F0D9`* |
| Sumi Indigo | `#727169` | `#E82424` | `#98BB6C` | `#E6C384` | `#7FB4CA` | `#938AA9` | `#7AA89F` | `#DCD7BA` |
| Sumi Ash | `#A6A69C` | `#E46876` | `#87A987` | `#E6C384` | `#7FB4CA` | `#938AA9` | `#7AA89F` | `#C5C9C5` |
| Sumi Parchment | *`#8A8980`* | `#D7474B` | *`#6E915F`* | `#836F4A` | *`#6693BF`* | `#624C83` | `#5E857A` | `#43436C` |
| Coral Night | *`#666666`* | `#EC6A88` | `#3FDAA4` | `#FBC3A7` | `#3FC4DE` | `#F075B5` | `#6BE4E6` | `#FFFFFF` |
| Coral Day | `#666666` | *`#EC6A88`* | *`#3FDAA4`* | *`#FBC3A7`* | *`#3FC4DE`* | *`#F075B5`* | *`#6BE4E6`* | *`#A5A5A5`* |
| Electric Mint | *`#666666`* | `#EE5D43` | `#96E072` | `#FFE66D` | `#7CB7FF` | `#FF00AA` | `#00E8C6` | `#FFFFFF` |
| Seafoam Night | `#A6ACCD` | `#D0679D` | `#5DE4C7` | `#FFFAC2` | `#ADD7FF` | `#F087BD` | `#ADD7FF` | `#FFFFFF` |
| Seafoam Slate | `#A6ACCD` | `#D0679D` | `#5DE4C7` | `#FFFAC2` | `#ADD7FF` | `#F087BD` | `#ADD7FF` | `#FFFFFF` |
| Peach Noir | `#666666` | `#F14C4C` | `#23D18B` | `#F5F543` | `#3B8EEA` | `#D670D6` | `#29B8DB` | `#FFFFFF` |
| Plain Graphite | *`#5C5C5C`* | `#F14C4C` | `#23D18B` | `#F5F543` | `#3B8EEA` | `#D670D6` | `#29B8DB` | `#FFFFFF` |
| Plain Paper | *`#A1A1A1`* | `#D6656A` | *`#A3D900`* | *`#E7C547`* | `#6871FF` | `#A37ACC` | *`#57D9AD`* | `#7E7E7E` |
| Umber Graphite | *`#666666`* | `#F14C4C` | `#23D18B` | `#F5F543` | `#3B8EEA` | `#D670D6` | `#29B8DB` | `#FFFFFF` |
| Midnight Orchid | `#6F6685` | `#FF8FA6` | `#9BEBB9` | `#FFDB9A` | `#ABBEFF` | `#DBB8FF` | `#97E6F0` | `#FFFFFF` |
| Ember Coal | `#7A6A5D` | `#FF7E73` | `#B4DD85` | `#FFD070` | `#8EBFEA` | `#DBA5E3` | `#7FD6C8` | `#FFF6EC` |
| Pine Shadow | `#5F7468` | `#F58A8A` | `#8FE3A8` | `#F0D78A` | `#8DBEF5` | `#CBA6E6` | `#82E3D5` | `#F4FBF6` |
| Frozen Lake | `#5A6B7E` | `#FF8B95` | `#96E2B3` | `#F5D68E` | `#93C9FF` | `#CDB6FA` | `#8BE5EE` | `#F5F9FD` |
| Berry Wine | `#7C6474` | `#FF8798` | `#9DE6B8` | `#FBD48E` | `#A0BEFF` | `#EE9BDB` | `#93E2EC` | `#FFF5FB` |
| Copper Patina | `#61736F` | `#F48E87` | `#9DDFA8` | `#F0BB86` | `#8FC1EA` | `#CCA9E2` | `#77DDCB` | `#F6FBF9` |
| Pitch Black | `#6E6E6E` | `#FF8F8F` | `#8FEBAA` | `#FFE08F` | `#9CCBFF` | `#D9C0FF` | `#8FE6EE` | `#FFFFFF` |
| Lavender Fog | `#77798F` | `#FFA3B0` | `#B5E8BD` | `#F5DCA8` | `#A9C5FF` | `#D5BBFA` | `#A3E4F2` | `#FFFFFF` |
| Golden Hour | `#807560` | `#F78379` | `#BEDD88` | `#FFCB66` | `#97C1E8` | `#DDAADB` | `#8FD8C6` | `#FFF8E8` |
| Open Sea | `#4F6F8A` | `#FF8F97` | `#82E6B8` | `#F7DB90` | `#72CDF7` | `#C0B0FA` | `#7CEBD8` | `#F2F9FF` |
| Matcha Night | `#6B7560` | `#F59088` | `#C0E27A` | `#F2D888` | `#9CC4EB` | `#D3AEE4` | `#8FE0B8` | `#FAFDF2` |
| Graphite Mono | `#6A6A6A` | `#F08A8A` | `#98D8A4` | `#E8D088` | `#9ABDE8` | `#C8A8DE` | `#8CD8D8` | `#FFFFFF` |
| Cyber Lime | `#56665E` | `#FF8597` | `#CBF76E` | `#FAE278` | `#7CC0FF` | `#E0A2FF` | `#70F0D4` | `#FFFFFF` |
| Northern Glow | `#5A667F` | `#FF8FA3` | `#86F0C6` | `#F8E090` | `#93C6FF` | `#D6AAFF` | `#86E3F0` | `#FFFFFF` |
| Sakura Night | `#80687A` | `#FF90A5` | `#A9E6BE` | `#FADB9E` | `#ABC8FF` | `#DBBEFA` | `#9DE3E8` | `#FFF7FA` |
| Deep Teal | `#4F7378` | `#FF9093` | `#A9EDA9` | `#F5DB92` | `#86C8F5` | `#C8B4F2` | `#78E6DA` | `#F2FBFB` |
| Dark Cocoa | `#7D6E64` | `#EC867C` | `#BFD9A0` | `#EFCB8C` | `#9BBBDB` | `#D0A8CC` | `#95D1C3` | `#FBF4EC` |
| Ultraviolet | `#625C8A` | `#FF8FA8` | `#93EDC0` | `#FAE08F` | `#93B5FF` | `#CBAEFF` | `#86D8FF` | `#FFFFFF` |
| Morning Mist | `#5F6E7B` | `#D9434E` | `#34965C` | `#A87A16` | `#3A82D0` | `#9A62C6` | `#2293A0` | *`#C9D3DB`* |
| Linen | `#6E6455` | `#CF4F45` | `#5C913F` | `#AB7A14` | `#4780B5` | `#9D6CB2` | `#368F7B` | *`#D6CCBA`* |
| Mint Cream | `#5A7163` | `#D84C55` | `#26A06A` | `#A27F18` | `#3684CB` | `#9966C4` | `#2193A5` | *`#C8D8CD`* |
| Peach Blossom | `#735F5A` | `#D9454F` | `#4A9460` | `#B07818` | `#4682C8` | `#CC5A9E` | `#2895A0` | *`#DBCBC5`* |
| Sky Paper | `#5B6875` | `#E03E4B` | `#239A55` | `#A67C0D` | `#3B84F5` | `#A05ADC` | `#1196AE` | *`#CDD5DD`* |
| Lavender Milk | `#665F80` | `#DA4560` | `#379A66` | `#A87C18` | `#4D82EE` | `#8A5CE6` | `#2496AC` | *`#D2CDE3`* |
| Desert Sage | `#6A6553` | `#CC5248` | `#6A8E32` | `#A97D14` | `#4981B3` | `#9F70AD` | `#369284` | *`#D1CCB8`* |
| Lemon Chiffon | `#6B6746` | `#CF5038` | `#6D8C1E` | `#A07B00` | `#4183B3` | `#9E6CA3` | `#329282` | *`#D6D1A8`* |
| Slate Day | `#56636F` | `#D14451` | `#33915A` | `#A07614` | `#426BC2` | `#8E5EC4` | `#2493A0` | *`#C3CCD5`* |
| Sea Glass | `#577072` | `#D74955` | `#319C61` | `#A17D16` | `#348AD8` | `#9864C6` | *`#12A0A0`* | *`#C6D9D8`* |
| Orchid Day | `#6C5A73` | `#DA4462` | `#3D9968` | `#A97B18` | `#5283E2` | `#B852C6` | `#2596A5` | *`#D8CCDC`* |
| Cocoa Cream | `#6B5C50` | `#CA4F46` | `#5B8F44` | `#A87816` | `#4A7EB0` | `#936CA0` | `#358E83` | *`#D4C8BC`* |

</details>
