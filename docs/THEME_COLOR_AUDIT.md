# Theme color audit / 테마 색상 점검 - 2026-12-22

테마 66개의 색 조화, 글자 가독성, 그라데이션, 색 배치와 색상 코드 구조를 점검하고 고친 기록입니다. 실제 색상 값은 [테마 색 팔레트](THEME_PALETTES.md), 색을 바꾸는 방법은 [Theme palettes](THEMES.md#changing-colors)에 있습니다.

This records the audit of all 66 themes: harmony, readability, gradients, color placement, and how the code swaps colors. It found status text pinned to one color in every theme, 20 muddy gradients, and selections that barely showed. All three are corrected.

> **그림에 대하여 / About the pictures:** 파일 이름이 `windows-`로 시작하는 그림은 Windows에서 실행한 앱의 화면입니다. `terminal-` 그림은 앱에 포함된 xterm.js 화면을 브라우저에서 그린 것이고, 나머지는 실제 색상 값으로 그린 HTML 목업입니다. / Pictures named `windows-` show the app running on Windows. The `terminal-` picture is the packaged xterm.js page in a browser. The others are HTML mockups.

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

21개 테마의 끝색을 바꾸고 시작색은 유지했습니다. 끝색은 해당 테마의 팔레트에서 골랐고, Coral Day만 자매 테마 Coral Night의 라벤더를 씁니다.

![그라데이션 전후 / Gradients before and after](images/themes/gradients-before-after.webp)

<details><summary>검토한 후보 / Candidates considered</summary>

숫자는 "가운데에 남는 채도 비율 / 두 색의 색상 차이"입니다. 1.00에 가까울수록 맑습니다. 계산으로 돌린 색(±60°)은 테마에 없는 색이 섞여 채택하지 않았고, 테마에 이미 있는 색 중에서 골랐습니다. 최종 값은 위의 전후 그림에 있습니다.

![그라데이션 후보 / Gradient candidates](images/themes/gradient-candidates.webp)

</details>

### 3. 선택, hover, 보조 글자 / Selection, hover, and secondary text

선택 행과 hover가 카드 배경에서 구분되도록 최소 차이를 두었습니다. 선택한 행과 마우스를 올린 다른 행은 22개 테마에서 배경 차이가 작으므로(ΔE < 2), 왼쪽의 선택 표시선으로 구분합니다. 표시선은 모든 테마에서 선택 배경과 3:1 이상 대비됩니다. 콤보박스의 표시선은 시스템 강조색으로, SFTP와 로컬 파일 목록의 표시선은 아예 그려지지 않고 있어 둘 다 고쳤습니다.

![선택한 행과 hover 행 / Selected and hovered rows](images/themes/windows-selection.webp)

`app.log`를 선택하고 `nginx.conf`에 마우스를 올린 화면입니다.
대화상자의 기본 버튼, 토글, 목록, 메뉴, 링크도 테마 역할에 연결했습니다.

![화면 배치 전후 / Layout before and after](images/themes/layout-before-after.webp)

<details><summary>테마 8개 전체 비교 / Eight themes in full</summary>

이 두 그림은 상태색을 테마 값으로 그렸으므로 1번 결함은 나타나지 않습니다. / Status colors here use the theme values, so defect 1 is not visible.

**전 / Before**

![점검 전 / Before](images/themes/overview-before.webp)

**후 / After**

![점검 후 / After](images/themes/overview-after.webp)

</details>

### 4. 터미널 글자 보정 / Terminal text correction

원본 팔레트에는 자기 배경에서 사라지는 색이 있습니다. 예를 들어 Tidepool Dark의 밝은 검정은 배경과 같은 색입니다. 이제 글자와 그 칸 배경의 대비가 3:1보다 낮으면 **화면에 그릴 때만** 밝기를 조정합니다.

![터미널 글자 전후 / Terminal text before and after](images/themes/terminal-before-after.webp)

- 기준은 3:1입니다. ANSI 색 1,056개 중 175개(17%)가 기본 배경 위에서 보정됩니다. 4.5:1로 올리면 334개(32%)가 바뀌어 원본 테마의 느낌이 많이 달라집니다.
- 팔레트 값, 터미널 버퍼, 복사한 글자는 바뀌지 않습니다. 3:1 이상인 글자는 원본 색 그대로 그립니다.
- **글자색을 배경색과 같게 해서 숨긴 글자는 이제 보입니다.** 표준 숨김 코드(SGR 8)로 숨긴 글자는 계속 보이지 않습니다. / Text hidden by matching its background color is now visible; SGR 8 concealed text stays hidden.
- 설정 → 터미널의 **흐린 터미널 글자색 보정**을 끄면 원본 색을 그대로 표시합니다. 열린 세션에도 바로 적용됩니다. 기본값은 켜짐입니다. / Settings → Terminal can turn the correction off, including in open sessions.
- 흐림 속성(SGR 2)의 글자는 원래 옅게 표시하는 글자라 3:1보다 낮을 수 있습니다.

#### 성능 / Performance

xterm.js는 글자색과 배경색의 조합마다 보정 결과를 저장하고 지우지 않습니다. 서로 다른 RGB 색이 계속 출력되면 세션이 끝날 때까지 메모리가 늘기 때문에 캐시를 4,096개로 제한했습니다. 넘치면 비우고 다시 계산합니다.

앱에 포함된 터미널 화면을 Linux Chrome에서 실행해 측정했습니다. Windows 앱의 WebView2에서 잰 값이 아니며, 지연은 1,000글자를 쓰고 화면에 그릴 때까지의 시간입니다. / Measured with the packaged page in Chrome on Linux, not in the Windows app.

| 세션 1개, 100,000글자 | 고치기 전 (보정, 제한 없음) | 보정 (기본) | 원본 색상 |
| --- | --- | --- | --- |
| ANSI 16색 반복: 캐시 / 힙 증가 / 지연 중앙값 | 17개 / 0.1 MiB / 27.0 ms | 17개 / 0.1 MiB / 26.1 ms | 0개 / 0.2 MiB / 24.1 ms |
| 서로 다른 RGB 글자색 | 100,001개 / 5.9 MiB / 32.0 ms | 4,081개 / 0.2 MiB / 33.4 ms | 0개 / 0.2 MiB / 30.0 ms |
| 서로 다른 RGB 배경색 | 100,001개 / 14.3 MiB / 37.0 ms | 4,081개 / 0.2 MiB / 39.6 ms | 0개 / 0.2 MiB / 32.7 ms |

| 세션 4개 동시, 각 40,000글자 (RGB) | 고치기 전 | 보정 (기본) | 원본 색상 |
| --- | --- | --- | --- |
| 힙 증가 합계 | 19.0 MiB | 1.9 MiB | 1.6 MiB |
| 지연 중앙값 / 95번째 백분위 | 55.9 / 84.9 ms | 60.2 / 83.2 ms | 53.4 / 92.7 ms |
| 브라우저 전체 메모리: 시작 → 출력 후 → 세션 종료 후 | 202 → 557 → 216 MiB | 202 → 531 → 216 MiB | 202 → 526 → 216 MiB |

Windows 앱에서도 세션 1개와 3개에 서로 다른 RGB 색 100,000글자씩을 보내 WebView2 프로세스 전체의 메모리를 쟀습니다. 출력 직후 값은 가비지 수집 시점에 따라 흔들려 두 모드의 우열을 말할 수 없습니다(같은 조건의 두 번째 측정은 335 MB였습니다). 세션을 닫으면 두 모드 모두 시작 수준으로 돌아옵니다. Windows에서의 출력 지연은 재지 않았습니다.

| Windows WebView2 메모리 | 시작 | 연결 | 출력 후 | 모두 닫은 후 |
| --- | --- | --- | --- | --- |
| 보정, 세션 1개 | 105 MB | 143 MB | 445 MB | 111 MB |
| 보정, 세션 3개 | 105 MB | 207 MB | 494 MB | 110 MB |
| 원본, 세션 1개 | 106 MB | 149 MB | 348 MB | 116 MB |
| 원본, 세션 3개 | 107 MB | 205 MB | 489 MB | 111 MB |

![보정과 원본 색상 / Corrected and original colors](images/themes/windows-terminal-setting.webp)

## Windows 실화면 검증 / Native Windows check

GitHub의 Windows 러너에서 앱을 실행하고 로컬 SSH/SFTP 서버에 연결해 자동으로 촬영했습니다. / The app ran on a GitHub-hosted Windows runner against a loopback SSH/SFTP server.

### 여기서 찾아 고친 결함 / Defects found and fixed here

| 결함 | 원인과 수정 |
| --- | --- |
| 다크 테마에서도 대화상자가 흰 배경과 시스템 파란 버튼으로 표시됨 | 대화상자는 창의 테마를 물려받지 않습니다. 모든 대화상자를 `ShowThemedAsync()`로 엽니다. |
| 파일 목록에 선택 표시선이 없음 | 항목 스타일이 WinUI 기본 스타일을 상속하지 않아 옛 모양이 쓰였습니다. |
| 파일 도구 버튼이 13px 높이로 눌림 | 높이가 지정되지 않아 아이콘 크기로 줄었습니다. 너비와 같은 28/30px로 정했습니다. |
| 영어 화면의 125%·175% 배율에서 Tunnels 버튼이 사라짐 | 폭이 반올림되어 마지막 버튼이 보이지 않는 둘째 줄로 밀렸습니다. `WrapPanel`에 1px 여유를 두었습니다. |
| 설정 본문에 모든 테마에서 같은 회색이 덮임 | 테마에 연결되지 않은 WinUI 기본 배경이었습니다. |
| 터미널이 준비되기 전에 흰색으로 보임 | WebView2의 기본 배경을 터미널 배경색으로 맞췄습니다. |

![대화상자 전후 / Dialogs before and after](images/themes/windows-dialogs.webp)

### 테마 전환 / Theme switching

Dark → Glacier Blue → Ink Blue → Light → Tidepool Light 순으로 재시작 없이 바꾼 화면을, 같은 테마로 새로 시작한 화면과 픽셀 단위로 비교했습니다. 이전 테마의 색이 남은 곳은 없었습니다.

| 화면 | 차이 |
| --- | --- |
| 파일 목록(선택·hover), 메뉴, 대화상자 | 네 테마 모두 0픽셀 |
| 콤보박스 | Ink Blue·Tidepool Light 0픽셀. Glacier Blue·Light는 마우스를 올린 항목의 표시 여부만 다름 |
| 설정(탭, 토글, 상태 글자) | "자동 저장됨" 안내 문구만 다름 |
| 터미널 | 연결 시간 숫자와 버튼 모서리의 몇 픽셀만 다름 |

![재시작 없이 바꾼 테마 / Themes switched without a restart](images/themes/windows-theme-switch.webp)

### 배율과 창 크기 / Scaling and window size

| 배율 | 일반 창 | 최소 창 (720×480) | 결과 |
| --- | --- | --- | --- |
| 100% | 1360×850 | 한국어·영어 | 이상 없음 |
| 125% | 1360×832 | 한국어·영어 | Tunnels 버튼 수정 후 이상 없음 |
| 150% | 1269×693 | 한국어·영어 | 이상 없음 |
| 175% | 1088×594 | 한국어·영어 | Tunnels 버튼 수정 후 이상 없음 |

크기는 배율을 적용한 논리 픽셀입니다. 러너의 최대 해상도가 1920×1080이라 125% 이상의 일반 창은 화면에 맞는 크기로 줄였습니다. 설정, 호스트, 파일, 터미널 화면을 확인했습니다. 최소 창에서 보조 패널까지 열면 터미널이나 파일 목록이 몇 줄만 남고 스크롤됩니다.

![배율별 화면 / Scales](images/themes/windows-scales.webp)

### 확인하지 못한 것 / Not checked

- 폴더 트리에서 한 폴더를 선택하고 다른 폴더에 마우스를 올린 상태: 최상위 폴더를 펼쳐도 하위 폴더가 나타나지 않아 두 행을 만들 수 없었습니다. 최상위 행의 선택 표시선은 보입니다. 이 동작은 색상과 무관하므로 별도로 다뤄야 합니다.
- 실제 모니터에서의 색감, 모니터를 옮길 때의 배율 변경, 고대비 모드

## 자동 검사 / Automated checks

`sutty.Setting.SelfTest`가 상태색 중복 정의, 그라데이션 채도, 단계 간 구분, 화면 코드의 색상 하드코딩을 66개 테마에서 검사합니다. 대화상자를 여는 방법과 목록 항목 스타일도 함께 검사합니다. `browser-bridge.test.cjs`는 터미널에 실제로 그려진 색과 복사한 글자를 검사합니다.

## 남은 항목 / Remaining work

- **폴더 트리:** 최상위 폴더를 펼쳐도 하위 폴더가 나타나지 않는 문제를 별도로 확인해야 합니다.
- **터미널 선택 대비:** Tidepool Light(3.61)와 Plain Graphite(3.71)는 원본 글자색의 대비가 낮아 선택 배경만으로는 4.5:1에 닿지 않습니다.
- **강조색과 실패 빨강의 유사성:** Olive Neon, Crimson Dark, Coral Night 등 7개 테마는 강조색 자체가 빨강 계열입니다. 테마의 정체성이라 유지했습니다.
- **역할 이름:** `AccentBlue`는 기본 테마에서 청록색입니다. 이름 변경은 화면 전체에 영향을 주므로 별도 작업으로 남깁니다.
