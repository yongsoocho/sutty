# Home

- 상태: **Pending** — Windows 기준 후보를 등록했고 소유자의 화면별 승인을 기다린다
- 관련 명세: [PRODUCT_SPEC](../../../PRODUCT_SPEC.md) §3~4, §6 · R04/R14/R26; §10 R23
- 기준 후보: Windows 0.8.1 · 소스 3c75687 · Windows 11 · 배율 150% · 어두운 테마 · 한국어 · 데모 데이터 (2026-12-30)
- 작업 순서: Windows 먼저, macOS 후속 ([R27](../../../PRODUCT_SPEC.md))
- QA: 격리한 시험 빌드에서 화면만 확인. 실제 서버 사용과 macOS 비교는 미검증

## S03 · Home (새 연결)

주소만 넣으면 바로 연결. 자주 안 쓰는 항목은 접어 둔다.

- 관련 명세: §3~4 §6 · R04 R14 R26
- 여는 방법: Alt+1 (macOS ⌥⌘1) · 레일 1번 · 마지막 탭을 닫았을 때
- Figma: [명세](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=2-51) · [편집용 도면](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=5-167) · [캡처 5장](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=2-50)

### 배치와 치수

- 보조 패널 본문 여백 12, 카드 사이 12
- 카드 1 '새 연결'(모서리 10, 여백 12): 제목 16 → 설명 11 → 연결 방식 → 주소 → 사용자 + 포트(88) → 인증 → 비밀번호 → 저장 및 분류(접힘) → 고급 연결 옵션(접힘) → 연결
- 카드 2 '한 줄 연결': 명령 입력 + 즐겨찾기 + 열기
- 입력칸 높이 36 · 모서리 7 · 글자 12.5. 라벨 10.5 굵게. 인증 버튼 높이 34. 연결 버튼 높이 40 · 모서리 8 · 그라데이션 · 폭 전체

### 동작 규칙

- 인증 버튼 4개: 비밀번호 · 개인 키 · Agent · OTP/MFA. 선택하면 아래 입력칸만 바뀐다
- Telnet을 고르면 사용자·인증·고급 옵션을 숨긴다
- 라벨은 항상 입력칸 위. 자리표시자로 라벨을 대신하지 않는다

### 창 크기별 변화

- 인증 줄 폭 420 미만: 2×2로 줄바꿈하고 두 열이 폭을 반씩 쓴다. 420 이상: 한 줄 4개
- 하단 패널(창 폭 1100 미만)에서는 카드가 창 폭 전체를 쓰고 세로로 스크롤한다

### macOS에서 할 일

- Agent 설명 문구는 macOS 에이전트 기준으로 바꾼다
- 자격 증명 저장 문구의 'Windows 사용자'는 'macOS 키체인'으로 바꾼다

### 따라 하지 말 것 (Windows 결함)

- Windows: 입력칸 글자가 세로 가운데보다 약 3 위에 있다. macOS는 가운데로 맞춘다

| 기준 1280×800 | 좁은 창 800×600 | 중간 창 1040×700 | FHD 최대화 1920×1040 |
| --- | --- | --- | --- |
| ![S03 기준 1280×800](windows/S03-standard.png) | ![S03 좁은 창 800×600](windows/S03-compact.png) | ![S03 중간 창 1040×700](windows/S03-medium.png) | ![S03 FHD 최대화 1920×1040](windows/S03-fhd.png) |

## S21 · 열린 탭이 없을 때

앱을 끄지 않고 다음 연결을 준비한다.

- 관련 명세: §3 · R04 R05
- 여는 방법: 마지막 탭을 닫았을 때
- Figma: [명세](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=3-151) · [편집용 도면](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=5-1852) · [캡처 5장](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=3-150)

### 배치와 치수

- 가운데: 아이콘 34 → '열린 세션이 없습니다' → + 메뉴 안내 12
- Home 패널이 자동으로 열린다

### 동작 규칙

- 새 셸을 자동으로 열지 않는다
- '마지막 세션을 닫으면 Sutty 종료'는 기본 꺼짐

### 창 크기별 변화

- 패널 위치는 Home과 같은 규칙(창 폭 1100 기준)

### macOS에서 할 일

- 빨간 신호등 버튼은 앱 종료, ⌘W는 탭 닫기. 이 화면은 ⌘W로 마지막 탭을 닫았을 때 나온다

| 기준 1280×800 | 좁은 창 800×600 | 중간 창 1040×700 | FHD 최대화 1920×1040 |
| --- | --- | --- | --- |
| ![S21 기준 1280×800](windows/S21-standard.png) | ![S21 좁은 창 800×600](windows/S21-compact.png) | ![S21 중간 창 1040×700](windows/S21-medium.png) | ![S21 FHD 최대화 1920×1040](windows/S21-fhd.png) |

[표준 관리 규칙](../../standards.md) · [UI 화면 목록](../../README.md) · [Windows 기준과 macOS 작업 지침](../../figma.md)
