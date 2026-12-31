# Security / 보안

[English](#english) · [한국어](#한국어)

> Sutty is Alpha software, not a GA security product. It has meaningful host-key, encrypted local-vault, transfer-safety, and bounded support-diagnostic controls, but it has not completed an independent security review, production-signed release acceptance, or the specification's full security test matrix.

> Sutty는 Alpha 소프트웨어이며 GA 보안 제품이 아닙니다. 호스트키, 암호화 로컬 보관소, 전송 안전, 제한된 지원 진단 제어가 있지만 독립 보안 검토, 운영 서명 릴리스 인수, 명세의 전체 보안 테스트 매트릭스를 완료하지 않았습니다.

## English

### Supported security status

Only the latest source on the repository's active development branch receives best-effort Alpha fixes. There is no currently supported GA release or long-term security support window. Do not infer security support from the package version in the application manifest.

### Reporting a vulnerability

Do not include credentials, private keys, passphrases, production hostnames, customer data, terminal output, or unredacted logs in a public issue.

1. Prefer [GitHub private vulnerability reporting](https://github.com/yongsoocho/sutty/security/advisories/new) when it is available for this repository.
2. If the private form is unavailable, open a minimal public issue asking the repository owner for a private contact channel. Do not describe the vulnerability until a private channel is established.
3. Include the affected commit/version, Windows build and architecture, reproduction steps, impact, and whether the issue requires a malicious SSH/SFTP server, local file, or same-user process.
4. Use synthetic hosts and credentials. Remove secrets and identifying paths from screenshots and diagnostics.
5. Allow the maintainer time to reproduce and coordinate a fix before public disclosure.

There is no bug bounty or guaranteed response time at the Alpha stage.

### Threat boundary

Sutty is a local-first Windows desktop client. It has no account, cloud synchronization, team service, or telemetry backend. Its process directly handles untrusted network data from SSH/SFTP servers and user-selected local files.

Optional [AI Chat](docs/AI_ASSISTANT.md) immediately sends the question, recent chat text and explicitly attached files and screenshots when you press Enter or click Send. Check files and unredacted captures for secrets first. Cloud API charges may apply. Use Alt+Enter for a new line. A model refresh authenticates without sending the conversation. Revoke exposed keys and review provider retention policies.

In the [Windows chat history implementation](docs/PRODUCT_SPEC.md#9-ai-채팅--ai-chat), submitted questions, replies and sent images are stored locally, including questions that may never receive a reply. Windows protects their contents with [current-user DPAPI](https://learn.microsoft.com/en-us/windows/win32/api/dpapi/nf-dpapi-cryptprotectdata). Unsent drafts stay in memory. API keys default to memory until exit. Each provider and model ID pair has a separate key. Selecting **Save locally** stores a DPAPI-protected key in SQLite and restores it only for the matching model. For a custom server, the key is scoped to the normalized endpoint. HTTP does not protect data in transit.

Treat processes running as your user and copies of the database as sensitive. Local protection cannot guarantee secrecy from software running as you. Deleting conversations keeps saved keys. Switch a key back to **Keep in memory** to remove its saved entry. A full local data reset also removes saved keys. Neither action revokes keys at the provider or erases existing backups. Earlier releases and other platforms may differ.

Current controls are intended to reduce:

- SSH man-in-the-middle risk through endpoint-scoped host-key verification.
- Accidental replacement of an existing file through explicit collision decisions and temporary-file promotion.
- Cross-session SFTP mistakes through session/version checks and serialized access to each SSH.NET SFTP client.
- Accidental Multi execution through zero default targets and one default-cancel review of the exact targets and command before every run, whatever the environment or tags.

Current controls do **not** protect against:

- Malware, debuggers, administrators, or another process already running with the same Windows user authority.
- Theft or modification of an unlocked private-key file referenced by path.
- Secrets present briefly in process memory, Windows controls, SSH.NET objects, page files, or a process dump.
- A user approving the wrong unknown host-key fingerprint.
- A hostile server causing resource pressure, parser bugs, misleading filenames/output, or application-level SSH/SFTP behavior.
- Compromise of the development machine, unsigned build output, NuGet supply chain, or distribution channel.
- Data disclosure when a user shares `%LOCALAPPDATA%\sutty` without review.

Sutty makes no FIPS, security-certification, hardened-deployment, or complete terminal-isolation claim.

### Credential rules

- The enabled Alpha authentication methods are Password, supported OpenSSH/PEM/PKCS#8/PPK private-key files, Windows SSH Agent, and repeated multi-prompt keyboard-interactive challenges. Their complete live compatibility matrix remains unfinished.
- Passwords and private-key passphrases are not written to `settings.json`, `sutty.db`, `known-hosts.json`, or crash messages.
- By default a password or passphrase must be entered again. If **Remember credentials** is explicitly enabled for a Saved Host, the secret is stored in `vault.json` with AES-256-GCM; the random master key in `vault.key` is protected by Windows DPAPI for the current user. SQLite and settings contain only an opaque credential reference.
- A decrypted secret still exists as managed strings during authentication; complete memory zeroing cannot be guaranteed. Same-user malware, debuggers, process dumps, or a compromised Windows account remain outside the vault boundary.
- `settings.json` may contain recent private-key **paths** and tags.
- `sutty.db` may contain host, alias, username, port, authentication method, private-key path, tags, command templates, usage data, history, and pins. These are plaintext operational metadata.
- Sutty reads the selected private-key file in place. It does not copy the key into its database, but protection of that file and its ACL remains the user's responsibility.
- Windows SSH Agent and OTP/multi-prompt keyboard-interactive flows are implemented, but an individual server or Agent combination is not considered supported until its live acceptance slice passes. Authentication failure never falls back to a weaker method silently.
- Do not place passwords, tokens, or private keys in command templates, tags, host display names, or diagnostic text.

### Known-host rules

- Trust identity is canonicalized as `[host]:port`, including the default port and normalized DNS/IP forms.
- Both the SSH client and the optional SFTP client verify host keys.
- An unknown key is rejected during the first handshake. The UI then shows endpoint, algorithm, and SHA-256 fingerprint; a positive choice retries with a new client.
- **Connect once** is limited to one logical connection attempt and is not persisted.
- **Trust and save** atomically writes the public key to `%LOCALAPPDATA%\sutty\known-hosts.json`.
- A changed saved key is blocked. It cannot be silently replaced or bypassed with **Connect once**.
- Corrupt or unreadable known-host storage fails closed.
- Settings provides known-host list, inspect, compare-and-swap removal, and bounded local trust/rotation/removal activity. The changed-key connection flow separately requires deliberate rotation approval with old/new fingerprints, an independent-verification checkbox, a reason, and compare-and-swap replacement. OpenSSH `known_hosts` import/export and per-host strict-trust policy are not implemented.

Verify an unknown fingerprint through an independent channel controlled by the server owner. Do not trust a fingerprint copied from the same possibly compromised connection path.

### Terminal and remote-file data

The current terminal uses package-local xterm.js inside a hardened WebView2 surface. Remote output is still untrusted. The renderer and bridge can contain correctness or denial-of-service defects, and WebView2 is not a terminal isolation boundary. See [ADR 0001](docs/adr/0001-terminal-renderer.md).

Remote names, paths, metadata, symlinks, and file contents are server-controlled. Files supports preview-confirmed recursive deletion without following symbolic links; deletion and overwrite remain destructive. Review the target host and path before approval.

### Logs and diagnostics

- `crash.log` stores only timestamp, exception type, and HRESULT. It does not persist the exception message or stack trace. This deliberately limits crash diagnostics to avoid recording hosts, usernames, paths, commands, or secrets.
- There is no immutable compliance log, transcript system, crash upload, or telemetry upload today. A user-created support bundle contains only the reviewed `manifest.json` and `report.json` contract with bounded correlation-specific structured diagnostics; it excludes session labels, endpoints, usernames, paths, host-key fingerprints, terminal transcripts, commands, command output, secrets, and raw logs.
- The detailed Connection Log is intentionally different from the support bundle: it can contain hostnames, usernames, file paths, host-key fingerprints, and other infrastructure identifiers. Review the visible raw log before copying or sharing it.
- Before sharing a log, search for hosts, IP addresses, usernames, local/remote paths, commands, tokens, key headers, and customer data. Prefer a minimal reproduction over a full data-directory archive.

### Safe use during Alpha

- Build from reviewed source and verify the commit you are testing.
- Use non-production systems and least-privilege accounts where possible.
- Back up remote and local files before testing overwrite, rename, or delete.
- Treat host-key changes as a possible incident; verify out of band instead of deleting the trust file reflexively.
- Keep Windows, .NET, Windows App SDK, and dependencies patched.
- Do not distribute an unsigned Alpha build as an approved production or managed deployment.

---

## 한국어

### 지원 보안 상태

저장소의 활성 개발 branch에 있는 최신 소스만 best-effort Alpha 수정 대상입니다. 현재 지원되는 GA 릴리스나 장기 보안 지원 기간은 없습니다. 앱 manifest의 package version만 보고 보안 지원을 추정하면 안 됩니다.

### 취약점 신고

공개 issue에 자격 증명, 개인키, passphrase, production hostname, 고객 데이터, 터미널 출력, redaction되지 않은 로그를 포함하지 마세요.

1. 이 저장소에서 사용할 수 있다면 [GitHub 비공개 취약점 신고](https://github.com/yongsoocho/sutty/security/advisories/new)를 우선 사용하세요.
2. 비공개 양식을 사용할 수 없다면 저장소 소유자에게 비공개 연락 경로를 요청하는 최소한의 공개 issue만 작성하세요. 비공개 경로가 생기기 전에는 취약점 내용을 설명하지 마세요.
3. 영향받는 commit/version, Windows build와 architecture, 재현 절차, 영향, 악성 SSH/SFTP 서버·로컬 파일·동일 사용자 프로세스가 필요한지 포함하세요.
4. 합성 Host와 자격 증명을 사용하고 screenshot·진단 정보에서 비밀과 식별 가능한 경로를 제거하세요.
5. 공개 전에 유지관리자가 재현하고 수정 공개를 조정할 시간을 주세요.

Alpha 단계에는 bug bounty와 보장된 응답 시간이 없습니다.

### 위협 경계

Sutty는 로컬 우선 Windows 데스크톱 클라이언트입니다. 계정, 클라우드 동기화, 팀 서비스, telemetry backend가 없습니다. 프로세스는 SSH/SFTP 서버의 신뢰하지 않는 네트워크 데이터와 사용자가 선택한 로컬 파일을 직접 처리합니다.

선택형 [AI 채팅](docs/AI_ASSISTANT.md)에서 Enter 또는 전송 버튼을 누르면 질문, 최근 대화 텍스트와 직접 첨부한 파일 및 화면을 즉시 전송합니다. 줄바꿈은 Alt+Enter입니다. 클라우드 API 요금이 발생할 수 있습니다. 파일과 캡처의 비밀 정보는 전송 전에 직접 확인하세요. 모델 목록 조회는 인증만 하고 대화를 보내지 않습니다. 노출된 키는 즉시 폐기하고 공급자의 보관 정책을 확인하세요.

[Windows 대화 기록 구현](docs/PRODUCT_SPEC.md#9-ai-채팅--ai-chat)에서는 전송한 질문·답변·사진을 로컬에 저장하며 답변을 받지 못한 질문도 남을 수 있습니다. 내용은 [현재 사용자 범위 DPAPI](https://learn.microsoft.com/en-us/windows/win32/api/dpapi/nf-dpapi-cryptprotectdata)로 보호합니다. 미전송 초안은 메모리에만 남습니다. 기본적으로 API 키는 앱 종료까지 공급자와 모델 ID별로 메모리에 보관합니다. **로컬 저장소에 저장**을 선택하면 DPAPI로 보호한 키를 SQLite에 저장하고 해당 모델에만 자동으로 채웁니다. 직접 지정한 서버는 정규화한 주소별로 키를 구분합니다. HTTP로 전송하는 내용은 암호화되지 않습니다.

같은 사용자 권한으로 실행되는 프로그램에 키가 노출될 가능성이 있으므로 실행하는 프로그램과 DB 사본을 주의해서 관리하세요. 대화 삭제 후에도 저장한 키는 남습니다. **메모리에 저장**으로 바꾸면 해당 저장 키를 지우며 로컬 데이터 전체 초기화는 모든 저장 키를 지웁니다. 기존 백업과 공급자 측 키는 별도로 관리해야 합니다. 이전 배포판이나 다른 플랫폼에서는 동작이 다를 수 있습니다.

현재 제어는 다음 위험을 줄이기 위한 것입니다.

- endpoint 범위 호스트키 검증을 통한 SSH 중간자 공격 위험
- 명시적 충돌 결정과 임시 파일 승격을 통한 기존 파일의 우발적 교체
- 세션/version 검사와 SSH.NET SFTP client별 직렬 접근을 통한 세션 간 SFTP 오작업
- 기본 대상 0개와, 환경·태그와 무관하게 실행마다 한 번 거치는 대상·명령 확인(기본 취소)을 통한 우발적 Multi 실행

현재 제어는 다음을 **방어하지 못합니다**.

- 같은 Windows 사용자 권한으로 이미 실행 중인 malware·debugger·관리자·다른 프로세스
- 경로로 참조하는 잠금 해제 개인키 파일의 탈취·변조
- 인증 중 process memory·Windows control·SSH.NET object·page file·process dump에 잠시 존재하는 비밀정보
- 사용자가 잘못된 알 수 없는 호스트키 지문을 승인하는 경우
- 악성 서버가 유발하는 리소스 압박, parser bug, 오해를 부르는 파일명·출력, 앱 수준 SSH/SFTP 동작
- 개발 PC, 서명되지 않은 build output, NuGet 공급망, 배포 경로의 침해
- 사용자가 `%LOCALAPPDATA%\sutty`를 검토 없이 공유할 때의 데이터 노출

Sutty는 FIPS, 보안 인증, hardened deployment, 완전한 터미널 격리를 주장하지 않습니다.

### 자격 증명 규칙

- Alpha에서 활성화된 인증 방식은 Password, 지원되는 OpenSSH/PEM/PKCS#8/PPK 개인키, Windows SSH Agent, 반복 다중 prompt keyboard-interactive입니다. 전체 실환경 호환성 매트릭스는 아직 미완성입니다.
- 비밀번호와 개인키 passphrase는 `settings.json`, `sutty.db`, `known-hosts.json`, crash 메시지에 쓰지 않습니다.
- 기본적으로 비밀번호·passphrase는 다시 입력해야 합니다. 저장 호스트에서 **자격 증명 기억**을 명시적으로 켠 경우에만 비밀을 AES-256-GCM으로 `vault.json`에 저장하고, `vault.key`의 임의 master key는 현재 Windows 사용자의 DPAPI로 보호합니다. SQLite와 설정에는 불투명 자격 증명 참조만 둡니다.
- 복호화한 비밀은 인증 중 managed string으로 존재하므로 완전한 memory zeroing을 보장할 수 없습니다. 같은 사용자 권한 malware·debugger·process dump 또는 침해된 Windows 계정은 보관소의 보호 경계 밖입니다.
- `settings.json`에는 최근 개인키 **경로**와 태그가 있을 수 있습니다.
- `sutty.db`에는 host, alias, username, port, 인증 방식, 개인키 경로, 태그, 명령 템플릿, 사용 정보, 히스토리, pin이 있을 수 있습니다. 모두 평문 운영 메타데이터입니다.
- Sutty는 선택한 개인키 파일을 그 위치에서 읽습니다. 키를 DB에 복사하지 않지만 파일과 ACL 보호는 사용자의 책임입니다.
- Windows SSH Agent와 OTP·다중 prompt keyboard-interactive 흐름을 구현했지만 개별 서버·Agent 조합은 해당 실환경 인수 Slice가 통과해야 지원 완료로 봅니다. 인증 실패 시 더 약한 방식으로 조용히 우회하지 않습니다.
- 명령 템플릿, 태그, Host 표시 이름, 진단 텍스트에 비밀번호·token·개인키를 넣지 마세요.

### Known-host 규칙

- 신뢰 identity는 기본 port를 포함하고 DNS/IP를 정규화한 `[host]:port` 형식입니다.
- SSH client와 선택 SFTP client가 모두 호스트키를 검증합니다.
- 알 수 없는 키는 첫 handshake에서 거부합니다. 이후 UI가 endpoint·algorithm·SHA-256 지문을 표시하고 승인 시 새 client로 재시도합니다.
- **이번만 연결**은 한 논리 연결 시도에만 적용하며 저장하지 않습니다.
- **신뢰하고 저장**은 공개키를 `%LOCALAPPDATA%\sutty\known-hosts.json`에 원자적으로 저장합니다.
- 변경된 저장 키는 차단합니다. 조용히 교체하거나 **이번만 연결**로 우회할 수 없습니다.
- 손상되거나 읽을 수 없는 known-host 저장소는 기본 차단합니다.
- 설정에서 Known Host 목록·확인·compare-and-swap 삭제와 제한된 로컬 신뢰·Rotation·삭제 활동 기록을 제공합니다. 변경 Key 연결 흐름은 별도로 이전·새 지문, 독립 경로 확인 checkbox, 사유, compare-and-swap 교체를 포함한 명시적 Rotation 승인을 요구합니다. OpenSSH `known_hosts` 가져오기·내보내기와 Host별 엄격 신뢰 정책은 아직 구현하지 않았습니다.

알 수 없는 지문은 서버 소유자가 통제하는 독립 경로로 확인하세요. 동일하게 침해되었을 수 있는 연결 경로에서 복사한 지문을 신뢰하면 안 됩니다.

### 터미널과 원격 파일 데이터

현재 터미널은 보안 설정한 WebView2 surface 안에서 패키지 내부 xterm.js를 사용합니다. 그래도 원격 출력은 신뢰하지 않는 데이터입니다. Renderer와 bridge에는 정확성·서비스 거부 결함이 있을 수 있으며 WebView2는 터미널 격리 경계가 아닙니다. [ADR 0001](docs/adr/0001-terminal-renderer.md)을 확인하세요.

원격 이름·경로·메타데이터·symlink·파일 내용은 서버가 제어합니다. Files는 symbolic link를 따라가지 않는 미리보기 확인형 재귀 삭제를 지원하며 삭제·덮어쓰기는 여전히 파괴적입니다. 승인 전에 대상 Host와 경로를 확인하세요.

### 로그와 진단

- `crash.log`는 시각, 예외 type, HRESULT만 저장합니다. 예외 원문과 stack trace를 영구 기록하지 않아 host·username·경로·명령·secret이 들어갈 가능성을 의도적으로 제한합니다.
- 현재 불변 규정 준수 로그, transcript 시스템, crash upload, telemetry upload가 없습니다. 사용자가 만드는 Support Bundle은 검토된 `manifest.json`·`report.json` 계약과 해당 Correlation의 제한된 구조화 진단만 포함하며 세션 이름·Endpoint·Username·경로·Host Key 지문·Terminal Transcript·명령·명령 출력·Secret·원시 로그를 제외합니다.
- 상세 Connection Log는 Support Bundle과 의도적으로 다릅니다. Hostname·Username·파일 경로·Host Key 지문 등 인프라 식별 정보가 포함될 수 있으므로 표시된 원시 로그를 복사하거나 공유하기 전에 내용을 확인하세요.
- 로그 공유 전에 host, IP 주소, username, local/remote 경로, 명령, token, key header, 고객 데이터를 검색하세요. 전체 데이터 디렉터리보다 최소 재현 정보를 우선하세요.

### Alpha 안전 사용

- 검토한 소스에서 빌드하고 테스트하는 commit을 확인하세요.
- 가능하면 non-production 시스템과 최소 권한 계정을 사용하세요.
- overwrite·rename·delete 테스트 전에 원격·로컬 파일을 백업하세요.
- 호스트키 변경은 사고 가능성으로 취급하고 trust 파일을 반사적으로 지우는 대신 독립 경로로 확인하세요.
- Windows, .NET, Windows App SDK, 의존성을 최신 보안 patch로 유지하세요.
- 서명되지 않은 Alpha 빌드를 승인된 운영 또는 관리형 배포물로 사용하지 마세요.
