# 공통 UI 표준 화면 / Common UI references

통합 제품 기획 [PRODUCT_SPEC.md](../PRODUCT_SPEC.md) §10 R23의 시각적 보조 자료다. Windows와 macOS는 동일 화면 구조/동작을 기준으로 개발하되 플랫폼 고유 네이티브 표현은 허용한다. 독립된 제품 기획이나 지원 여부의 증거가 아니다.

**현재 상태:** v0.8.0 QA 기준을 담을 문서 뼈대만 확정. Windows 1.0.0-pre.1 이후(330f1b1) 화면을 기준 후보로 등록했으며(R27, 2027-01-01 갱신) 승인된 화면은 아직 없다. 실제 소유자 QA 후 기준 이미지를 채운다. 기존 기획과 구현/정식 출시 승인 여부는 별개다. R27 D1~D5 및 OS 배율 적용 후 약 1920×1080 이상 유효 작업 영역 최적화는 소유자가 확정했으며 기존 후보 이미지는 구현·실기 확인 후 갱신한다. 상세 결정은 [작업 지침 §6](figma.md)을 참조한다.

- [Windows 기준과 macOS 작업 지침](figma.md): 창 크기 규칙, 단축키, 색과 치수, 결정할 것, Figma 노드
- [표준 관리 규칙](standards.md)
- [화면별 작성 템플릿](screen-template.md)
- [2027-01-01 첫 사용과 명령 실행 · Windows 확인 기록](first-use-2027-01-01.md) (#433 승인 범위와 변경 후 캡처)
- [UI 점검 제안 2026-12-31](proposals/2026-12-31-ui-audit/README.md): AS-IS/TO-BE 도안, 6·10·11번 승인 (#410)

| 화면 | 관련 명세 | 스크린샷 상태 |
| --- | --- | --- |
| [기본 터미널](screens/main-terminal/README.md) | §3~5 · R05/R06/R13/R16/R25 | 후보 등록 · 승인 대기 |
| [Home](screens/home/README.md) | §3~4, §6 · R04/R14/R26 | 후보 등록 · 승인 대기 |
| [Hosts / 저장 호스트](screens/session-manager/README.md) | §4, §6 · R14/R26 | 후보 등록 · 승인 대기 |
| [연결 양식 및 대화상자](screens/connection-dialog/README.md) | §6 · R14 | 후보 등록 · 승인 대기 |
| [SFTP / 활성 셸 Files](screens/sftp/README.md) | §3~4, §7 · R05/R13/R15/R19~R22 | 후보 등록 · 승인 대기 |
| [Transfers / 전송](screens/transfer-queue/README.md) | §4, §7 · R02/R03/R12/R15/R19~R22 | 후보 등록 · 승인 대기 |
| [Commands](screens/commands/README.md) | §4, §8 | 후보 등록 · 승인 대기 |
| [AI Chat](screens/ai-assistant/README.md) | §4, §9 · R07/R24 | 후보 등록 · 승인 대기 |
| [Multi Command](screens/multi-command/README.md) | §4, §7~8 · R11 | 후보 등록 · 승인 대기 |
| [터미널 분할](screens/split-view/README.md) | §3~4 · R05/R13 | 후보 등록 · 승인 대기 |
| [Settings](screens/settings/README.md) | §2, §4~5, §10 · R04/R07/R16 | 후보 등록 · 승인 대기 |
| [포트 포워딩](screens/tunnels/README.md) | §3, §6 · R13 | 후보 등록 · 승인 대기 |

이 목록은 현재 기획의 화면/작업 흐름을 찾아보기 위한 초기 분류다. 새 버튼·메뉴·화면이나 기능의 구현 지시가 아니다. 기존 동작과 다르거나 화면이 불필요하게 분리된 경우 새 기획을 추정하지 말고 소유자와 확인한다.
