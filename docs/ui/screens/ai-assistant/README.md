# AI Chat

- 상태: **Pending** — Windows 기준 후보를 등록했고 소유자의 화면별 승인을 기다린다
- 관련 명세: [PRODUCT_SPEC](../../../PRODUCT_SPEC.md) §4, §9 · R07/R24; §10 R23
- 기준 후보: Windows 0.8.1 · 소스 3c75687 · Windows 11 · 배율 150% · 어두운 테마 · 한국어 · 데모 데이터 (2026-12-30)
- 작업 순서: Windows 먼저, macOS 후속 ([R27](../../../PRODUCT_SPEC.md))
- QA: 격리한 시험 빌드에서 화면만 확인. 실제 서버 사용과 macOS 비교는 미검증

## S08 · AI 채팅

터미널 오류를 옆에서 물어본다. 선택 기능이며 터미널을 가리지 않는다.

- 관련 명세: §4 §9 · R07 R24
- 여는 방법: Alt+5 (macOS ⌥⌘5). 열리면 질문칸에 포커스
- Figma: [명세](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=2-175) · [편집용 도면](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=5-978) · [캡처 5장](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=2-174)

### 배치와 치수

- 패널 머리줄: 아이콘 + AI 채팅 · + 새 대화 · 설정 32×32 · 닫기
- 대화 탭 줄 → 공급자/모델 안내 12 → 대화 → 입력 상자
- 입력 상자: 모서리 16 · 여백 8. 질문칸(52~132) → 첨부(+) · 캡처 · 모델 선택 · 보내기(원형 32)
- 빈 대화: 아이콘 24 · 제목 16 · 안내 13, 가운데 정렬

### 동작 규칙

- Enter 전송, Alt+Enter 줄바꿈(macOS Option+Return)
- 보낼 내용이 없으면 보내기 비활성. 캡처할 활성 터미널이 없으면 캡처 비활성
- 질문은 오른쪽 말풍선(왼쪽 여백 32, 모서리 14), 답변은 말풍선 없이 본문
- 입력 상자는 포커스가 있을 때만 AccentTeal 테두리

### 창 크기별 변화

- 대화와 입력 상자 최대 폭 760, 가운데 정렬
- 패널 높이 300 미만: 공급자 안내 줄을 숨긴다
- 입력 상자는 패널 높이의 65%까지만 커진다

### macOS에서 할 일

- 답변 서식과 코드 복사(R24)는 구현 여부를 확인한 뒤 맞춘다

### 따라 하지 말 것 (Windows 결함)

- Windows: 800×600에서 빈 대화 안내의 제목과 문구가 잘려 아이콘만 보인다. 따라 하지 않는다

| 기준 1280×800 | 좁은 창 800×600 | 중간 창 1040×700 | FHD 최대화 1920×1040 |
| --- | --- | --- | --- |
| ![S08 기준 1280×800](windows/S08-standard.png) | ![S08 좁은 창 800×600](windows/S08-compact.png) | ![S08 중간 창 1040×700](windows/S08-medium.png) | ![S08 FHD 최대화 1920×1040](windows/S08-fhd.png) |

[표준 관리 규칙](../../standards.md) · [UI 화면 목록](../../README.md) · [Windows 기준과 macOS 작업 지침](../../figma.md)
