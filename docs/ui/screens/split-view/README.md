# 터미널 분할

- 상태: **Pending** — Windows 기준 후보를 등록했고 소유자의 화면별 승인을 기다린다
- 관련 명세: [PRODUCT_SPEC](../../../PRODUCT_SPEC.md) §3~4 · R05/R13; §10 R23
- 기준 후보: Windows 1.0.0-pre.1 이후 · 소스 330f1b1 · Windows 11 · 배율 150% · 어두운 테마 · 한국어 · 데모 데이터 (2027-01-01)
- 작업 순서: Windows 먼저, macOS 후속 ([R27](../../../PRODUCT_SPEC.md))
- QA: 격리한 시험 빌드에서 화면만 확인. 실제 서버 사용과 macOS 비교는 미검증

## S12 · 터미널 분할 · 좌우

두 서버를 나란히 보면서 지금 입력하는 쪽을 확실히 안다.

- 관련 명세: §3~4 · R05 R13
- 여는 방법: 분할 버튼 → 오른쪽으로 분할, Alt+₩ (macOS ⌘D)
- Figma: [명세](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=3-79) · [편집용 도면](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=5-1536) · [캡처 5장](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=3-78)

### 배치와 치수

- 영역마다 자기 탭 줄(38)과 세션 헤더가 있다
- 경계선 폭 6, 끌어서 비율 조절
- 활성 영역만 AccentTeal 1px 테두리(탭 줄 아래 본문)

### 동작 규칙

- 분할하면 새 영역은 빈 채로 생기고, 활성 영역은 원래 영역 그대로다
- 최대 4열 × 2행 = 8영역(빈 영역 포함). 영역 최소 240×200. 안 되면 이유를 하단 알림으로 표시
- 합치기는 가장 최근 분할부터. 마지막 탭이 떠난 영역은 자동으로 접힌다
- 연결은 끊기지 않는다. 배치는 다시 시작할 때 복원하지 않는다

### 창 크기별 변화

- 창 제목 버튼 옆 영역에서 탭 줄 폭이 240보다 좁아지면 탭 줄을 제목 줄 아래로 내린다(800×600 캡처 참고)

### macOS에서 할 일

- 신호등이 왼쪽에 있으므로 '탭 줄 내리기'는 왼쪽 위 영역에 적용한다

| 기준 1280×800 | 좁은 창 800×600 | 중간 창 1040×700 | FHD 최대화 1920×1040 |
| --- | --- | --- | --- |
| ![S12 기준 1280×800](windows/S12-standard.png) | ![S12 좁은 창 800×600](windows/S12-compact.png) | ![S12 중간 창 1040×700](windows/S12-medium.png) | ![S12 FHD 최대화 1920×1040](windows/S12-fhd.png) |

## S13 · 터미널 분할 · 빈 영역

빈 영역에서 다음에 할 일을 바로 알려준다.

- 관련 명세: §3 · R05
- 여는 방법: 아래로 분할, Alt+Shift+₩ (macOS ⇧⌘D)
- Figma: [명세](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=3-103) · [편집용 도면](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=5-1630) · [캡처 5장](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=3-102)

### 배치와 치수

- 빈 영역 가운데: '+로 새 탭을 열거나 탭을 여기로 드래그하세요' + 분할 해제 버튼, 간격 10
- 빈 영역에도 + 와 분할 버튼이 있는 탭 줄을 둔다

### 동작 규칙

- 탭을 다른 영역으로 끌면 놓을 자리를 2px AccentTeal 선으로 표시
- 빈 영역이 활성이면 Files·캡처의 대상이 없다. AI 캡처 버튼을 끈다

### 창 크기별 변화

- 8영역 예시는 페이지 ③의 T34

### macOS에서 할 일

- 합치기는 ⇧⌘J

| 기준 1280×800 | 좁은 창 800×600 | 중간 창 1040×700 | FHD 최대화 1920×1040 |
| --- | --- | --- | --- |
| ![S13 기준 1280×800](windows/S13-standard.png) | ![S13 좁은 창 800×600](windows/S13-compact.png) | ![S13 중간 창 1040×700](windows/S13-medium.png) | ![S13 FHD 최대화 1920×1040](windows/S13-fhd.png) |

## 상황별 화면

mock 서버와 데모 데이터로 만든 상황이다. 1280×800 기준이며, 좁은 창과 FHD 최대화가 필요한 상황은 [Figma 묶음](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=12-315)에 함께 있다.

| 번호 | 상황 | 기준 |
| --- | --- | --- |
| [S12-1](situations/S12-1.png) | 더 나눌 수 없음 | 아래 가운데 알림 한 줄. 창을 띄우지 않는다 |

[표준 관리 규칙](../../standards.md) · [UI 화면 목록](../../README.md) · [Windows 기준과 macOS 작업 지침](../../figma.md)
