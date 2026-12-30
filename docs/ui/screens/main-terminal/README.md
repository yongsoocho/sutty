# 기본 터미널

- 상태: **Pending** — Windows 기준 후보를 등록했고 소유자의 화면별 승인을 기다린다
- 관련 명세: [PRODUCT_SPEC](../../../PRODUCT_SPEC.md) §3~5 · R05/R06/R13/R16/R25; §10 R23
- 기준 후보: Windows 0.8.1 · 소스 3c75687 · Windows 11 · 배율 150% · 어두운 테마 · 한국어 · 데모 데이터 (2026-12-30)
- 작업 순서: Windows 먼저, macOS 후속 ([R27](../../../PRODUCT_SPEC.md))
- QA: 격리한 시험 빌드에서 화면만 확인. 실제 서버 사용과 macOS 비교는 미검증

## S01 · 로컬 터미널

앱을 켜면 바로 쓸 수 있는 셸. 터미널이 화면의 주인공이고 나머지는 가장자리에 둔다.

- 관련 명세: §3~5 · R05 R06 R13 R25
- 여는 방법: 앱 시작 · + 메뉴 → 로컬 셸 · 닫힌 패널에서 Alt+8 (macOS ⌥⌘8)
- Figma: [명세](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=2-3) · [편집용 도면](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=5-16) · [캡처 5장](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=2-2)

### 배치와 치수

- 왼쪽 레일 48 · 전체 높이. 로고 24×24, 그 아래 메뉴 7개(버튼 40×36, 간격 4)
- 탭 줄 높이 38. 탭 32(위 여백 6), 왼쪽 여백 8. 탭 뒤에 새 탭(+), 분할 버튼 순서
- 세션 헤더 1줄, 높이 약 47(안쪽 여백 14×7, 위아래 1px 선)
- 헤더 순서: 아이콘 → 이름(굵게) → │ → 폴더 → 상태 알약 → PTY 크기 → 화면 복사(30×30, 그라데이션)
- 나머지 전부 터미널. 1280×800에서 1232×715

### 동작 규칙

- 탭 = 상태 점 7 + 이름 + 회색 보조 이름(로컬은 PC 이름) + 닫기. 이름 최대 폭 240, 넘치면 말줄임
- 폴더 경로가 길면 가운데를 줄이고 마지막 폴더를 남긴다
- 연결 경과 시간, 통계, 장식은 추가하지 않는다

### 창 크기별 변화

- 모든 폭에서 구조가 같다. 터미널만 늘어난다
- 탭 줄 폭 400 미만: 탭이 줄 폭에 맞춰 줄고 보조 이름을 숨긴다. 이름은 최소 24
- 헤더 폭 360 미만: 보조 설명을 숨긴다

### macOS에서 할 일

- 신호등 버튼이 탭 줄 왼쪽 끝에 오므로 로고는 탭 줄 아래로 내린다(허용된 차이)
- 로컬 셸은 로그인 셸(zsh 등). 상태 문구 CONPTY 대신 PTY
- 레일 비선택 아이콘 색은 TextFaint. 현재 macOS 코드는 TextMuted

| 기준 1280×800 | 좁은 창 800×600 | 중간 창 1040×700 | FHD 최대화 1920×1040 |
| --- | --- | --- | --- |
| ![S01 기준 1280×800](windows/S01-standard.png) | ![S01 좁은 창 800×600](windows/S01-compact.png) | ![S01 중간 창 1040×700](windows/S01-medium.png) | ![S01 FHD 최대화 1920×1040](windows/S01-fhd.png) |

## S02 · SSH 터미널

어느 서버에 있는지 항상 알 수 있고, 로컬 탭과 같은 모양을 유지한다.

- 관련 명세: §3~5 · R05 R06 R13 R16 R25
- 여는 방법: Home에서 연결 · Hosts 카드 클릭 · URI/인자 실행
- Figma: [명세](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=2-27) · [편집용 도면](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=5-85) · [캡처 5장](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=2-26)

### 배치와 치수

- 로컬 터미널과 같은 틀
- 헤더 순서: 아이콘 → SSH · 사용자@주소:포트 → │ → 원격 폴더 → 상태 알약 → PTY 크기 → 인코딩 메뉴(높이 30) → [재연결] → 화면 복사
- 재연결 버튼은 끊김·실패일 때만 보인다

