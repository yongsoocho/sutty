# Multi Command

- 상태: **Pending** — Windows 기준 후보를 등록했고 소유자의 화면별 승인을 기다린다
- 관련 명세: [PRODUCT_SPEC](../../../PRODUCT_SPEC.md) §4, §7~8 · R11; §10 R23
- 기준 후보: Windows 0.8.1 · 소스 3c75687 · Windows 11 · 배율 150% · 어두운 테마 · 한국어 · 데모 데이터 (2026-12-30)
- 작업 순서: Windows 먼저, macOS 후속 ([R27](../../../PRODUCT_SPEC.md))
- QA: 격리한 시험 빌드에서 화면만 확인. 실제 서버 사용과 macOS 비교는 미검증

## S09 · Multi Command (다중 명령)

여러 서버를 골라 같은 명령을 실행하고 결과를 나란히 비교.

- 관련 명세: §4 §7~8 · R11
- 여는 방법: Alt+6 (macOS ⌥⌘6)
- Figma: [명세](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=3-3) · [편집용 도면](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=5-1096) · [캡처 5장](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=3-2)

### 배치와 치수

- 가운데(탭 줄 아래 전체): 제목 + 선택 수 알약 + 안내 → 현재 페이지 선택 / 전체 해제 / 페이지 이동 → 안내 11 → 3×3 칸
- 칸: 여백 10 · 모서리 8 · 간격 8. 체크박스+이름 → 주소 → 실행 방식 → 마지막 출력 → 상태 점+상태
- 오른쪽 패널: 다중 SFTP 전송(접힘) → 명령 일괄 실행(입력 76 + 안내 + 실행 버튼 32) → 명령 모음집

### 동작 규칙

- 들어올 때 선택은 모두 해제. 세션과 결과는 유지
- 실행 전에 대상과 명령을 확인하는 창을 항상 보여준다
- 빈 칸은 '비어 있음'으로 두고 9칸을 유지한다. 9개가 넘으면 페이지를 나눈다

### 창 크기별 변화

- 항상 3열 × 3행. 칸은 최소 190×210, 그보다 좁으면 가로·세로 스크롤
- 이 화면의 패널은 좁은 창에서도 아래로 내려가지 않고 오른쪽에 있다
- 패널 폭: 최소 min(280, 본문의 45%), 최대 min(600, 본문의 40%)

### macOS에서 할 일

- 터미널은 가려져 있어도 연결을 유지한다

| 기준 1280×800 | 좁은 창 800×600 | 중간 창 1040×700 | FHD 최대화 1920×1040 |
| --- | --- | --- | --- |
| ![S09 기준 1280×800](windows/S09-standard.png) | ![S09 좁은 창 800×600](windows/S09-compact.png) | ![S09 중간 창 1040×700](windows/S09-medium.png) | ![S09 FHD 최대화 1920×1040](windows/S09-fhd.png) |

[표준 관리 규칙](../../standards.md) · [UI 화면 목록](../../README.md) · [Windows 기준과 macOS 작업 지침](../../figma.md)
