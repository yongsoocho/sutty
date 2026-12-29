# Sutty Product Scope / Sutty 제품 범위

> **Historical / 이전 기획 (2026-12-29 superseded).** 이 문서는 당시 상태와 결정 근거를 보존한다. 최신 확정 제품 기획(Windows/macOS 공통, Apple Silicon arm64 전용)은 [PRODUCT_SPEC.md](PRODUCT_SPEC.md)를 따른다. 아래의 플랫폼 제외·과거 범위·검증 목표가 상충하면 통합 기획이 우선한다.


> Sutty is a local-first Windows SSH/SFTP operations workspace for individuals and small teams.
>
> Sutty는 개인과 소규모 팀을 위한 Windows local-first SSH/SFTP operations workspace입니다.

[English](#english) · [한국어](#한국어)

## English

### Product promise

Sutty lets a user finish everyday Windows server work in one local workspace: connect over SSH, use an interactive terminal, run structured commands, move files safely over SFTP, reuse command templates, and deliberately operate on selected sessions.

Local-first is a product boundary, not a temporary implementation detail:

- no Sutty account or cloud backend;
- no automatic terminal upload. Optional [AI Chat](AI_ASSISTANT.md) defaults to loopback. Cloud model lookup requires confirmation. Messages are sent immediately on submission and include the question, recent chat text and manual attachments including captures. Cloud use requires a user-provided key and may incur charges;
- settings, history, saved hosts, trust records, and transfer recovery stay on the current Windows device;
- shareable definitions must be credential-free and require local credential binding after import.

SSH reconnect requires an explicit action. Check the saved destination and route before opening a fresh shell. Resume files and start tunnels separately. See [pilot checks](RELEASE_ACCEPTANCE.md).

### App navigation and core execution surfaces

Logout closes the owning shell tab by default; Settings can retain it. A tab whose connection was lost, or
whose idle shell the server ended, stays with its output and a reconnect button. Automatic
last-tab closure returns to Home. Initial failures and pending-work recovery confirmation remain
visible. Home separates New connection from One-line connection, whose saves join Hosts favorites.

The selected local or SSH shell anchors the workspace. A fresh start opens PowerShell;
the `+` menu also offers CMD. Closing the last tab returns to Home and starts no shell. Global **Home**, **Hosts**, **Transfers**, and
**Commands** keep the terminal visible, opening on the right in wide windows and below it under
1100 logical pixels. **Settings** is a full-page view that covers the shell while sessions stay
alive. Each selected SSH tab opens **Files**, **Commands**, and **Tunnels** beside or, in narrow
layouts, below its terminal for the exact host context. Cards, controls, and file panes adapt to
available width. **Multi Command** is a separate navigation destination (`Alt+6`) that covers
the central shell with a 3×3 session grid while open shells keep running. Previous and Next show
all 16 supported local/SSH tabs across up to two pages. The existing command library sits on the right.
Narrow windows retain the 3×3 layout with scrolling. Free-form and saved commands go to checked,
connected Sutty SSH or running local/external sessions on the current page after an exact-target and command preview.
Local/external terminal input additionally requires separate default-off approval on every run,
because the foreground program and exit status cannot be guaranteed. Entering Multi Command or changing pages
clears all targets while retaining session results. Select page checks eligible sessions on the current page.
Structured SSH exec does not share the visible terminal's directory, environment,
or sudo state. A finite wait and cancellation leave unconfirmed remote outcomes explicit.

The clipboard icon beside `CONPTY` / `PTY` dimensions copies what the active terminal shows right
now as plain text, including prompts and typed commands. Scrollback outside the view is left out,
and a blank screen leaves the clipboard unchanged. App and
terminal appearance includes [36 named palettes](THEMES.md) with Sutty's gradient accents.

The following execution surfaces remain part of the Alpha capability contract; this table is a
capability classification, not the visual navigation hierarchy.

| Surface | Alpha contract |
| --- | --- |
| Local | Tabbed PowerShell and Windows Command Prompt (`cmd.exe`) sessions through ConPTY; workspace restoration preserves the selected shell. |
| Terminal | Persistent interactive SSH PTY with resize, keyboard, mouse, Unicode/IME, search, and clipboard handling. |
| Commands runner | Structured non-interactive commands with distinct input/output blocks, status, timing, and cancellation. The legacy persisted value `Repl` remains internal for compatibility. |
| Files | Session-bound Local ↔ Remote panes and safe multi-selection upload/download workflows with explicit collision handling. |
| Multi | Structured commands and SFTP operations sent only to explicitly selected sessions; default selection is zero. |

### Two common capabilities

| Capability | Alpha contract |
| --- | --- |
| Saved Hosts | Local profiles, tags, groups, environments, favorites, routes, tunnels, and optional encrypted credential references. |
| Commands | Local reusable command templates with parameter substitution, available across session workflows. |

Small-team support means credential-free, file/Git-based sharing of host, route, tunnel, and command definitions. Each user binds local credentials after import. It does not mean accounts, shared credentials, RBAC, central administration, or live collaboration.

An Alpha implementation is not a GA support claim. A capability becomes supported only when its normal, failure, cancellation, shutdown, migration, and relevant live-server paths have evidence.

### Planned declarative extensions

The planned MIT extension SDK v1 accepts declarative command packs and themes after core SSH/SFTP stabilization (#49). Installing a pack makes its definitions available locally. Running a command requires an explicit target, a command preview and the existing production approval. Extensions have no access to credentials, files, sockets, or executable hooks.

The planned GitHub catalog (#50) lists reviewed packages for explicit import, installation, update, rollback, deactivation and removal. Each release has a separately published SHA-256 digest. Matching a digest establishes integrity only. Both the SDK and catalog require acceptance with two independent packages.

### Explicitly unsupported

- FTP/FTPS, Telnet, Serial, RDP, VNC, and a built-in X server
- cloud accounts, cloud sync, hosted vaults, or a central control plane
- centralized identity, access policy, activity collection, or remote configuration enforcement
- terminal collaboration, mobile clients, and non-Windows desktop clients
- a built-in IDE, autonomous command generation or execution, paid plugin distribution or executable extensions

These items are outside the current product definition. They are not backlog promises.

### Non-negotiable safety rules

1. Unknown host keys require an explicit decision; changed keys fail closed.
2. Passwords, passphrases, OTP answers, private-key contents, and secret parameters are never plaintext persistent metadata.
3. Proxy, jump, or strict-route failure never falls back silently to Direct.
4. Existing destination files are not damaged by cancellation, disconnect, retry, resume, or checksum failure.
5. Multi starts with zero targets, shows the selected hosts, and requires extra confirmation for production-tagged targets.
6. Closing a session releases its Terminal, SFTP, tunnel, transfer, and callback resources.
7. UI controls represent working Core behavior; unfinished controls stay out of production UI.

### Feature admission test

A proposed feature enters the roadmap only when all answers are yes:

1. Does it improve safe SSH/SFTP work for an individual or small team on Windows?
2. Can it remain local-first without an account or control plane?
3. Can ownership, state, cancellation, shutdown, and error reporting be defined before UI work?
4. Can secrets and existing user data remain protected?
5. Can the normal and important failure paths be tested?

## 한국어

### 제품 약속

Sutty는 Windows에서 일상적인 서버 작업을 하나의 로컬 작업 공간에서 끝낼 수 있게 합니다. SSH 연결, 대화형 터미널, 구조화 명령 실행, 안전한 SFTP 파일 전송, 명령 템플릿 재사용, 사용자가 선택한 세션 대상 다중 작업이 핵심입니다.

Local-first는 임시 구현 방식이 아니라 제품 경계입니다.

- Sutty 계정과 클라우드 백엔드를 만들지 않습니다.
- 터미널을 자동 업로드하지 않습니다. 선택형 [AI 채팅](AI_ASSISTANT.md)의 기본은 로컬입니다. 클라우드 모델 목록을 조회할 때는 확인창이 표시됩니다. 전송하면 질문, 최근 대화 텍스트, 직접 첨부한 파일과 터미널 캡처가 즉시 전달됩니다. 클라우드 채팅에는 사용자가 제공한 키가 필요하며 요금이 발생할 수 있습니다.
- 설정, 기록, 저장 Host, 신뢰 정보, 전송 복구 상태는 현재 Windows 장치에 둡니다.
- 공유 정의에는 자격증명을 넣지 않으며 가져온 뒤 각 사용자가 로컬 자격증명을 연결해야 합니다.

### 앱 내비게이션과 핵심 실행 화면

SSH는 수동으로만 재연결합니다. 저장한 대상과 경로를 확인한 뒤 새 셸을 열며 전송 재개와 터널 시작은 각각 사용자가 선택합니다.

로그아웃하면 해당 탭만 자동으로 닫는 것이 기본값이며 설정에서 남겨둘 수 있습니다.
연결이 끊겼거나 서버가 유휴 상태의 셸을 끝낸 탭은 출력과 재연결 버튼을 남기고 닫지 않습니다.
마지막 탭이 닫히면 Home으로 돌아갑니다. 최초 연결 실패와 작업 복구 확인창은 유지합니다.
Home은 새 연결과 한 줄 연결을 분리하며 한 줄 연결 저장은 Hosts 즐겨찾기에 통합합니다.

선택한 로컬 또는 SSH 셸을 중심으로 작업합니다. 새로 시작하면
PowerShell을 열며, `+` 메뉴에서 CMD도 선택할 수 있습니다. 마지막 탭을 닫으면 셸을 새로 열지 않고 Home으로 돌아갑니다. 전역 **Home**, **Hosts**,
**Transfers**, **Commands**는 터미널을 유지한 채 넓은 창의 오른쪽이나 논리 픽셀 1100 미만
창의 아래 패널에 엽니다. **Settings**는 셸을 가리는 전체 페이지이며 기존 세션은 계속
실행됩니다. 선택한 SSH 탭의 **Files**, **Commands**, **Tunnels**는 같은 Host의 터미널 옆이나
좁은 화면의 아래에 엽니다. 카드·컨트롤·파일 패널은 사용 가능한 너비에 맞춥니다.
**Multi Command**는 별도 이동 탭(`Alt+6`)이며 중앙 셸을 가리고 3×3 세션 그리드를 표시합니다.
열린 셸은 계속 실행되며, 이전·다음 버튼으로 최대 16개 로컬/SSH 탭을 두 페이지에서 볼 수 있습니다. 오른쪽에는
기존 명령 모음집 UI를 재사용합니다. 좁은 화면에서도 3×3 배치를 유지하고 스크롤할 수 있습니다.
직접 입력·저장 명령은 현재 페이지에서 체크한 연결된 Sutty SSH 또는 실행 중인 로컬·외부 세션을 대상으로 하며 정확한 대상·명령을
확인한 뒤 실행합니다. 로컬·외부 입력은 전경 프로그램과 종료 코드를 보장할 수 없어 매 실행마다 기본 해제된 별도 승인을 요구합니다.
Multi Command에 진입하거나 페이지를 바꾸면 결과를 유지하고 모든 대상을 해제합니다. 현재 페이지 선택 버튼으로
이 페이지의 선택 가능한 세션을 모두 체크합니다. SSH exec는 보이는 터미널의 경로·환경변수·sudo 상태를 공유하지 않으며
유한 대기와 취소 뒤에도 확인되지 않은 원격 결과를 명시합니다.

`CONPTY` / `PTY` 크기 옆의 클립보드 아이콘은 활성 터미널에서 지금 보이는 영역을 프롬프트와
입력한 명령까지 일반 텍스트로 복사합니다. 화면 밖 스크롤백은 제외하며, 빈 화면이면 클립보드를
바꾸지 않습니다. 앱·터미널에는 Sutty의 그라데이션 강조를 유지하는 [이름 있는 팔레트 96개](THEMES.md)를 제공합니다.

아래 실행 화면은 Alpha 기능 계약에 계속 포함됩니다. 이 표는 기능 분류이며 화면의
내비게이션 계층을 뜻하지 않습니다.

| 화면 | Alpha 계약 |
| --- | --- |
| Local | ConPTY 기반 탭형 PowerShell·Windows 명령 프롬프트(`cmd.exe`) 세션. 작업 공간 복원 시 선택한 셸 유지 |
| Terminal | 크기 변경, 키보드, 마우스, Unicode/IME, 검색, clipboard를 처리하는 지속형 SSH PTY |
| Commands runner | 입력·출력 블록, 상태, 실행 시간, 취소를 구분하는 구조화 비대화형 명령. 호환성을 위해 기존 저장값 `Repl`은 내부에만 유지 |
| Files | 세션에 연결된 Local ↔ Remote pane과 명시적 충돌 정책을 사용하는 안전한 다중 선택 업로드·다운로드 |
| Multi | 사용자가 명시적으로 선택한 세션에만 보내는 구조화 명령·SFTP 작업. 기본 선택은 0개 |

### 공통 기능 2개

| 기능 | Alpha 계약 |
| --- | --- |
| Saved Hosts | 로컬 프로필, 태그, 그룹, 환경, 즐겨찾기, 경로, 터널, 선택형 암호화 자격증명 참조 |
| Commands | 매개변수 치환을 지원하고 세션 작업 흐름 전반에서 사용하는 로컬 재사용 명령 템플릿 |

소규모 팀 지원은 자격증명 없는 Host·route·tunnel·command 정의를 파일 또는 Git으로 공유하고, 가져온 뒤 각 사용자가 로컬 자격증명을 연결한다는 뜻입니다. 계정, 공유 자격증명, RBAC, 중앙 관리, 실시간 협업은 의미하지 않습니다.

Alpha에 코드가 있다는 사실은 GA 지원을 뜻하지 않습니다. 정상·실패·취소·종료·마이그레이션과 필요한 실서버 경로에 증거가 있어야 지원 완료로 판정합니다.

### 계획 중인 선언형 확장

SSH/SFTP 안정화 이후 MIT 라이선스의 확장 SDK v1에서 선언형 명령 팩과 테마를 지원할 계획입니다(#49). 설치하면 로컬에서 정의를 선택할 수 있습니다. 명령 실행에는 대상 선택, 명령 미리보기와 기존 운영 환경 승인이 필요합니다. 확장은 자격증명, 파일, 소켓, 실행 훅에 접근할 권한이 없습니다.

GitHub 카탈로그(#50)에서 검토된 패키지를 찾아 직접 가져오기·설치·갱신·롤백·비활성화·삭제할 수 있도록 계획합니다. 각 릴리스의 SHA-256을 별도로 게시하며 해시 일치는 무결성만 확인합니다. SDK와 카탈로그 모두 외부 패키지 두 종의 인수 결과가 필요합니다.

### 명시적 미지원

- FTP/FTPS, Telnet, Serial, RDP, VNC, 내장 X Server
- 클라우드 계정·동기화, 호스팅 Vault, 중앙 제어면
- 중앙 사용자 관리·접근 정책·활동 수집·원격 설정 강제
- 터미널 협업, 모바일 클라이언트, Windows 이외 데스크톱 클라이언트
- 내장 IDE, 자율 명령 생성·실행, 유료 플러그인 유통, 실행형 확장

이 항목들은 현재 제품 정의 밖이며 향후 구현 약속이 아닙니다.

### 변경할 수 없는 안전 원칙

1. 알 수 없는 Host Key는 명시적 결정을 요구하고 변경된 Key는 기본 차단합니다.
2. 비밀번호, passphrase, OTP 답변, 개인키 내용, secret parameter를 평문 영구 메타데이터로 저장하지 않습니다.
3. Proxy·Jump·엄격 경로 실패 시 Direct로 조용히 우회하지 않습니다.
4. 취소·연결 종료·재시도·재개·checksum 실패가 기존 목적지 파일을 손상시키지 않아야 합니다.
5. Multi는 대상 0개로 시작하고 선택 Host를 보여주며 운영 태그 대상은 추가 확인합니다.
6. 세션 종료 시 Terminal, SFTP, tunnel, transfer, callback 리소스를 모두 정리합니다.
7. UI control은 실제 Core 동작을 나타내며 미완성 control은 production UI에 두지 않습니다.

### 기능 채택 검사

다음 질문에 모두 예라고 답할 수 있을 때만 로드맵에 추가합니다.

1. Windows 개인·소규모 팀의 안전한 SSH/SFTP 작업을 개선하는가?
2. 계정이나 중앙 제어면 없이 local-first로 유지할 수 있는가?
3. UI보다 먼저 소유권, 상태, 취소, 종료, 오류 보고를 정의할 수 있는가?
4. 비밀정보와 기존 사용자 데이터를 보호할 수 있는가?
5. 정상 경로와 중요한 실패 경로를 테스트할 수 있는가?