### 동작 규칙

- 탭 이름 = 저장 이름 (주소). 저장 이름이 없으면 원격 호스트명, 그것도 없으면 주소:포트
- 상태 문구: STARTING 노랑 · RUNNING 초록 · DISCONNECTED/FAILED 빨강. 앱 언어와 관계없이 영어로 고정하고 로컬·Telnet 탭도 같다. 탭의 점도 같은 색
- 등록한 Windows 캡처의 CONNECTING/CONNECTED/연결 끊김은 이전 문구다(2026-12-30 소유자 결정, Windows 반영 전)
- 헤더 오른쪽 클릭: SSH 연결 정보 · 기록 시작/중지/저장 · 선택 텍스트 저장 · 기록 삭제
- 탭 오른쪽 클릭: 포트 포워딩…
- 헤더에 터미널/파일/명령/터널 버튼을 다시 넣지 않는다(R13)

### 창 크기별 변화

- 헤더 폭 460 미만: 정상 상태 알약을 숨긴다(탭의 점이 대신한다). 끊김·실패는 항상 표시
- 헤더 폭 360 미만: PTY 크기를 숨긴다
- 끊김 상태에서는 460 미만이면 PTY, 400 미만이면 인코딩, 360 미만이면 아이콘 순으로 숨긴다

### macOS에서 할 일

- 현재 macOS는 재연결 버튼이 상태 알약 왼쪽에 있다. Windows 순서로 옮긴다
- 헤더 아이콘 15 (현재 macOS 13)

| 기준 1280×800 | 좁은 창 800×600 | 중간 창 1040×700 | FHD 최대화 1920×1040 |
| --- | --- | --- | --- |
| ![S02 기준 1280×800](windows/S02-standard.png) | ![S02 좁은 창 800×600](windows/S02-compact.png) | ![S02 중간 창 1040×700](windows/S02-medium.png) | ![S02 FHD 최대화 1920×1040](windows/S02-fhd.png) |

## 상황별 화면

mock 서버와 데모 데이터로 만든 상황이다. 1280×800 기준이며, 좁은 창과 FHD 최대화가 필요한 상황은 [Figma 묶음](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=12-35)에 함께 있다.

| 번호 | 상황 | 기준 |
| --- | --- | --- |
| [S02-1](situations/S02-1.png) | 연결 중 | 노란 점과 STARTING. PTY 자리는 '터미널 닫힘' |
| [S02-2](situations/S02-2.png) | Telnet 세션 | 헤더 아래 줄에 Telnet 표시. 상태 RUNNING |
| [S02-3](situations/S02-3.png) | 헤더 오른쪽 클릭 메뉴 | 연결 정보 → 기록 시작/중지/저장/선택 저장/삭제. 할 수 없는 항목은 비활성 |
| [S02-4](situations/S02-4.png) | SSH 연결 정보 | 폭 420, 고정폭 10.5, 복사 버튼. Windows 결함: 창 배경이 앱 테마가 아닌 기본 회색이다. CardBg로 맞춘다 |
| [S02-5](situations/S02-5.png) | 인코딩 메뉴 | UTF-8 기본값 · EUC-KR · CP949 · ISO-8859-1. 이 세션에만 적용 |
| [S02-6](situations/S02-6.png) | 출력 검색 | 터미널 오른쪽 위에 검색칸 · 위 · 아래 · 닫기 |
| [S02-7](situations/S02-7.png) | 화면 복사 안내 | 복사 버튼 아래 그라데이션 말풍선, 약 1초 |
| [S02-8](situations/S02-8.png) | 기록 시작 확인 | 비밀 정보가 포함될 수 있음을 알린다. 기본은 취소 |
| [S02-10](situations/S02-10.png) | 기록 중 | 헤더 상태 왼쪽에 빨간 기록 표시 |
| [S02-9](situations/S02-9.png) | 탭이 넘칠 때 | 좌우 화살표(폭 24)로 이동. +와 분할 버튼은 항상 보인다 |

[표준 관리 규칙](../../standards.md) · [UI 화면 목록](../../README.md) · [Windows 기준과 macOS 작업 지침](../../figma.md)
