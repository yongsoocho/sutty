# Home

> [공통 로딩 표시](../../../PRODUCT_SPEC.md#공통-로딩-표시) · 2026-12-31 확정. 일반 앱 초기화가 300ms를 넘을 때만 메인 창 중앙에 96px 로고를 표시한다.

- 상태: **Pending** — Windows 기준 후보를 등록했고 소유자의 화면별 승인을 기다린다
- 관련 명세: [PRODUCT_SPEC](../../../PRODUCT_SPEC.md) §3~4, §6 · R04/R14/R26; §10 R23
- 기준 후보: Windows 1.0.0-pre.1 이후 · 소스 330f1b1 · Windows 11 · 배율 150% · 어두운 테마 · 한국어 · 데모 데이터 (2027-01-01)
- 작업 순서: Windows 먼저, macOS 후속 ([R27](../../../PRODUCT_SPEC.md))
- QA: 격리한 시험 빌드에서 화면만 확인. 실제 서버 사용과 macOS 비교는 미검증

## S03 · Home (새 연결)

주소만 넣으면 바로 연결. 자주 안 쓰는 항목은 접어 둔다.

- 관련 명세: §3~4 §6 · R04 R14 R26
- 여는 방법: Alt+1 (macOS ⌥⌘1) · 레일 1번 · 마지막 탭을 닫았을 때
- Figma: [명세](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=2-51) · [편집용 도면](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=5-167) · [캡처 5장](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=2-50)

### 배치와 치수

- 첫 줄은 제목 ‘새 연결’ 15와 닫기 32×32(평소 배경 없음)다. 바깥 카드는 없다. 본문 여백 12
- 설명 11 → 연결 방식 → 주소 → 사용자 + 포트(120) → 인증 → 비밀번호 → 연결 시 저장 선택 → 이름·그룹·태그(접힘) → 고급 연결 옵션(접힘) → 연결
- 카드 '한 줄 연결'(모서리 10): 명령 입력 + 즐겨찾기 + 열기
- 입력칸 높이 36 · 모서리 7 · 글자 12.5. 라벨 10.5 굵게. 인증 버튼 높이 34. 연결 버튼 높이 40 · 모서리 8 · 그라데이션 · 폭 전체

### 동작 규칙

- 인증 버튼 4개: 비밀번호 · 개인 키 · Agent · OTP/MFA. 선택하면 아래 입력칸만 바뀐다
- Telnet을 고르면 사용자·인증·고급 옵션을 숨긴다. 주소 아래 왼쪽에 포트를 두고 터미널에서 로그인한다고 안내한다
- 라벨은 항상 입력칸 위. 자리표시자로 라벨을 대신하지 않는다

### 창 크기별 변화

- 인증 줄 폭 420 미만(기본 패널 폭 400 포함): 2×2로 줄바꿈하고 두 열이 폭을 반씩 쓴다. 420 이상: 한 줄 4개
- 하단 패널(창 폭 1100 미만)에서는 창 폭 전체를 쓰고 세로로 스크롤한다. 첫 줄은 고정된다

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

## 상황별 화면

[#433 변경 후 Windows 검토용 캡처 · 첫 연결과 저장](../../first-use-2027-01-01.md#첫-연결과-저장). 아래의 이전 캡처와 동작이 다르면 최신 공통 기획을 따른다.

mock 서버와 데모 데이터로 만든 상황이다. 1280×800 기준이며, 좁은 창과 FHD 최대화가 필요한 상황은 [Figma 묶음](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=12-70)에 함께 있다.

| 번호 | 상황 | 기준 |
| --- | --- | --- |
| [S03-1](situations/S03-1.png) | 개인 키 인증 | 파일 경로 + 찾기, 키 암호(선택) |
| [S03-2](situations/S03-2.png) | Agent 인증 | 입력칸 대신 안내 상자 |
| [S03-3](situations/S03-3.png) | OTP / MFA | 비밀번호 칸 아래에 안내 한 줄 |
| [S03-4](situations/S03-4.png) | 주소 없이 연결을 누름 | 연결 버튼 바로 위에 빨간 글 한 줄. 창을 띄우지 않는다 |
| [S03-5](situations/S03-5.png) | 값을 입력한 상태 | 포커스 칸은 AccentBlue 테두리와 지우기 × |
| [S03-6](situations/S03-6.png) | 이름·그룹·태그 펼침 | 저장과 자격 증명 선택은 밖에 둔다. 이름 → 그룹 → 환경 → 즐겨찾기 → 태그 |
| [S03-7](situations/S03-7.png) | 고급 옵션 펼침 | Bastion 1회 사용 → 연결 경로 → 엄격 경로 → 연결 유지 → 포트 포워딩 |
| [S03-8](situations/S03-8.png) | SSH Jump 경로 | 경로를 고르면 필요한 칸만 아래에 나타난다 |
| [S03-9](situations/S03-9.png) | 포트 포워딩 Local | 바인드 주소·포트, 대상 주소·포트 |
| [S03-10](situations/S03-10.png) | Telnet 선택 | 사용자·인증·고급 옵션이 사라지고 주소와 포트만 남는다 |
| [S03-11](situations/S03-11.png) | 한 줄 연결 입력 | 즐겨찾기 별과 열기 버튼 |

[표준 관리 규칙](../../standards.md) · [UI 화면 목록](../../README.md) · [Windows 기준과 macOS 작업 지침](../../figma.md)
