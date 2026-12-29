# Sutty release acceptance / 출시 인수 기준

> **기획 우선순위 / Specification precedence (2026-12-29):** [PRODUCT_SPEC.md](PRODUCT_SPEC.md)가 현재 제품/UX/최소 CI·QA 기획의 단일 기준이다. 이 문서의 과거 단계, 세부 구현/검증 기록은 참고용이며, 최신 동작·지원 범위의 근거로 단독 사용하지 않는다. 현재 적용되는 기술적 안전성 및 실제 검증 결과는 유지한다.


[Launch and TUI acceptance](MIGRATION.md#ssh-launch) tracks #68, #71 and #72 alongside #16 and #23. Repeat against the sealed candidate before claiming compatibility.

This checklist separates implemented code from release evidence. A checked source-level item is not a GA claim until the corresponding live or packaging gate has a dated result.

이 체크리스트는 구현 코드와 출시 증거를 구분합니다. 소스 수준 항목이 완료되어도 해당 실서버·패키징 검증 결과가 날짜와 함께 남기 전에는 GA 완료로 간주하지 않습니다.

Compatibility states and exact matrix boundaries are authoritative in [Supported environments](SUPPORTED_ENVIRONMENTS.md). Every real-environment or package result must use the strict, redacted, immutable bundle in [EVIDENCE_SCHEMA.md](evidence/EVIDENCE_SCHEMA.md), following the dependency order in the [Alpha 4 execution plan](ALPHA4_EXECUTION_PLAN.md) and the protected publication sequence in [Release governance](RELEASE_GOVERNANCE.md).

호환성 상태와 정확한 matrix 경계는 [지원 환경](SUPPORTED_ENVIRONMENTS.md)을 기준으로 합니다. 모든 실환경·패키지 결과는 [증거 스키마](evidence/EVIDENCE_SCHEMA.md)의 엄격하고 redaction한 불변 bundle을 사용하고 [Alpha 4 실행 계획](ALPHA4_EXECUTION_PLAN.md)의 의존성 순서와 [릴리스 거버넌스](RELEASE_GOVERNANCE.md)의 보호된 공개 순서를 따라야 합니다.

## Daily workflow review / 일상 작업 점검

These sixteen scenarios apply to the next candidate based on `90a6e04e6a66`. All are
**Blocked: candidate UI/live/package evidence not yet recorded**. Focused source tests in
[Implementation status](IMPLEMENTATION_STATUS.md) do not promote these results. Record
Pass/Fail/Blocked against the exact candidate bytes, environment, and evidence; retain the
existing authentication, security, scale, and package gates below.

아래 16개 시나리오는 다음 후보의 인수 항목입니다. 현재 모두 **Blocked: 해당 후보의
UI·실서버·패키지 증거 미기록**이며 자동 테스트 성공으로 통과 처리하지 않습니다.
정확한 후보 파일·환경·증거에 연결해 Pass/Fail/Blocked를 기록하고 기존 게이트를 유지합니다.

| ID | Scenario / 재현 | Required outcome / 통과 조건 |
| --- | --- | --- |
| A01 | Saved/new host, Agent, repeated OTP / 저장·새 호스트, Agent·반복 OTP | Correct authentication and actionable failure / 필요한 인증·실패 안내 |
| A02 | Changed key, failed Jump/Proxy / 변경 키·간접 경로 실패 | Block changed key; no Direct fallback / 변경 키 차단·Direct 우회 없음 |
| A03 | SSH A/B, local and external tabs / SSH A/B·로컬·외부 탭 | Exact target, separate capabilities, stale responses ignored / 대상·기능 구분·늦은 응답 무시 |
| A04 | Switch tabs during upload confirmation / 업로드 확인 중 탭 변경 | Only pinned original host/path or cancel / 고정된 원래 대상에만 반영 또는 취소 |
| A05 | Multi zero targets and canceled confirmation / 대상 0개·확인 취소 | No send; retain draft / 미전송·초안 보존 |
| A06 | 10–16 tabs, page changes, new tab during run / 10–16탭·페이지 전환·실행 중 탭 추가 | Both pages reachable by keyboard; selection clears on page change; exact target preview and approved targets remain fixed through the run / 키보드로 두 페이지 이동·전환 시 선택 해제·정확한 대상 확인 및 실행 중 승인 대상 고정 |
| A07 | Local editor, nested SSH, password/OTP prompt / 로컬 편집기·중첩 SSH·인증 대기 | Selection allowed; no terminal input without separate default-off advanced approval; uncertain outcomes explicit / 선택 가능·기본 해제된 고급 승인 없이는 입력 금지·결과 불확실성 표시 |
| A08 | Hung command, disconnect, cancel / 무응답·단절·취소 | Bounded wait, uncertain remote outcome, no replay / 유한 대기·원격 종료 미확인·재실행 없음 |
| A09 | Transfer drop/cancel/app exit/disk full / 전송 단절·취소·종료·디스크 부족 | Preserve destinations; incomplete recovery only / 기존 파일 보존·미완료 항목만 복구 |
| A10 | Same-size/time remote change, save during upload / 같은 크기·시각 변경·업로드 중 재저장 | Detect or fail closed; retain local copy / 검출 또는 검증 불가 중지·로컬 보존 |
| A11 | Edit after reconnect, failed reload / 재연결 후 편집·재열기 실패 | Recheck original server; retain accessible recovery / 원래 서버 재검토·복구본 보존·접근 |
| A12 | Small window, 100/150/200% DPI, IME/TUI/clipboard / 작은 창·배율·입력 | Accessible controls, correct input, honest output-copy limits / 필수 조작·입력 정상·복사 한계 안내 |
| A13 | Import on another PC/account / 다른 PC·계정 가져오기 | Own authentication, no secret sharing or auto-exec / 자신의 인증·비밀 공유 및 자동 실행 없음 |
| A14 | Tunnel conflict, server rejection, close / 터널 충돌·서버 거부·종료 | Clear errors and owned-resource cleanup / 오류 안내·소유 자원 정리 |
| A15 | Install/update/recovery/Reset / 설치·업데이트·복구·초기화 | Matching version/commit and stated data preservation / 버전·커밋 일치·명시된 데이터 보존 |
| A16 | 1 GiB, 1,000 files, ten SSH sessions for 1 h / 대표 규모·장시간 | No crash, cross-target write, or corruption; record memory/responsiveness / 충돌·교차 대상·손상 없음·메모리 및 반응성 기록 |

## Windows pilot handoff / Windows 파일럿 인수

Use the same candidate commit and SHA-256 for both independent Windows 11 24H2+ x64 PCs and operators (#23).
Repeat A01–A15 on each. Record anonymous operator/PC slots, OS and runtime versions, route and result
(Pass, Fail or Blocked) in the reviewed evidence process above. Keep failures. Do not record identifiers,
commands, clipboard text, screen captures or credentials. Reject a candidate mismatch before aggregating results.

| Issue | Test on that candidate | What CI cannot establish |
| --- | --- | --- |
| #13 | Disconnect Direct and Jump, cancel reconnect, change the destination or gateway, then lock, sleep and resume. Verify no unattended connection, replay or tunnel listener. | Real Agent, OTP and session lifecycle |
| #67 | Use Microsoft Korean IME at 100/150/200% in both themes. Compose, cancel, backspace, press Enter/Space, switch focus and tabs. Check candidate placement, mixed-width cursor alignment, paste, resize and search in local PowerShell/CMD and UTF-8 bash/zsh via both routes. | Physical IME behavior, non-UTF-8 hosts and display scaling |
| #68 | Record TERM, terminfo, PTY geometry and versions. Edit, select, search and save in Vim. Check nano, tmux panes/windows, copy mode, detach, reattach, nested htop, mouse on/off, resize and screen restoration. | Keyboard layouts, mouse and sustained interactive latency over SSH |
| #23 | Repeat critical tasks with keyboard, Narrator, high contrast and 200% scaling. Check drag/drop, editor conflict recovery, tunnel restart, team import with independent credentials and reasons for switching tools. | Two operators completing real tasks without misdelivery or data loss |
| #48 | Link both pages, failure-only retry, cancellation and offset checks. Record CPU, memory and response trends over ten sessions for one hour and sixteen for eight hours. Include 100 GiB and 100,000 files as a recursive job. | Sustained load, sleep, process death and actual server storage behavior |
| #16 | Verify production publisher, timestamp, package and descriptor versions, approved HTTPS update, rollback and uninstall data policy. Match hashes, tag, commit and attestation before publication. | Production trust, reputation, deployment and owner approval |
| #60 | Use synthetic content with approved runtimes and accounts only. Check consent rejection, cancellation, charges, attachment boundaries, model access and failed requests. | Actual provider/model availability and billing |

### SSH reconnect decision / SSH 재연결 결정 (#13)

**SIMPLIFY** — Previous per-tab recovery copied password and key passphrase references for the target
and gateway until cancellation, detach or retry completion. A locked or sleeping workstation did not revoke
that approval. Startup now requires approval for every workspace containing SSH tabs even when automatic local restore is enabled. The retry callback and extra secret-bearing draft have been removed. A saved-host reconnect
requires confirmation, reloads the current local profile and optional Vault entry, checks the resolved route,
and opens a fresh session. Trust-once does not carry over. Existing active sessions still need authentication
material for their own SFTP connections. The new shell has no guarantee of the previous working directory,
sudo state or processes. Start forwarding and resume transfers deliberately.

탭이 잠금·절전 뒤에도 인증 정보를 재사용할 수 있어 자동 재접속을 제거했습니다. 저장한 연결은 대상과
경유 경로를 다시 확인하고, 일회성 연결은 비밀값 없는 초안을 검토합니다. 이전 셸의 작업 경로·권한·
프로세스를 복원하지 않습니다. 같은 후보를 쓰는 두 운영자가 위 항목을 각각 확인하고 미검증 항목은
Blocked로 남깁니다. CI의 시험 인증서나 루프백 결과로 실제 사용자 인수를 대신할 수 없습니다.

## P0 transfer gates / P0 전송 게이트

| Gate | Current state | Required release evidence |
| --- | --- | --- |
| Multi SFTP 1→N | Implemented | 16 live targets, isolated progress/result, and failed-target-only retry record |
| Multi SFTP N→1 | Implemented | Same-name files from multiple servers remain isolated in deterministic server folders |
| Recursive directories | Implemented | Empty folders, Unicode paths, deep paths, and 100,000-file live run |
| Retry, resume, checkpoint | Implemented | Transport loss during transfer resumes from a non-zero offset |
| Final verification | Implemented | Safe mode rejects size/SHA-256 mismatches before final promotion; fast mode verifies final size only and must be selected explicitly |
| Queue restoration | Implemented | Kill and restart the app; completed targets remain completed and only incomplete targets are offered |
| Multi default selection | Implemented | Opening Multi selects zero sessions; restored jobs also require explicit session checks |

## P1 connection gates / P1 연결 게이트

Run against each supported server family and record the server version, route, authentication method, and result.

- Windows SSH Agent with a real service and key.
- Repeated keyboard-interactive prompts, including OTP/MFA cancellation and timeout.
- Encrypted and unencrypted PPK v2/v3 fixtures owned by the test environment.
- SSH jump, ProxyCommand, direct, HTTP CONNECT, SOCKS4, and SOCKS5 routes.
- Local, remote, and dynamic forwarding lifecycle, bind failure, and disconnect cleanup.
- Saved-host route and tunnel reload without plaintext credentials in JSON or SQLite.
- OpenSSH config, Windows saved-session registry, and legacy INI import with duplicate suppression and no secret import.

## 16-session loopback check / 16세션 루프백 검사

Build `tests/sutty.LiveServer.SelfTest` in Debug. With AsyncSSH 2.25.0 installed, run
`python tests/live-server/loopback_transfers.py --pages-only`. The full transfer suite includes the same check.
All 8 direct and 8 jump sessions start together. Each page starts with zero selected targets.
The test checks SSH and SFTP readiness before selecting 9 then 7 sessions for command and file round trips.
Failure indices start at zero (even for direct, odd for jump).

Both routes reach one temporary target. AsyncSSH 2.25.0's default `10:30:100` can reject connections before
the SSH identification string when 10 unauthenticated connections are pending. The loopback target sets
`max_startups=32` to allow room for SSH and SFTP for all 16 sessions. The gateway keeps its defaults.

## Credentialed live harness / 자격증명 실서버 테스트

The project `tests/sutty.LiveServer.SelfTest` uses only environment-provided credentials. It fails closed unless an expected SHA-256 host-key fingerprint is supplied or new-host trust is explicitly enabled for an isolated test server.

Modes:

- `direct-password-gate`: the complete `SSH-LIVE-001` Direct+Password gate for one approved test-owned audit lab; it verifies exact ZIP/Core identity, pinned host identity, success/rejection/cancellation/timeout, command, PTY, basic SFTP round trip, reconnect snapshot, server audit counts, and cleanup.
- `connection-info`: connects without exec, PTY, or SFTP file operations and checks negotiated fields, disconnect clearing, and reconnect freshness; the session may still initialize its SFTP subsystem.
- `smoke`: SSH command, PTY UTF-8, tool availability, recursive SFTP, tree enumeration, and checksum.
- `fault`: disconnects transport during upload, reconnects, and requires a non-zero resume offset.
- `scale` uploads the configured large file (default 100 GiB), verifies a 1 GiB round trip by SHA-256, and transfers a directory of 100,000 files as one recursive job. For the smaller gate use `SUTTY_TEST_LARGE_GB=1` and `SUTTY_TEST_FILE_COUNT=1000`.
- `soak` reports process CPU, working set and elapsed command time per cycle. Run the same candidate with `SUTTY_TEST_SESSION_COUNT=10`, `SUTTY_TEST_SOAK_MINUTES=60`, then 16 and 480 respectively. The packaged UI, sleep/wake and independent review require separate evidence. The loopback CI fixture exercises 16 simultaneous sessions against one target server over Direct and Jump, using the production selection policy for both pages.

When evidence output is enabled, select exactly one mode. Successful partial modes remain `Blocked` with `ManualGateCoverageRequired`. Only `direct-password-gate` may emit `SSH-LIVE-001` `Pass`, and only when the pinned Password target, test-owned blackhole and canonical server audit are configured, the exact absolute ZIP hash matches the manifest input, the running Core is byte-identical to the package root entry, and every gate check succeeds. This does not replace the separate exact-package UI startup required by `PKG-001`. In particular, `connection-info` remains a partial `SSH-INFO-001` check and does not replace the server-side no-exec audit, unexpected-fault clearing, or approved indirect-route run below.

증거 출력을 켤 때는 mode를 정확히 하나만 선택합니다. 성공한 부분 mode는 계속 `ManualGateCoverageRequired`인 `Blocked`입니다. `direct-password-gate`만 `SSH-LIVE-001` `Pass`를 만들 수 있으며, 고정된 Password target, test-owned blackhole, canonical server audit, manifest 입력과 일치하는 exact absolute ZIP hash, package root entry와 byte-identical한 실행 Core, 모든 gate check가 필요합니다. 이는 별도 `PKG-001` exact-package UI 시작 검사를 대신하지 않습니다. 특히 `connection-info`는 부분 `SSH-INFO-001` 검사이며 아래 서버 측 no-exec 감사, 예기치 않은 fault 뒤 정보 제거, 승인된 간접 route 실행을 대신하지 않습니다.

Run locally after setting the `SUTTY_TEST_SSH_HOST`, `SUTTY_TEST_SSH_USER`, authentication, and `SUTTY_TEST_HOST_KEY_SHA256` environment variables:

```powershell
$env:SUTTY_TEST_MODES = 'smoke,fault'
dotnet run --project .\tests\sutty.LiveServer.SelfTest\sutty.LiveServer.SelfTest.csproj --configuration Release
```

The same harness is available through the manually dispatched Windows CI workflow. Repository secrets carry credentials; repository variables control session count, soak minutes, transfer GB, file count, and fault payload size. Do not enable `scale` or `soak` on an unapproved server.

## Exact x64 Candidate package gate / Exact x64 Candidate 패키지 게이트

For a standalone x64 candidate, record the exact commit, bundle SHA-256, trusted signature before and after rename, OS and WebView2 versions and [caller comparison](MIGRATION.md#ssh-launch) independently. CI inventory checks and test certificates cannot promote a candidate. The sealed ZIP and signed MSIX gates remain required.

`PKG-001` is a separate manual UI gate; the SSH harness and `sutty.exe --version` do not satisfy it. Download the sealed Candidate artifact, independently verify the x64 ZIP SHA-256, unpack that exact ZIP, start the real UI, navigate once through `Alt+1` to `Alt+7` while listening for any Windows system sound, and close the UI cleanly. Record the actual results only after the observations:

```powershell
.\.github\scripts\Write-PackageEvidence.ps1 `
  -PackagePath C:\approved-candidate\packages\Sutty-v0.1.0-alpha.4-win-x64.zip `
  -ObservedUiPath C:\approved-candidate\unpacked\sutty.exe `
  -Tag v0.1.0-alpha.4 `
  -Commit <candidate-commit> `
  -EvidenceOutputRoot C:\approved-package-evidence-candidates `
  -StartedAtUtc <run-start-rfc3339-utc> `
  -DurationSeconds <elapsed-whole-seconds> `
  -UiStartupResult Pass `
  -AltNavigationSilentResult Pass `
  -AltNavigationShortcutCount 7 `
  -UiShutdownResult Pass
```

The recorder validates package identity and uses the operator-declared unpacked `sutty.exe` to select the observation root. After the UI is closed, every physical file in that root must match the locked ZIP's complete safe inventory by exact relative path, size, and SHA-256, with no extra, missing, mutated, symbolic-link, or reparse-point content. The recorder deliberately does not start or control the UI and does not prove process-launch provenance; it does not serialize local paths or per-file hashes. Inspect its complete unreviewed output, then use `Review-LiveEvidence.ps1` with `-RequiredGateId PKG-001 -RequiredResult Pass -ManualObservationReview Confirmed` and place the fresh reviewed bundle below `docs/evidence/alpha4/package/`. The package and SSH reviewed bundles must name the same exact Candidate commit and x64 ZIP SHA-256; promotion requires both.

`PKG-001`은 별도 수동 UI gate이며 SSH harness와 `sutty.exe --version`은 이를 대신하지 않습니다. 봉인된 Candidate artifact를 내려받아 x64 ZIP SHA-256을 독립 확인하고 exact ZIP을 압축 해제한 뒤 실제 UI를 시작합니다. `Alt+1`부터 `Alt+7`까지 한 번 전환하면서 Windows 시스템음 발생 여부를 듣고 UI를 정상 종료한 뒤 실제 관찰 결과만 기록합니다. 기록기는 운영자가 관찰했다고 선언한 압축 해제 `sutty.exe`의 parent를 관찰 root로 삼고, UI 종료 후 그 physical tree의 모든 파일이 잠근 ZIP의 전체 안전 inventory와 정확한 상대 경로·크기·SHA-256까지 같고 추가·누락·변조·symbolic link·reparse point가 없음을 검증합니다. 다만 UI를 시작하거나 제어하지 않으며 process 실행 provenance를 증명하거나 로컬 경로·파일별 hash를 기록하지도 않습니다. 검토 전 출력 전체를 확인한 다음 `Review-LiveEvidence.ps1 -RequiredGateId PKG-001 -RequiredResult Pass -ManualObservationReview Confirmed`로 새 reviewed bundle을 `docs/evidence/alpha4/package/` 아래에 만들며, package와 SSH bundle은 같은 exact Candidate commit과 x64 ZIP SHA-256을 가져야 합니다. Promotion은 둘 다 요구합니다.

### Pending SSH negotiation-information acceptance / SSH 협상 정보 인수 대기 항목

This slice is not complete live evidence until it is run against an approved SSH server and the result is recorded below. Use an account/server whose SSH exec requests can be inspected when possible:

1. Clear or mark the server-side SSH command audit, then connect in Sutty without opening REPL, Files, or an interactive terminal.
2. Right-click the line above the terminal, open **SSH connection information** and verify server/client identification, KEX, host-key algorithm and SHA-256 fingerprint, both cipher/MAC directions, and compression. Compare the fingerprint with the independently provisioned expected value.
3. Disconnect and confirm the connection-information action is unavailable; reconnect and confirm every displayed value belongs to the new handshake rather than the prior snapshot. Separately interrupt the primary transport and confirm the action is disabled, owned terminal/SFTP/forwarding resources close, and the session reaches `Failed` with the original error retained.
4. Confirm the connection alone issued no exec request, including `uname -a`, `pwd`, or home-directory discovery commands.
5. Repeat for Direct and at least one approved indirect route. Record only the sanitized server family/version, route, authentication category, Windows build/architecture, `SHA256:[redacted]` comparison marker, and redacted result; do not record endpoints, credentials, usernames, actual fingerprints, raw host keys, paths, transcripts, or command output.

승인된 SSH 서버에서 실행하고 아래 결과를 기록하기 전에는 이 Slice를 실환경 완료 증거로 보지 않습니다. 가능하면 SSH exec 요청을 확인할 수 있는 계정·서버를 사용합니다.

1. 서버 측 SSH 명령 감사 기록을 비우거나 시작 지점을 표시한 뒤 REPL·Files·대화형 터미널을 열지 않고 Sutty로 연결합니다.
2. 터미널 위의 정보 줄을 오른쪽 클릭하고 **SSH 연결 정보**를 열어 서버·클라이언트 식별, KEX, 호스트 키 알고리즘과 SHA-256 지문, 양방향 cipher·MAC, 압축을 확인하고 지문을 독립적으로 준비한 예상값과 비교합니다.
3. 연결을 끊으면 연결 정보 동작이 비활성화되는지 확인하고, 다시 연결해 모든 표시값이 이전 snapshot이 아니라 새 handshake에서 왔는지 확인합니다. 별도로 주 transport를 중단해 연결 정보가 비활성화되고 소유한 terminal·SFTP·forwarding resource가 닫히며 원래 오류를 보존한 `Failed` 상태에 도달하는지 확인합니다.
4. 연결만으로 `uname -a`, `pwd`, 홈 디렉터리 탐색을 포함한 exec 요청이 발생하지 않았는지 확인합니다.
5. Direct와 승인된 간접 route 하나 이상에서 반복합니다. 정제한 server family/version, route, 인증 범주, Windows build/architecture, `SHA256:[redacted]` 비교 marker, redaction한 결과만 기록하며 endpoint·자격증명·사용자 이름·실제 지문·raw host key·경로·transcript·command output은 기록하지 않습니다.

## Terminal and desktop manual matrix / 터미널·데스크톱 수동 매트릭스

- vim: insert/normal/visual mode, colors, cursor, mouse, paste, and resize.
- tmux: attach/detach, pane split, status line, mouse, alternate screen, and resize.
- htop: color, function keys, scrolling, mouse, and clean exit.
- Korean IME: composition, candidate selection, backspace, mixed-width text, paste, and remote UTF-8 round trip.
- Sixteen tabs: one-hour activity, close/disconnect cleanup, memory trend, and SFTP isolation.
- Multi: zero default selections, explicit target checks, one failed target, retry only failed, and restored transfer selection safety.

## Signed MSIX, update, and rollback / 서명 MSIX·업데이트·롤백

The manual `Signed MSIX release` workflow requires these GitHub secrets:

- `SUTTY_MSIX_CERT_BASE64`: Base64-encoded production code-signing PFX.
- `SUTTY_MSIX_CERT_PASSWORD`: PFX password.

It patches the package publisher to the certificate subject, builds separate x64 and ARM64 MSIX packages, signs and verifies each package, and emits `Sutty-x64.appinstaller` and `Sutty-arm64.appinstaller`. `package_version` controls the installed package. `appinstaller_version` is deployment metadata and must always increase, including rollback releases. The workflow verifies the descriptor against the signed package manifest and the configured HTTPS file locations, and hashes both files. Publish the matching pair at that location.

Rollback procedure:

1. Select a previously accepted package build and assign its package version to the rollback package.
2. Dispatch a new release with a higher `appinstaller_version` than every prior descriptor.
3. Publish both generated files atomically, test one canary machine, then expand rollout.
4. Keep the failed package and logs quarantined; never replace evidence silently.

The descriptor opts into updates on launch and background checks, and permits a lower package version for controlled rollback. A real release remains blocked until the production certificate, HTTPS hosting, clean install, upgrade, rollback, uninstall, and canary results are recorded.

Schema references: [Create an App Installer file manually](https://learn.microsoft.com/en-us/windows/msix/app-installer/how-to-create-appinstaller-file) and [ForceUpdateFromAnyVersion](https://learn.microsoft.com/en-us/uwp/schemas/appinstallerschema/element-s4-forceupdatefromanyversion).

### Windows x64 installation canary / 설치 점검

On a clean Windows 11 24H2+ test profile, download the previous and candidate signed x64 packages from the approved release location. Obtain their expected SHA-256 values and publisher from the release owner. In Windows PowerShell, run:

```powershell
.\tests\msix\Test-SignedInstall.ps1 -PreviousPackage $previousMsix -CandidatePackage $candidateMsix `
    -PreviousSha256 $previousHash -CandidateSha256 $candidateHash -ExpectedPublisher $publisher -LaunchWindow
```

The script checks package identity and hashes, installs both versions in order, rolls back, checks a marker under the external Sutty data directory, and uninstalls. With `-LaunchWindow` it starts and closes the installed native window at each version. On a disposable Windows profile with the .NET SDK, build the profile probe and add its output directory to that command to check the stored host and credential as well.

```powershell
dotnet build .\tests\sutty.Command.SelfTest -c Release -p:Platform=x64 -o C:\SuttyPilot\probe
# Add to Test-SignedInstall.ps1 arguments:
# -ProfileProbeDirectory C:\SuttyPilot\probe -LaunchWindow
```

The probe creates a synthetic saved host and an encrypted random password under the installed package identity. After upgrade and rollback it reads back the host, decrypts its credential, and compares its digest. With an interactive desktop it also opens Hosts through Windows UI Automation and verifies a visible host action names the saved profile and its endpoint. The hosted runner uses a short-lived test publisher. The team pilot still needs the approved publisher, the actual HTTPS update feed and observations on its Windows PCs.

승인된 두 설치본의 해시와 발행자를 확인하고 깨끗한 Windows 11 시험 계정에서 실행합니다. `-ProfileProbeDirectory`를 지정하면 이전 버전에 시험용 호스트와 임의 자격증명을 저장하고, 업데이트와 롤백 뒤 같은 호스트를 읽고 비밀번호를 복호화해 일치 여부를 확인합니다. `-LaunchWindow`를 함께 쓰면 접근성 API로 설치된 앱의 호스트 목록을 열고 저장한 이름과 접속 대상이 표시되는지 확인합니다. 실제 게시 URL에서의 업데이트, 팀 인증, 한글 IME·Narrator 사용 경험은 팀 PC에서 확인합니다.

## Evidence record / 증거 기록

No accepted live or package evidence bundle is recorded in the current tree. This statement is deliberately not a placeholder `Pass`.

현재 작업 트리에는 인수 완료된 실환경 또는 패키지 증거 bundle이 없습니다. 이 문장은 placeholder `Pass`가 아닙니다.

For every executed gate, retain one canonical unreviewed source directory containing `manifest.yml`, required `summary.json`, and only explicitly listed redacted attachments. `Pass`, `Fail`, and `Blocked` are preserved as run results. The writer always records `redaction_reviewed: false`; after inspecting every file, a human uses `Review-LiveEvidence.ps1` to create a separate write-once reviewed bundle containing `review.json`. Existing committed bundles cannot be edited, deleted, or renamed under the Git-history guard. A support row becomes **Live Validated** only after its reviewed real `Pass` bundle is committed; it becomes **Released** only when `RELEASE-ATTESTATION.json` binds both `PKG-001` and `SSH-LIVE-001` bundles with the identical candidate commit/package SHA-256, acceptance commit, review hashes, and promotion run to a five-asset immutable release.

실행한 각 gate에는 `manifest.yml`, 필수 `summary.json`, 명시적으로 나열한 redacted attachment만 있는 검토 전 source 디렉터리를 보존합니다. `Pass`·`Fail`·`Blocked`는 실행 결과로 보존합니다. Writer는 항상 `redaction_reviewed: false`를 기록하며, 사람이 모든 파일을 확인한 뒤 `Review-LiveEvidence.ps1`로 `review.json`을 포함하는 별도 write-once reviewed bundle을 만듭니다. Commit된 기존 bundle의 수정·삭제·rename은 Git history guard가 거부합니다. 검토 완료한 실제 `Pass` bundle을 commit해야 지원 행을 **Live Validated**로 바꿀 수 있으며, `RELEASE-ATTESTATION.json`이 `PKG-001`과 `SSH-LIVE-001` 두 bundle의 동일 candidate commit/package SHA-256, acceptance commit, review hash, promotion run을 다섯 asset의 immutable release에 연결해야 **Released**로 바꿀 수 있습니다.
