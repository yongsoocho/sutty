# Commands

- 상태: **Pending** — Windows 기준 후보를 등록했고 소유자의 화면별 승인을 기다린다
- 관련 명세: [PRODUCT_SPEC](../../../PRODUCT_SPEC.md) §4, §8; §10 R23
- 기준 후보: Windows 1.0.0-pre.1 이후 · 소스 330f1b1 · Windows 11 · 배율 150% · 어두운 테마 · 한국어 · 데모 데이터 (2027-01-01)
- 작업 순서: Windows 먼저, macOS 후속 ([R27](../../../PRODUCT_SPEC.md))
- QA: 격리한 시험 빌드에서 화면만 확인. 실제 서버 사용과 macOS 비교는 미검증

## S07 · Commands (명령 모음집)

자주 쓰는 명령을 저장하고 활성 셸에서 한 번에 실행.

- 관련 명세: §4 §8 · R07
- 여는 방법: Alt+4 (macOS ⌥⌘4)
- Figma: [명세](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=2-151) · [편집용 도면](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=5-829) · [캡처 5장](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=2-150)

### 배치와 치수

- 첫 줄은 검색칸(높이 32) → 새 명령(+) 32×32 → 닫기 32×32다. +를 누르면 이름·명령 입력란이 열리고 다시 누르면 닫힌다. 다중 명령 안에서는 모음집 자체 제목과 대상 안내를 유지한다
- 카드: 여백 11×10 · 모서리 8 · 간격 6. 이름 12.5 굵게 + 실행 22×22 + 삭제 22×22 → 명령 11 고정폭(배경 InputBg, 모서리 5)

### 동작 규칙

- $1, $2가 있으면 카드 안에 값 입력칸과 실행 버튼이 펼쳐진다. 모두 입력한 뒤 Enter 또는 실행으로 요청한다.
- 삭제한 직후 7초간 마지막 명령을 되돌릴 수 있다.
- 실행 대상은 활성 탭 하나. R11 갱신([#372](https://github.com/yongsoocho/sutty/issues/372)): 시스템 생성 PROD 배지/경고/강조는 제거하고 활성 대상 식별 및 사용자 지정 이름·태그는 보존한다.
- 저장한 명령이 위, 기본 제공 명령이 아래

### 창 크기별 변화

- 항상 1열. 하단 패널에서는 폭 전체를 쓰고 스크롤

### macOS에서 할 일

- 로컬 탭일 때 'Linux 서버용 명령' 안내 한 줄은 macOS 고유로 유지해도 된다

| 기준 1280×800 | 좁은 창 800×600 | 중간 창 1040×700 | FHD 최대화 1920×1040 |
| --- | --- | --- | --- |
| ![S07 기준 1280×800](windows/S07-standard.png) | ![S07 좁은 창 800×600](windows/S07-compact.png) | ![S07 중간 창 1040×700](windows/S07-medium.png) | ![S07 FHD 최대화 1920×1040](windows/S07-fhd.png) |

## 상황별 화면

[#433 변경 후 Windows 검토용 캡처 · 명령 모음집](../../first-use-2027-01-01.md#명령-모음집). 아래의 이전 캡처와 동작이 다르면 최신 공통 기획을 따른다.

mock 서버와 데모 데이터로 만든 상황이다. 1280×800 기준이며, 좁은 창과 FHD 최대화가 필요한 상황은 [Figma 묶음](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=12-206)에 함께 있다.

| 번호 | 상황 | 기준 |
| --- | --- | --- |
| [S07-1](situations/S07-1.png) | 새 명령 입력 | + 버튼으로 연다. 이름 → 명령 → $1 안내 → 추가 |
| [S07-2](situations/S07-2.png) | 값이 필요한 명령 | 카드 안에 값 입력칸과 실행 버튼 |
| [S07-3](situations/S07-3.png) | 검색 결과 없음 | '저장된 명령이 없습니다' |
| [S07-4](situations/S07-terminal.png) | 활성 셸 실행 | 모음집과 폭을 유지한다. [이전 결과 패널](situations/S07-4.png)은 폐기한 동작이다. |

[표준 관리 규칙](../../standards.md) · [UI 화면 목록](../../README.md) · [Windows 기준과 macOS 작업 지침](../../figma.md)
