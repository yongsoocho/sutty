# Theme color audit / 테마 색상 점검 - 2026-12-22

테마 66개의 색 조화, 글자 가독성, 그라데이션, 색 배치와 색상 코드 구조를 점검하고 고친 기록입니다. 실제 색상 값은 [테마 색 팔레트](THEME_PALETTES.md), 색을 바꾸는 방법은 [Theme palettes](THEMES.md#changing-colors)에 있습니다.

This records the audit of all 66 themes: harmony, readability, gradients, color placement, and how the code swaps colors. It found status text pinned to one color in every theme, 20 muddy gradients, and selections that barely showed. All three are corrected.

> **그림에 대하여 / About the pictures:** 터미널 그림은 앱에 포함된 xterm.js 화면을 브라우저에서 그대로 그린 것입니다. 나머지는 실제 색상 값으로 그린 HTML 목업이며 **앱 스크린샷이 아닙니다**. Windows에서 실행한 앱 화면은 아직 확인하지 않았습니다. / The terminal picture is the packaged xterm.js page rendered in a browser. The others are HTML mockups, not app screenshots. The running Windows app has not been checked.

## 평가 / Findings

| 점검 항목 | 평가 | 결과 |
| --- | --- | --- |
| 색 조화 | 보완 필요 | 27개 테마에서 선택 배경과 그 위 아이콘·태그의 색상 차이가 90°를 넘음 |
| 안 보이는 글씨 | **결함** | 상태 글자와 점이 테마와 무관한 고정색. 라이트 테마에서 최저 1.28:1 |
| 그라데이션 | 보완 필요 | 20개 테마에서 가운데가 탁하고, 그중 7개는 거의 회색 |
| 디자인 전반 | 보완 필요 | 선택 행, hover, 보조 글자의 단계가 거의 구분되지 않는 테마가 많음 |
| 색 교체 구조 | 양호, 일부 보완 | 화면 코드는 역할 이름만 사용. 매핑이 C#과 XAML 두 곳에 나뉘고 테마별 예외가 계산 코드에 섞여 있었음 |

기본 Dark와 Light는 완성도가 높아 그라데이션을 바꾸지 않았습니다.

### 점검 전후 수치 / Measurements

| 지표 (66개 테마) | 전 | 후 |
| --- | --- | --- |
| 상태 글자의 최저 대비: 초록 / 주황 / 빨강 / 유휴 | 1.57 / 1.28 / 2.50 / 2.52 | 5.37 / 5.36 / 4.96 / 4.88 |
| 가운데가 탁한 그라데이션 (약한 쪽 채도의 75% 미만) | 20 | 0 |
| 카드와 거의 같은 선택 배경 (OKLab ΔE < 2) | 20 | 0 |
| 카드와 거의 같은 hover (ΔE < 2) | 20 | 0 |
| 거의 같은 보조·흐린 글자 (ΔE < 3.5) | 43 | 0 |
| 창 배경과 패널이 거의 같은 라이트 테마 (ΔE < 2.5) | 18 | 0 |
| 선택 배경과 아이콘의 색상 차이 90° 초과 | 27 | 6 |
| 터미널에서 선택한 글자의 대비 4.5:1 미만 | 17 | 2 |

대비는 WCAG 명암비, 색 차이는 OKLab 거리(×100), 탁함은 그라데이션 중간의 OKLab 채도로 쟀습니다.

## 색 설계 / Color design

색은 세 단계로 정해집니다.

1. **기본 색** (`ThemeCatalog`): 테마마다 배경, 글자, 강조색, 그라데이션 양 끝, ANSI 16색을 적습니다.
2. **역할 색** (`ApplicationPalette`): 카드, 테두리, 보조 글자, 상태색 등을 기본 색에서 계산하고 대비를 맞춥니다. 테마 이름에 따른 분기는 없습니다.
3. **컨트롤** (`Palette.xaml`): 버튼, 탭, 목록 등의 상태를 역할 색의 별칭으로 연결합니다.

| 원칙 | 이유 |
| --- | --- |
| 그라데이션은 주요 버튼, 선택 표시선, 로고에만 사용 | 강조점이 한눈에 보이고 본문을 방해하지 않음 |
| 그라데이션 양 끝은 같은 테마 안의 이웃한 색 | 거의 보색인 두 색을 섞으면 가운데가 회색이 됨 |
| 선택 배경 위의 아이콘과 태그는 `SelectionForeground` | 배경과 같은 색 계열이고 실패 빨강과 구분됨 |
| 본문, 보조, 흐린 글자는 눈에 보이는 단계로 구분 | 정보의 우선순위가 드러남 |
| 상태색은 모든 테마에서 대비 4.5:1 이상 | 상태는 장식이 아니라 읽어야 하는 정보임 |

## 고친 내용 / Changes

### 1. 상태 글자 / Status text

`Palette.xaml`이 상태색 네 개를 테마 사전 안과 파일 최상위에 두 번 정의했습니다. WinUI는 최상위 항목을 먼저 찾으므로 33곳의 상태 글자와 점이 어느 테마에서나 같은 색이었습니다. 중복 정의를 제거했습니다. 조회 순서는 WinUI 1.7 소스로 확인했으며, 앱이 쓰는 2.3.0에서 직접 확인하지는 않았습니다.

![상태 글자 전후 / Status text before and after](images/themes/status-before-after.webp)

### 2. 그라데이션 / Gradients

21개 테마의 끝색을 바꾸고 시작색은 유지했습니다. 끝색은 해당 테마의 팔레트에서 골랐고, Horizon Bright만 자매 테마 Horizon의 라벤더를 씁니다.

![그라데이션 전후 / Gradients before and after](images/themes/gradients-before-after.webp)

<details><summary>검토한 후보 / Candidates considered</summary>

숫자는 "가운데에 남는 채도 비율 / 두 색의 색상 차이"입니다. 1.00에 가까울수록 맑습니다. 계산으로 돌린 색(±60°)은 테마에 없는 색이 섞여 채택하지 않았고, 테마에 이미 있는 색 중에서 골랐습니다. 최종 값은 위의 전후 그림에 있습니다.

![그라데이션 후보 / Gradient candidates](images/themes/gradient-candidates.webp)

</details>

### 3. 선택, hover, 보조 글자 / Selection, hover, and secondary text

선택 행과 hover가 카드 배경에서 구분되도록 최소 차이를 두었습니다. 대화상자의 기본 버튼, 토글, 목록, 메뉴, 링크도 테마 역할에 연결했습니다.

![화면 배치 전후 / Layout before and after](images/themes/layout-before-after.webp)

<details><summary>테마 8개 전체 비교 / Eight themes in full</summary>

이 두 그림은 상태색을 테마 값으로 그렸으므로 1번 결함은 나타나지 않습니다. / Status colors here use the theme values, so defect 1 is not visible.

**전 / Before**

![점검 전 / Before](images/themes/overview-before.webp)

**후 / After**

![점검 후 / After](images/themes/overview-after.webp)

</details>

### 4. 터미널 글자 보정 / Terminal text correction

원본 팔레트에는 자기 배경에서 사라지는 색이 있습니다. 예를 들어 Solarized Dark의 밝은 검정은 배경과 같은 색입니다. 이제 글자와 그 칸 배경의 대비가 3:1보다 낮으면 **화면에 그릴 때만** 밝기를 조정합니다.

![터미널 글자 전후 / Terminal text before and after](images/themes/terminal-before-after.webp)

- 기준은 3:1입니다. ANSI 색 1,056개 중 175개(17%)가 기본 배경 위에서 보정됩니다. 4.5:1로 올리면 334개(32%)가 바뀌어 원본 테마의 느낌이 많이 달라집니다.
- 팔레트 값, 터미널 버퍼, 복사한 글자는 바뀌지 않습니다. 3:1 이상인 글자는 원본 색 그대로 그립니다.
- **글자색을 배경색과 같게 해서 숨긴 글자는 이제 보입니다.** 표준 숨김 코드(SGR 8)로 숨긴 글자는 계속 보이지 않습니다. / Text hidden by matching its background color is now visible; SGR 8 concealed text stays hidden.
- 흐림 속성(SGR 2)의 글자는 원래 옅게 표시하는 글자라 3:1보다 낮을 수 있습니다.

## 자동 검사 / Automated checks

`sutty.Setting.SelfTest`가 상태색 중복 정의, 그라데이션 채도, 단계 간 구분, 화면 코드의 색상 하드코딩을 66개 테마에서 검사합니다. `browser-bridge.test.cjs`는 터미널에 실제로 그려진 색과 복사한 글자를 검사합니다.

## 남은 항목 / Remaining work

- **Windows 화면 확인:** 라이트 테마의 상태 글자, 연결 버튼과 선택 표시, 다크 테마 사이의 전환, 대화상자·토글·파일 목록을 실제 앱에서 확인해야 합니다.
- **터미널 선택 대비:** Solarized Light(3.61)와 Min Dark(3.71)는 원본 글자색의 대비가 낮아 선택 배경만으로는 4.5:1에 닿지 않습니다.
- **강조색과 실패 빨강의 유사성:** Monokai, VS Code Red, Horizon 등 7개 테마는 강조색 자체가 빨강 계열입니다. 테마의 정체성이라 유지했습니다.
- **역할 이름:** `AccentBlue`는 기본 테마에서 청록색입니다. 이름 변경은 화면 전체에 영향을 주므로 별도 작업으로 남깁니다.
