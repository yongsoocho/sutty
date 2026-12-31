# Settings

- 상태: **Pending** — Windows 기준 후보를 등록했고 소유자의 화면별 승인을 기다린다
- 관련 명세: [PRODUCT_SPEC](../../../PRODUCT_SPEC.md) §2, §4~5, §10 · R04/R07/R16; §10 R23 · 미래 R17(1.0.0)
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
- '정보' 카드 순서: 앱 정보 → 제작자 및 라이선스 → 알림 → 초기화 (2026-12-31 승인, 캡처 갱신 전)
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

## 1.0.0 R17 예정 설정 흐름 (S14)

- [공통 기획 R17](../../../PRODUCT_SPEC.md#r17--standard-100-터미널-인라인-자동완성): Settings → Terminal에서 자동완성 ON/OFF 한 항목. 신규 사용자 기본 ON, 기존 선택 보존. OFF 즉시 표시·수락 해제, ON은 다음 유효 입력부터 재개.
- Level 2/학습 이력, 사전 편집, 별도 SQLite 관리 화면을 만들지 않는다. 기존 Alt+4 Commands 설정·자료는 그대로 유지한다. 수락 키는 기존 Terminal 단축키 편집 UX에 한 항목으로 추가해 변경/기본값 복원을 지원한다(기본값 권장). Windows Ctrl+; 및 macOS Control+; 기본값 확정. 실제 UI 위치/라벨은 Windows QA 후 승인한다.
- 실제 위치·라벨·화면은 Windows 실기 확인과 승인 후 기준 이미지를 갱신한다. 기존 후보 캡처 및 Figma는 그대로이며 새 화면이 승인되었다는 의미가 아니다.

## 상황별 화면

mock 서버와 데모 데이터로 만든 상황이다. 1280×800 기준이며, 좁은 창과 FHD 최대화가 필요한 상황은 [Figma 묶음](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=12-323)에 함께 있다.

| 번호 | 상황 | 기준 |
| --- | --- | --- |
| [S14-1](situations/S14-1.png) | 테마 목록 열림 | 현재 밝기의 테마만, 기본 테마가 맨 위 |
| [S14-2](situations/S14-2.png) | 터미널 항목 아래쪽 | 스위치는 제목 → 스위치 + 현재 뜻 |
| [S14-3](situations/S14-3.png) | 연결 항목 아래쪽 | 가져오기 → SFTP 재시도 → 검증 → 충돌 정책 |
| [S14-4](situations/S14-4.png) | Known Hosts 펼침 | 경고 → 신뢰한 키 → 보안 활동 |
| [S14-5](situations/S14-5.png) | 진단 로그 펼침 | 개인정보 안내 → 검색 → 단계 → 목록 → 상세 |
| [S14-6](situations/S14-6.png) | 지원 번들 펼침 | 무엇을 넣고 빼는지 먼저 보여준다 |
| [S14-7](situations/S14-7.png) | 설정 초기화 확인 | 실행 버튼만 빨강. 기본은 아니오 |

[표준 관리 규칙](../../standards.md) · [UI 화면 목록](../../README.md) · [Windows 기준과 macOS 작업 지침](../../figma.md)
