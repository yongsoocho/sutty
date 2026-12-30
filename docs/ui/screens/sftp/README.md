# SFTP / 활성 셸 Files

- 상태: **Pending** — Windows 기준 후보를 등록했고 소유자의 화면별 승인을 기다린다
- 관련 명세: [PRODUCT_SPEC](../../../PRODUCT_SPEC.md) §3~4, §7 · R05/R13/R15/R19~R22; §10 R23
- 기준 후보: Windows 0.8.1 · 소스 3c75687 + R15 여백 정리(목록 6:4) · Windows 11 · 배율 150% · 어두운 테마 · 한국어 · 데모 데이터 (2026-12-30)
- 작업 순서: Windows 먼저, macOS 후속 ([R27](../../../PRODUCT_SPEC.md))
- QA: 격리한 시험 빌드에서 화면만 확인. 실제 서버 사용과 macOS 비교는 미검증

## S11 · 세션 Files

지금 보고 있는 셸의 파일을 옆에 두고 작업.

- 관련 명세: §3~4 §7 · R05 R13 R15
- 여는 방법: Alt+9 (macOS ⌥⌘9)
- Figma: [명세](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=3-53) · [편집용 도면](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=5-1345) · [캡처 5장](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=3-52)

### 배치와 치수

- 세션 도구 패널 안에 Transfers와 같은 파일 브라우저
- 전송 큐 줄은 없다. 전송은 브라우저 아래 작은 목록에 표시
- 치수와 버튼은 S06과 같다. 닫기 버튼은 도구 패널의 별도 줄에 있다
- 위아래 배치의 높이 비율은 서버 6 : 내 PC 4

### 동작 규칙

- 활성 탭을 바꾸면 그 세션의 파일을 보여준다
- Alt+8로 닫고 터미널로 돌아간다

### 창 크기별 변화

- 세션 폭 960 이상: 오른쪽. 도구 폭은 1280에서 약 512, 1920 이상에서 640
- 960 미만: 아래(D3, 기존 세션 영역 기준 유지)
- 파일 목록 자체가 위아래로 배치되면 서버 위, 로컬 아래(D4). 좌우/로컬 전용 배치는 기존대로.

### macOS에서 할 일

- R15 A안과 공통 파일 브라우저의 배치를 맞추되 Alt+9 전용 동작·기능 범위를 변경하지 않는다. D4의 목록 순서를 맞춘다.

### 따라 하지 말 것 (Windows 결함)

- Windows: Alt+3은 서버가 위, Alt+9는 내 PC가 위다. 순서가 반대다. 확정 D4: 두 진입점 모두 서버 위, 로컬 아래로 통일.
- Windows: 800×600에서는 내 PC 목록만 보이고 서버 목록은 스크롤해야 나온다. D1에 따라 최소 행 수 강제 없이 목록 및 필수 조작에 접근할 수 있게 한다.

| 기준 1280×800 | 좁은 창 800×600 | 중간 창 1040×700 | FHD 최대화 1920×1040 |
| --- | --- | --- | --- |
| ![S11 기준 1280×800](windows/S11-standard.png) | ![S11 좁은 창 800×600](windows/S11-compact.png) | ![S11 중간 창 1040×700](windows/S11-medium.png) | ![S11 FHD 최대화 1920×1040](windows/S11-fhd.png) |

[표준 관리 규칙](../../standards.md) · [UI 화면 목록](../../README.md) · [Windows 기준과 macOS 작업 지침](../../figma.md)
