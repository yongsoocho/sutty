# Settings

- 상태: **Pending** — Windows 기준 후보를 등록했고 소유자의 화면별 승인을 기다린다
- 관련 명세: [PRODUCT_SPEC](../../../PRODUCT_SPEC.md) §2, §4~5, §10 · R04/R07/R16; §10 R23
- 기준 후보: Windows 0.8.1 · 소스 3c75687 · Windows 11 · 배율 150% · 어두운 테마 · 한국어 · 데모 데이터 (2026-12-30)
- 작업 순서: Windows 먼저, macOS 후속 ([R27](../../../PRODUCT_SPEC.md))
- QA: 격리한 시험 빌드에서 화면만 확인. 실제 서버 사용과 macOS 비교는 미검증

## S14 · Settings · 모양/언어

한 화면에서 찾고, 바꾸면 바로 적용.

- 관련 명세: §2 §4~5 §10 · R04 R07 R16
- 여는 방법: Alt+7 · Ctrl+, (macOS ⌥⌘7 · ⌘,)
- Figma: [명세](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=3-127) · [편집용 도면](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=5-1735) · [캡처 5장](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=3-126)

### 배치와 치수

- 전체 화면. 탭 줄 아래 '← 셸로 돌아가기' 132×32, 여백 16×10
- 왼쪽 메뉴 196: 모양 · 터미널 · 연결 · 보안 · 문제 해결 · 창 · 정보. 맨 아래 '지금 저장' + '변경 사항은 자동 저장됩니다'
- 본문 최대 폭 1040, 가운데 정렬, 여백 20. 제목 → 카드(모서리 10)

### 동작 규칙

- 바꾸면 즉시 적용하고 자동 저장한다
- 초기화는 '정보' 맨 아래의 빨간 카드 안에서만 하고 실행 전에 다시 확인한다
- 나머지 6개 항목은 페이지 ③의 T15~T20

### 창 크기별 변화

- 설정 폭 1000 이상: 메뉴에 이름까지 표시(196)
- 640~999: 아이콘만 표시
- 640 미만: 메뉴 버튼만 남고 본문 위에 겹쳐 연다
- 본문 폭 480 미만: 여백 20 → 12

### macOS에서 할 일

- 현재 macOS는 설정을 열면 탭 줄이 사라진다. Windows처럼 탭 줄을 남긴다
- 레거시 가져오기 등 Windows 전용 항목은 숨기고 나머지 순서는 유지

| 기준 1280×800 | 좁은 창 800×600 | 중간 창 1040×700 | FHD 최대화 1920×1040 |
| --- | --- | --- | --- |
| ![S14 기준 1280×800](windows/S14-standard.png) | ![S14 좁은 창 800×600](windows/S14-compact.png) | ![S14 중간 창 1040×700](windows/S14-medium.png) | ![S14 FHD 최대화 1920×1040](windows/S14-fhd.png) |

[표준 관리 규칙](../../standards.md) · [UI 화면 목록](../../README.md) · [Windows 기준과 macOS 작업 지침](../../figma.md)
