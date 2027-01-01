# 포트 포워딩

- 상태: **Pending** — Windows 기준 후보를 등록했고 소유자의 화면별 승인을 기다린다
- 관련 명세: [PRODUCT_SPEC](../../../PRODUCT_SPEC.md) §3, §6 · R13; §10 R23
- 2027-01-01 [#432](https://github.com/yongsoocho/sutty/pull/432) 변경안 승인 · [시안 1-tunnel](https://github.com/yongsoocho/sutty/blob/6a400a46bd07fbebeff4274df1a27ac2e4449d79/docs/ui/proposals/2027-01-01-ui-improvements/i1-tunnel-b.webp). 아래 기존 캡처는 변경 전 자료로 실기 확인 후 갱신한다.
- 기준 후보: Windows 1.0.0-pre.1 이후 · 소스 330f1b1 · Windows 11 · 배율 150% · 어두운 테마 · 한국어 · 데모 데이터 (2027-01-01)
- 작업 순서: Windows 먼저, macOS 후속 ([R27](../../../PRODUCT_SPEC.md))
- QA: 격리한 시험 빌드에서 화면만 확인. 실제 서버 사용과 macOS 비교는 미검증

## S10 · 세션 터널 (포트 포워딩)

이 세션에 속한 터널을 보고 켜고 끈다.

- 관련 명세: §3 §6 · R13
- 여는 방법: SSH 탭 오른쪽 클릭 → 포트 포워딩… (macOS는 이동 메뉴에도 있음)
- Figma: [명세](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=3-27) · [편집용 도면](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=5-1253) · [캡처 5장](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=3-26)

### 배치와 치수

- 첫 줄은 세션 터널 → 터널 추가… → 닫기(32×32, 평소 배경 없음). 아래에 설명과 목록을 둔다.
- 본문 최대 폭 840, 여백 12, 간격 14

### 동작 규칙

- 터널은 세션과 함께 끝난다. 여기서 추가한 터널은 이번 세션에만 유지
- 목록이 비면 안내 문구를 가운데에 둔다

### 창 크기별 변화

- 세션 영역 폭 960 이상: 터미널 1.4 : 도구 1 비율로 좌우. 도구 최대 640
- 960 미만: 터미널 1.4 : 도구 1 비율로 위아래

### macOS에서 할 일

- 비율과 분기점은 이미 같다

### 공통 레이아웃 예외 (D3 확정)

- 보조 패널은 논리 창 폭 1100, 세션 도구는 세션 영역 폭 960에서 내려간다. 둘의 위치가 서로 다른 구간은 정상이며 별도 분기점을 유지한다.

| 기준 1280×800 | 좁은 창 800×600 | 중간 창 1040×700 | FHD 최대화 1920×1040 |
| --- | --- | --- | --- |
| ![S10 기준 1280×800](windows/S10-standard.png) | ![S10 좁은 창 800×600](windows/S10-compact.png) | ![S10 중간 창 1040×700](windows/S10-medium.png) | ![S10 FHD 최대화 1920×1040](windows/S10-fhd.png) |

## 상황별 화면

mock 서버와 데모 데이터로 만든 상황이다. 1280×800 기준이며, 좁은 창과 FHD 최대화가 필요한 상황은 [Figma 묶음](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=12-295)에 함께 있다.

| 번호 | 상황 | 기준 |
| --- | --- | --- |
| [S10-1](situations/S10-1.png) | 터널 추가 | 종류 → 바인드 → 수신 포트 → 목적지. 추가만 하고 시작하지 않는다 |
| [S10-2](situations/S10-2.png) | 잘못된 포트 | 창을 닫지 않고 아래에 이유를 표시 |
| [S10-3](situations/S10-3.png) | 터널 추가 직후 | 주소 → '중지됨' → 버튼이 바로 보인다. 추가만 하고 시작하지 않으며 '중지'는 꺼져 있다 |
| [S10-4](situations/S10-4.png) | 수신 중 | 주소 12 고정폭 → 상태 → 버튼. '시작 / 다시 시도'는 꺼지고 '중지'만 누를 수 있다. 시작하면 키보드 포커스가 '중지'로 간다 |
| [S10-5](situations/S10-5.png) | 포트 충돌 | 위에 한 줄, 해당 카드에 빨간 이유. 키보드 포커스는 '시작 / 다시 시도'에 남는다 |

[표준 관리 규칙](../../standards.md) · [UI 화면 목록](../../README.md) · [Windows 기준과 macOS 작업 지침](../../figma.md)
