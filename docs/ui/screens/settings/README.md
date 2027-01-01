# Settings

- 상태: **Pending** — Windows 기준 후보를 등록했고 소유자의 화면별 승인을 기다린다
- 관련 명세: [PRODUCT_SPEC](../../../PRODUCT_SPEC.md) §2, §4~5, §10 · R04/R07/R16; §10 R23 · 미래 R17(1.0.0)
- 2027-01-01 [#432](https://github.com/yongsoocho/sutty/pull/432) 변경안 승인 · [시안 3](https://github.com/yongsoocho/sutty/blob/6a400a46bd07fbebeff4274df1a27ac2e4449d79/docs/ui/proposals/2027-01-01-ui-improvements/i3-b.webp) · [시안 4](https://github.com/yongsoocho/sutty/blob/6a400a46bd07fbebeff4274df1a27ac2e4449d79/docs/ui/proposals/2027-01-01-ui-improvements/i4-b.webp). 아래 기존 캡처는 변경 전 자료로 실기 확인 후 갱신한다.
- 기준 후보: Windows 1.0.0-pre.1 이후 · 소스 330f1b1 · Windows 11 · 배율 150% · 어두운 테마 · 한국어 · 데모 데이터 (2027-01-01)
- 작업 순서: Windows 먼저, macOS 후속 ([R27](../../../PRODUCT_SPEC.md))
- QA: 격리한 시험 빌드에서 화면만 확인. 실제 서버 사용과 macOS 비교는 미검증

[공통 기획 §10.1](../../../PRODUCT_SPEC.md#settings-local-data) · 2026-12-31 Windows 선행. 일곱 탭은 모두 상단 제목 없이 시작한다. 창 탭과 드래그의 오른쪽 패널 폭은 400~800 DIP, 기본 400이다. 정보 탭의 로컬 데이터 전체 초기화 버튼 위에 KB/MB 단위의 전체 용량과 가로 누적 막대를 표시한다. 범례의 다섯 기능은 개별 삭제 확인창을 열며 기타·시스템과 재사용 가능 공간은 조회만 가능하다. AI 대화·사진 항목을 지우면 저장된 API 키가 남고, 전체 로컬 데이터를 초기화하면 저장한 키도 지운다.

## S14 · Settings · 모양/언어

한 화면에서 찾고, 바꾸면 바로 적용.

- 관련 명세: §2 §4~5 §10 · R04 R07 R16
- 여는 방법: Alt+7 · Ctrl+, (macOS ⌥⌘7 · ⌘,)
- Figma: [명세](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=3-127) · [편집용 도면](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=5-1735) · [캡처 5장](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=3-126)

### 배치와 치수

- 전체 화면. 탭 줄 아래 '← 셸로 돌아가기' 132×32, 여백 16×10
- 왼쪽 메뉴 196: 모양 · 터미널 · 연결 · 보안 · 문제 해결 · 창 · 정보. 맨 아래에 자동 저장 상태를 표시한다
- 터미널은 글꼴과 색 → 명령어 자동완성 → 붙여넣기 → 화면 분할 단축키 → 탭과 종료 · 호환성 순서다. 스위치는 각 줄 오른쪽에 둔다
- 보안의 신뢰한 호스트 키와 보안 활동, 문제 해결의 로그와 지원 번들은 접지 않고 바로 보여준다
- 본문 최대 폭 1040, 가운데 정렬, 여백 20. 첫 카드(모서리 10)부터 배치한다.

### 동작 규칙

- 바꾸면 자동 저장한다. 저장에 실패하면 메뉴가 닫혀 있어도 본문 아래에 이유와 ‘다시 저장’을 표시한다. 시작할 때 설정 파일을 읽지 못해 이번 실행에서 저장할 수 없으면 이유만 알린다
- 초기화는 '정보' 맨 아래의 빨간 카드 안에서만 하고 실행 전에 다시 확인한다
- '정보' 카드 순서: 앱 정보 → 제작자 및 라이선스 → 알림 → 초기화 (2026-12-31 승인)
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
- 캡처와 Figma는 2027-01-01에 Windows 화면으로 갱신했다. 새 화면이 승인되었다는 의미는 아니다.

## 상황별 화면

mock 서버와 데모 데이터로 만든 상황이다. 1280×800 기준이며, 좁은 창과 FHD 최대화가 필요한 상황은 [Figma 묶음](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=12-323)에 함께 있다.

| 번호 | 상황 | 기준 |
| --- | --- | --- |
| [S14-1](situations/S14-1.png) | 테마 목록 열림 | 현재 밝기의 테마만, 기본 테마가 맨 위 |
| [S14-2](situations/S14-2.png) | 터미널 항목 아래쪽 | 스위치는 제목 → 스위치 + 현재 뜻 |
| [S14-3](situations/S14-3.png) | 연결 항목 아래쪽 | 가져오기 → SFTP 재시도 → 검증 → 충돌 정책 |
| [S14-4](situations/S14-4.png) | 신뢰한 호스트 키 | 신뢰한 키와 삭제 시 안내 → 보안 활동 |
| [S14-5](situations/S14-5.png) | 진단 로그 | 개인정보 안내 → 검색 → 단계 → 목록 → 상세 |
| [S14-6](situations/S14-6.png) | 지원 번들 | 무엇을 넣고 빼는지 먼저 보여준다 |
| [S14-7](situations/S14-7.png) | 설정 초기화 확인 | ‘초기화’와 ‘취소’ 높이를 맞춘다. 실행 버튼만 빨강. 기본은 취소 |

[표준 관리 규칙](../../standards.md) · [UI 화면 목록](../../README.md) · [Windows 기준과 macOS 작업 지침](../../figma.md)
