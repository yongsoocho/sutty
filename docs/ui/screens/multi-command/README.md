# Multi Command

- 상태: **Pending** — Windows 기준 후보를 등록했고 소유자의 화면별 승인을 기다린다
- 관련 명세: [PRODUCT_SPEC](../../../PRODUCT_SPEC.md) §4, §7~8 · R11; §10 R23
- 2027-01-01 [#432](https://github.com/yongsoocho/sutty/pull/432) 변경안 승인 · [시안 5](https://github.com/yongsoocho/sutty/blob/6a400a46bd07fbebeff4274df1a27ac2e4449d79/docs/ui/proposals/2027-01-01-ui-improvements/i5-b.webp) · [시안 6](https://github.com/yongsoocho/sutty/blob/6a400a46bd07fbebeff4274df1a27ac2e4449d79/docs/ui/proposals/2027-01-01-ui-improvements/i6-b.webp). 아래 기존 캡처는 변경 전 자료로 실기 확인 후 갱신한다.
- 기준 후보: Windows 1.0.0-pre.1 이후 · 소스 330f1b1 · Windows 11 · 배율 150% · 어두운 테마 · 한국어 · 데모 데이터 (2027-01-01)
- 작업 순서: Windows 먼저, macOS 후속 ([R27](../../../PRODUCT_SPEC.md))
- QA: 격리한 시험 빌드에서 화면만 확인. 실제 서버 사용과 macOS 비교는 미검증

## S09 · Multi Command (다중 명령)

여러 서버를 골라 같은 명령을 실행하고 결과를 나란히 비교.

- 관련 명세: §4 §7~8 · R11
- 여는 방법: Alt+6 (macOS ⌥⌘6)
- Figma: [명세](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=3-3) · [편집용 도면](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=5-1096) · [캡처 5장](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=3-2)

### 배치와 치수

- 가운데(탭 줄 아래 전체): 제목 + 선택 수 알약 + 안내 → 현재 페이지 선택 / 전체 해제 / 페이지 이동 → 안내 11 → 3×3 칸
- 칸: 여백 10 · 모서리 8 · 간격 8. 체크박스+이름 → 주소 → 실행 방식 → 마지막 출력 → 상태 점과 세션 헤더와 같은 상태 문구. 왼쪽은 연결 상태, 오른쪽은 성공 또는 실패와 종료 코드 등 실행 결과다. 오른쪽 안내에 성공·실패 수를 표시한다
- 오른쪽 패널 첫 줄: ‘명령 실행 / SFTP 전송’ 전환 → 닫기 32×32
- 명령 실행: 입력 160(안내는 입력칸 안) → 실행 버튼 32 → 명령 모음집. SFTP 전송: 대상 폴더 → 파일/폴더 업로드 → 경로 다운로드

### 동작 규칙

- 들어올 때 선택은 모두 해제. 세션과 결과는 유지
- 실행 전에 대상과 명령을 확인하는 창을 항상 보여준다. 환경·태그와 무관한 동일 확인 흐름(기본 취소); 기존 터미널 직접 입력 동의 유지. R11 갱신([#372](https://github.com/yongsoocho/sutty/issues/372)): PROD 전용 추가 확인과 시스템 생성 경고/강조 제거. Windows는 [#374](https://github.com/yongsoocho/sutty/issues/374)에서 제거하고 S09-4 캡처를 갱신했다. Figma도 S09-4를 새 캡처로 바꾸고 S09-5를 폐기된 후보로 표시했다(2026-12-30).
- 빈 칸은 '비어 있음'으로 두고 9칸을 유지한다. 9개가 넘으면 페이지를 나눈다

### 창 크기별 변화

- 항상 3열 × 3행. 칸은 최소 190×200, 그보다 좁으면 가로·세로 스크롤
- 이 화면의 패널은 좁은 창에서도 아래로 내려가지 않고 오른쪽에 있다
- 패널 폭: 최소 min(280, 본문의 45%), 최대 min(600, 본문의 40%)

### macOS에서 할 일

- 터미널은 가려져 있어도 연결을 유지한다

| 기준 1280×800 | 좁은 창 800×600 | 중간 창 1040×700 | FHD 최대화 1920×1040 |
| --- | --- | --- | --- |
| ![S09 기준 1280×800](windows/S09-standard.png) | ![S09 좁은 창 800×600](windows/S09-compact.png) | ![S09 중간 창 1040×700](windows/S09-medium.png) | ![S09 FHD 최대화 1920×1040](windows/S09-fhd.png) |

## 상황별 화면

[#433 변경 후 Windows 검토용 캡처 · 설정과 표시](../../first-use-2027-01-01.md#설정과-표시). 아래의 이전 캡처와 동작이 다르면 최신 공통 기획을 따른다.

mock 서버와 데모 데이터로 만든 상황이다. 1280×800 기준이며, 좁은 창과 FHD 최대화가 필요한 상황은 [Figma 묶음](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=12-258)에 함께 있다.

| 번호 | 상황 | 기준 |
| --- | --- | --- |
| [S09-1](situations/S09-1.png) | 대상을 고르지 않음 | 안내 창, 확인 버튼 하나 |
| [S09-2](situations/S09-2.png) | 여러 세션 선택 | 선택 수를 알약에 표시 |
| [S09-3](situations/S09-3.png) | 터미널 입력이 섞인 실행 | 명령 → 대상 → 직접 입력 경고와 동의 체크. 체크 전에는 보내기 비활성 |
| [S09-4](situations/S09-4.png) | 실행 전 대상 확인 | 명령 → 모든 대상의 이름·주소·방식 → 주의 순서. 실행 버튼에 대상 수를 표시한다. 기본은 취소. 환경·태그와 무관하게 이 확인 하나만 거친다 |
| [S09-5](situations/S09-5.png) | 과거 운영 서버 재확인 | **폐기된 후보** — #372 P01에 따라 새 구현에 사용하지 않는다. 기록 이미지만 보존. |
| [S09-6](situations/S09-6.png) | 실행 중 | 입력을 잠그고 취소 요청 버튼을 표시 |
| [S09-7](situations/S09-7.png) | 결과 | 칸마다 명령·출력과 결과. 실패는 오류색으로 표시 |
| [S09-8](situations/S09-8.png) | SFTP 전송 | 첫 줄에서 전환. 대상 폴더 → 파일/폴더 업로드 → 경로 다운로드 |

[표준 관리 규칙](../../standards.md) · [UI 화면 목록](../../README.md) · [Windows 기준과 macOS 작업 지침](../../figma.md)
