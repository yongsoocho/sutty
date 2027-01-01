# Sutty 문서 / Documentation

**기획은 한 곳에서만 관리한다: [PRODUCT_SPEC.md — 통합 제품 기획](PRODUCT_SPEC.md).** Windows/macOS는 같은 기획이며 별도 명세를 중복 작성하지 않는다. macOS는 Apple Silicon arm64만 지원한다.

#419 이후의 [AI 대화와 티티](PRODUCT_SPEC.md#9-ai-채팅--ai-chat), [패널 폭과 로컬 데이터](PRODUCT_SPEC.md#settings-local-data)는 통합 기획에서 확인한다. [변경 이력](PLANNING_HISTORY.md#after-419)에 초기 화면에서 발견한 문제와 최종 결정을 정리했다.

| 문서 | 역할 |
| --- | --- |
| [PRODUCT_SPEC.md](PRODUCT_SPEC.md) | 최신 확정 제품 범위, 공통 기능·UX·기본값·플랫폼 차이, 미확정 사항, QA/CI 원칙 |
| [ui/README.md](ui/README.md) | 공통 UI 표준 화면(R23): 화면별 승인 스크린샷, 시각 기준 및 플랫폼 예외 관리. PRODUCT_SPEC의 보조 자료, 별도 기획 아님 |
| [PLANNING_HISTORY.md](PLANNING_HISTORY.md) | Alpha 1부터 현재까지 버전별 기획·결정일·태그 커밋·이슈/PR 출처, 변경/대체 및 향후 목표 기록. 최신 기획의 근거이며 독립 명세 아님 |
| [REQUIREMENTS.md](REQUIREMENTS.md) | 기존 요구사항 ID와 구현·검증 추적. 최신 기획과 충돌 시 PRODUCT_SPEC 우선, 상태는 실제 검증에 맞춰 변경 |
| [KEYBOARD_SHORTCUTS.md](KEYBOARD_SHORTCUTS.md) · [DAILY_WORKFLOW.md](DAILY_WORKFLOW.md) · [AI_ASSISTANT.md](AI_ASSISTANT.md) · [THEMES.md](THEMES.md) | 기능별 사용자 가이드/참고 |
| [macOS/FEATURE_PARITY.md](../macOS/FEATURE_PARITY.md) · [macOS/README.md](../macOS/README.md) | 플랫폼 구현 차이·빌드 및 검증 상태, 별도 제품 기획 아님 |
| [MIGRATION.md](MIGRATION.md) · [REFERENCE.md](REFERENCE.md) · [SUPPORTED_ENVIRONMENTS.md](SUPPORTED_ENVIRONMENTS.md) | 세부 호환성/기술 및 실환경 지원 자료. 과거 상태/검증 조건과 최신 명세를 구분 |
| [DEVELOPMENT_PLAYBOOK.md](DEVELOPMENT_PLAYBOOK.md) · [RELEASE_GOVERNANCE.md](RELEASE_GOVERNANCE.md) · [RELEASE_ACCEPTANCE.md](RELEASE_ACCEPTANCE.md) | 기술·안전·배포 검사 참고. 최신 최소 CI/QA 운영은 통합 기획 §11 및 실제 규칙/워크플로가 우선 |
| [adr/](adr/) · [evidence/](evidence/) · [releases/](releases/) | 당시 결정의 기술 배경·검증/배포 이력. 과거 사실을 임의 수정하지 않음 |
| [PRO_EMBEDDED_LLM_DESIGN.md](PRO_EMBEDDED_LLM_DESIGN.md) | Pro v2.0.0 내장 LLM 설계 초안(R18, [#299](https://github.com/yongsoocho/sutty/issues/299)). 착수 전 검토용 보조 자료이며 확정 기획·구현 승인 아님 |
| [proposals/2027-01-01-terminal-input.md](proposals/2027-01-01-terminal-input.md) | 터미널 입력·명령어 추천 이슈 6건(#422~#426, #428)의 원인과 기획 제안 7건. **1~4번 승인, 5~7번 보류**, 구현 전 |

## 과거 기획과 신규 작업

- [PRODUCT_DIRECTION.md](PRODUCT_DIRECTION.md), [PRODUCT_SCOPE.md](PRODUCT_SCOPE.md), [ROADMAP.md](ROADMAP.md), [ALPHA4_EXECUTION_PLAN.md](ALPHA4_EXECUTION_PLAN.md) 등은 이전 제품 방향/개발 단계 기록이다. 기존 링크와 내용을 보존하지만 **현재 제품 기획의 근거로 단독 사용하지 않는다**. 다른 과거 문서의 플랫폼 제외·기능 제공 여부·과도한 검증·기한 등은 최신 통합 기획과 현재 코드/지원 상태를 확인한다.
- 플랫폼별 구현/QA 백로그는 [Windows #286](https://github.com/yongsoocho/sutty/issues/286) / [macOS #287](https://github.com/yongsoocho/sutty/issues/287). 공통 기획 R01~R23 및 macOS M01~M02는 [PRODUCT_SPEC](PRODUCT_SPEC.md) 한 곳이 기준이다. 이슈에는 관련 R번호/실제 코드 변경·실기 검증 상태만 추적하며 별도 플랫폼 기획을 만들지 않는다. PR은 공통 명세 절·R번호·영향 플랫폼을 참조하고 Windows/macOS 구현 PR과 코드/CI/배포를 독립 유지한다. 닫힌 원본은 이력으로 보존한다.
- 승인 전에 새 기획을 구현하지 않는다. 사용자와 기능/기본값/예외를 확정한 즉시 PRODUCT_SPEC의 해당 절과 PLANNING_HISTORY에 결정일(KST)·목표 버전(미정 가능)·영향 플랫폼/에디션·정책 ID 및 이유/대체 관계·참조 링크를 기록한다. 실제 배포 버전/태그 기준 커밋·병합일·QA 상태는 별개이며 출시 시 버전별 이력을 갱신한다. 변경되는 실사용 가이드만 갱신하고 문서 중복 생성은 피한다. 대화 전체를 공개하지 않고 프로젝트 정책에 필요한 부분만 정리한다.
- 작업 전에 [AGENTS.md](../AGENTS.md)를 확인한다. PR 본문에 관련 명세 절과 필요 REQUIREMENTS ID를 명시하고, 실기 미검증은 그대로 기록한다. 별도 CI 추가, 자동 문서 생성, 새로운 기획용 DB/툴은 필요 없다.
