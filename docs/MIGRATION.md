# Windows 서버 팀의 전환 기준

> 과거 전환 검토 자료. 현재 공통 제품 기획은 [PRODUCT_SPEC.md](PRODUCT_SPEC.md)를 따른다.

## SFTP workflow comparison / 전환·호환성 검토

The owner selected WinSCP, FileZilla and MobaXterm as workflow comparison references for the future Alt+3 SFTP design ([#272](https://github.com/yongsoocho/sutty/issues/272)). Compare file navigation, transfer queues and SSH-linked workflows; do not copy assets or UI. The scope is a future design discussion only; no implementation approval.

R03 이어받기 전환 참고: [FileZilla 공식 문서](https://filezillapro.com/docs/v3/advanced/change-default-file-exists-behaviour/)에서 사용자가 기존 대상과 충돌 시 Resume을 선택하는 흐름을, [WinSCP 공식 문서](https://winscp.net/eng/docs/resume)에서 SFTP 임시 파일과 최종 이름 승격, 재개 전 동일 원본 버전 요구를 참고했다. Sutty의 공통 확정 정책은 [PRODUCT_SPEC §7](PRODUCT_SPEC.md#7-sftp-및-파일-관리--file-transfers)의 R03이며, 이 비교는 별도 기획 또는 구현 승인으로 해석하지 않는다.


Windows 11 24H2 이상에서 1~20명이 SSH로 서버를 관리하는 경우를 대상으로 합니다. 2026-11-24 기준 공개 Alpha ZIP과 현재 소스의 기능 범위는 다릅니다. 검증할 설치본의 버전과 해시를 먼저 기록합니다.

| 현재 도구 | Sutty에서 수행하는 업무 | 전환 결정에 필요한 확인 |
| --- | --- | --- |
| FileZilla | SFTP 파일 트리, 다중 업로드·다운로드, 중단 후 재개, 충돌 처리, 폴더 비교, 원격 파일 덮어쓰기 시 Unix 권한 보존 | 팀 서버에서 실행 파일을 편집한 뒤 권한을 확인하고, 양방향 전송 후 수정 시각을 비교합니다. FTP/FTPS 전용 접속처는 별도 도구가 필요합니다. [#40](https://github.com/yongsoocho/sutty/issues/40) |
| PuTTY | 저장 호스트, SSH PTY와 포트 포워딩, 개인 키·Agent, 기존 Windows 세션 가져오기 | 팀에서 사용하는 키 또는 Agent로 서버 접속과 포트 포워딩을 확인합니다. 물리 시리얼 콘솔은 지원 범위 밖입니다. |
| SecureCRT | 탭·분할 터미널, 저장 명령, 명시적인 다중 서버 실행, 터널 | 표준 SSH 운영은 파일럿 대상입니다. 세션 전체 녹취나 기존 자동화 스크립트가 필수인 팀은 해당 작업을 별도로 확인합니다. |
| MobaXterm | SSH 터미널·같은 목적지의 SFTP, 1홉 Bastion | X11 그래픽 앱과 RDP/VNC 데스크톱에 의존하는 작업은 별도 클라이언트가 필요합니다. |
| Tabby (구 Terminus) | Windows 로컬 셸, SSH 세션, 파일 전송·터널 | 사용 중인 시리얼 연결이나 전용 플러그인이 있는지 확인합니다. |
| Termius | SSH·SFTP, 1홉 경유, 서버 정의 수동 공유 | 팀에서 다중 홉이나 계정 기반 기기 간 동기화를 사용하는지 확인합니다. |

개인 키·Agent 인증 직후 OTP를 추가로 요구하는 서버의 통합 접속은 일정이 정해지지 않은 장기 선택 사항입니다. 팀 파일럿과 출시의 필수 항목에서 제외했습니다. [#39](https://github.com/yongsoocho/sutty/issues/39)

[설치 점검](RELEASE_ACCEPTANCE.md) · [지원 환경](SUPPORTED_ENVIRONMENTS.md) · [일상 작업](DAILY_WORKFLOW.md)

공식 비교 자료: [FileZilla](https://filezilla-project.org/client_features.php), [PuTTY](https://the.earth.li/~sgtatham/putty/latest/htmldoc/), [SecureCRT](https://www.vandyke.com/products/securecrt/key_features.html), [MobaXterm](https://mobaxterm.mobatek.net/documentation.html), [Tabby](https://github.com/Eugeny/tabby), [Termius](https://termius.com/).

## External SSH and SFTP launch / 외부 앱 전용 실행

For a caller with two fixed EXE fields, copy the standalone Windows EXE to two separate paths. For a multi-file build, copy the whole directory for each role. Place a plain text file next to each copy as shown below. Point the caller at the EXEs. No wrapper or registration is needed.

외부 앱에 SSH와 SFTP 실행 파일 경로만 지정할 수 있다면 단일 EXE를 두 곳에 복사하세요. 여러 파일로 배포된 버전은 폴더 전체를 각각 복사하세요. 각 EXE 옆에 아래 내용의 텍스트 파일을 만들고 외부 앱에 해당 EXE 경로를 지정하세요.

| Executable / 실행 파일 | Role file / 역할 파일 | Contents / 내용 | Example arguments / 인자 예시 |
| --- | --- | --- | --- |
| `C:\Tools\SSH\putty.exe` | `putty.exe.role` | `ssh` | `-ssh demo@server.example -P 2222` |
| `C:\Tools\Files\filezilla.exe` | `filezilla.exe.role` | `sftp` | `"sftp://demo@server.example:2222/받은 파일/"` |

A role file containing `telnet` reads the same arguments as `-telnet` without requiring the switch, for example `console.example 2323`. The `ssh` and `sftp` roles keep rejecting Telnet requests.

Removing the role file restores ordinary launch behavior. Renaming alone has no effect. The SSH role accepts direct interactive targets including `-l`, `-P` and supported `-i` paths. Profiles, command files and forwarding arguments are excluded. The SFTP role takes one `sftp://[user@]host[:port][/path]` argument with optional UTF-8 percent encoding in the path. Defaults are port 22 and directory `/`. Quote spaces. Enter passwords in Sutty. Callers requiring `-pw`, `-pwfile` or credentials embedded as URL passwords are unsupported. Never pass secrets on the command line, which other software may record.

역할 파일을 제거하면 기본 동작으로 돌아갑니다. 파일명 변경만으로는 역할이 바뀌지 않습니다. SSH 전용은 직접 접속과 `-l`, `-P`, 지원되는 `-i` 키 경로를 받으며 저장 프로필, 명령 파일, 포워딩 인자는 받지 않습니다. SFTP 전용은 URL 하나를 받습니다. 기본 포트는 22, 기본 경로는 `/`입니다. 공백이 있으면 전체 URL을 따옴표로 묶거나 경로를 UTF-8 퍼센트 인코딩하세요. 비밀번호는 Sutty 창에서 입력하세요. `-pw`, `-pwfile`, URL 비밀번호가 필수인 호출 방식은 지원하지 않습니다. 다른 프로그램이 인자를 기록할 수 있으므로 명령줄에 비밀값을 넣지 마세요.

## SSH launch

The reference is [PuTTY 0.83, chapter 3](https://the.earth.li/~sgtatham/putty/0.83/htmldoc/Chapter3.html).
Supported here means implemented in Sutty. Comparison against a real caller is still blocked.
This is a Windows GUI application. The version dialog identifies Sutty even under another filename.

| Request | Status | Contract |
|---|---|---|
| `--host`, `--help`, `--version`, `-V` | Supported | Existing saved ID or exact name, help or GUI version. |
| `[-ssh] [user@]host [port] [-l user] [-P port] [-t]` | Supported | One direct interactive SSH target, default port 22. The port is either the second positional argument or `-P`. Both together are rejected. IPv6 may be bracketed. Missing login or password prompts in the window. No implicit saved profile lookup. |
| `-telnet [user@]host [port] [-P port] [-l user]`, `telnet://host[:port][/]` | Supported, unverified on Windows | Telnet is read only when named by `-telnet` or a `telnet://` address. A port number, including 23, never selects it. Default port 23. The port is the second positional argument, `-P` or the address port, exactly once. IPv6 may be bracketed and must be bracketed inside an address. The scheme is case-insensitive. A user name from `user@host` or `-l` is kept as a hint and is never typed or stored. An address with a user name, password, path, query or fragment is rejected, as are `-load`, a leading `@name`, password options and every option of another protocol. A valid target opens one terminal tab marked as Telnet and plaintext. The first connection requires accepting a plaintext warning in the window, which no argument can skip. Declining connects nothing and exits with code 3. Nothing is typed for the user, an ended session is not reconnected, and the tab has no SFTP, tunnels or batch commands. |
| `-2`, `-a`, `-x`, `-C` | Accepted | Requests for behavior Sutty already has: SSH-2 only, no agent forwarding, no X11 forwarding. `-C` is accepted without forcing compression. `-1`, `-A` and `-X` are rejected. After a leading `@name` these options are rejected too, because PuTTY reads them as part of the session name. Use `-load "name" -2`. |
| `-i`, `-agent`, `-noagent` | Supported subset | Local absolute or caller-relative key path supported by the current SSH library, explicit agent authentication or no agent. No automatic fallback. Key and agent together are rejected. PPK variants require independent validation. UNC and drive-relative paths are rejected. |
| `-hostkey SHA256:…` | Supported subset | One unpadded SHA-256 pin constrains target SSH and SFTP in addition to normal trust checks. Relaunch with the pin to reconnect. |
| `-load "Test Server"`, `@Test Server` | Supported subset | A leading `@name` may contain unquoted spaces when no option follows. Unique case-insensitive Sutty SSH profile or read-only PuTTY HKCU session. Reject collisions across both stores, unsupported settings and external command favorites. |
| `-L port:host:port`, `-R port:host:port`, `-D port` | Supported subset | Interactive direct connections only. Up to 16 loopback listeners, DNS or IPv4 destinations. Duplicate listeners rejected. |
| `-m "C:\Scripts\test.txt"` with optional `-T` | Supported subset | Direct SSH exec without PTY or forwarding. Local UTF-8 file up to 64 KiB, absolute or relative to the caller’s working directory. Review the snapshot and type the target host before connecting. Connecting is limited to 60 seconds. The command has no time limit and runs until it ends, the connection is lost or the window is closed. The session disconnects before the GUI shows the exit status and up to 16,384 characters of output. Check remote state after cancellation. |
| `-pw`, `-pwfile`, `-N`, standalone `-T`, `-v`, `-t -m`, other protocol switches, unknown flags and duplicate scalar options | Unsupported | Reject before connection. Never put passwords in process arguments. Verbose mode is unavailable. Use `--version` for version information. |
| HWND embedding, Plink streams/exit codes, unattended execution | Unsupported | No emulation of process identity, UI classes or publisher. GUI lifetime includes user prompts and result dismissal. |
| Single-file x64 candidate | Blocked | CI checks the main resource index, EXE-only startup and unsigned rename on a disposable runner. Signed rename, clean Windows 11 startup and actual caller equivalence still require acceptance. The regular ZIP apphost depends on adjacent files. |
| Approved caller, signed rename and clean VM | Blocked | No approved caller, signed candidate or clean VM evidence yet. |

### Saved session selection / 저장 세션 선택

`--host` selects only Sutty data. `-load` and `@name` also check `HKCU\Software\SimonTatham\PuTTY\Sessions` read-only. Names are percent-decoded once, including UTF-8 and legacy Windows names. No registry password, trust database or command template is imported. The selected registry session is transient. Sutty’s normal trust prompts, host history and diagnostic policy still apply.

Explicit `-P`, `-l`, `-i`, `-agent`, `-noagent` and `-hostkey` take precedence on a registry session regardless of argument order. An explicit key selects key authentication, an explicit agent selects the agent, and disabling the agent leaves an existing key in place. Sutty vault profiles reject overrides. A second target, extra forwarding options or `-m` with a saved session are rejected.

For a registry session without a key or explicit agent override, PuTTY's default `TryAgent=1` tries the OpenSSH-compatible agent after host-key verification. If no identity works, the server may request a password or keyboard-interactive response. Dismissing the prompt cancels the attempt. This does not add a Pageant interface. Explicit `-agent` remains agent-only and `-noagent` skips the agent.

The registry subset requires SSH, an explicit port and proxy method, a valid host, and a local absolute path for any stored key. It accepts Direct and simple unauthenticated SOCKS4/5 and HTTP CONNECT proxies, and up to 16 loopback forwards. A proxy targeting localhost or a loopback address requires explicit `ProxyLocalhost=1` to avoid changing the endpoint. SOCKS4 requires an IPv4 literal and Auto DNS. SOCKS5 and HTTP CONNECT accept Auto or proxy DNS. Unrepresentable settings are rejected before connecting, with no Direct fallback. Command proxies, proxy exclusions, forced local DNS for proxies, agent or X11 forwarding, remote commands and session-specific host-key overrides are rejected. Use a saved Sutty SSH profile for a one-hop Bastion.

### Process lifetime and exit codes / 프로세스 종료 규칙

An explicit SSH launch skips the Quick Connect save offer. The calling process ends with its result when the remote shell ends, the tab is closed or the first connection fails. The tab of an ended shell stays with its output until you close it. Other open tabs and transfer or edit recovery prompts take precedence. Cancelling a close keeps the window open. The command-file result dialog remains until dismissed.

These are Sutty GUI outcomes. They do not reproduce PuTTY or Plink exit codes. In particular, the remote command's numeric status is shown in the result dialog and is not forwarded as the process code.

| Code | Outcome | 의미 |
|---|---|---|
| 0 | Renderer and first PTY opened, then closed, command succeeded, or help/version dismissed | SSH 연결 후 종료, 명령 성공 또는 도움말·버전 확인 |
| 2 | Invalid or unsupported arguments | 실행 인자 오류 |
| 3 | Cancelled before execution or closed during command execution | 실행 전 취소 또는 명령 실행 중 창 닫기 |
| 4 | Connection for a command file timed out | 명령 파일 실행을 위한 연결 시간 초과 |
| 5 | Command file unreadable or invalid | 명령 파일 읽기·형식 오류 |
| 6 | SSH connection, preflight or authentication failure | SSH 사전 검사·연결·인증 실패 |
| 7 | Remote command returned a nonzero status, was signalled or failed during execution | 원격 명령 비정상 종료 또는 실행 실패 |
| 8 | Initial renderer, PTY or shell failure, including a 30-second startup timeout after authentication | 인증 후 30초 내 렌더러 또는 첫 터미널을 열지 못함 |

An open shell followed immediately by logout keeps status 0 even if SFTP is still pending. Closing before startup completes returns 3. Ordinary workspace sessions keep SSH, SFTP and shell restart behavior independent.

외부 SSH 실행에서는 저장 제안이 뜨지 않습니다. 원격 셸이 끝나거나 탭을 닫거나 첫 연결이 실패하면 호출한 프로세스가 결과 코드와 함께 끝납니다. 끝난 셸의 탭은 직접 닫을 때까지 출력과 함께 남으며, 로컬 셸을 대신 열지 않습니다. 다른 탭이나 전송·편집 복구 확인이 남아 있으면 창을 유지합니다. `-m`의 실제 원격 종료 값은 결과 창에 표시하며, 창을 닫으면 호출자에게 위 코드를 반환합니다.

### Direct SSH checks / 직접 접속 검증

| Test | What passing establishes |
|---|---|
| `dotnet run --project tests/sutty.Command.SelfTest` on Windows | Both executable names parse the same DNS/default-port and IP/custom-port targets. A parsed PPK path does not prove PPK authentication. |
| `python3 tests/live-server/direct_openssh.py` on Linux after `dotnet build tests/sutty.LiveServer.SelfTest` | An unprivileged user with OpenSSH server, client and PuTTYgen installed runs a temporary loopback sshd. Sutty Core verifies the host fingerprint, authenticates with unencrypted RSA PEM, RSA PPK v2/v3 and OpenSSH Ed25519 keys, checks a fixed exec reply, and rejects an unregistered key and a mismatched pin. |
| Windows desktop command below, using the x64 single file | Sutty and its byte-identical `putty.exe` copy without a role file connect to AsyncSSH with the same RSA PEM path containing spaces and Hangul. Each must open a PTY shell, and the calling process must exit on logout while the tab stays. A different key must fail. |

실제 Windows에서 Quick Connect와 저장 호스트 재접속은 별도로 확인합니다. 승인된 EC2 또는 일반 Linux 서버에서 지문을 대조하고 사용자·포트, `whoami`, `tty`, 리사이즈, 입력과 로그아웃을 확인하세요. 원본 PuTTY와 비교할 때는 같은 경로와 인자를 유지하세요. 위 자동화만으로 인터넷 연결, 실제 EC2, 원본 PuTTY의 모든 옵션이나 키 형식을 보장하지 않습니다. See [#95](https://github.com/yongsoocho/sutty/issues/95) for the live acceptance checklist.

For a console-only check, build `tests/sutty.LiveServer.SelfTest` in Debug and run `python tests/live-server/loopback_launch.py --headless` with AsyncSSH 2.24.1. This checks the SSH channel outcomes without opening a desktop window.

For a local process test on an interactive Windows desktop with AsyncSSH installed, run `python tests/live-server/loopback_launch.py <path-to-sutty.exe>` using a disposable test profile. It opens two independent sessions, uses a temporary key and matches the ephemeral server fingerprint before selecting trust once. The fixture never executes shell commands. Add `--folder-tree` to check only the remote and local folder trees: opening, reopening, refresh, a load that is still pending when the tree or the session tab changes, a read error and its retry, and a second page of folders. Run `tests/msix/Test-PortableRename.ps1` separately for argument, file and cancellation cases.

### Migration and rollback / 전환과 복원

From the next release the public Windows download is one file, `Sutty-<tag>-single-win-x64.zip`, with `sutty.exe` at its root. The regular folder build stays in CI for comparison and regression checks and is not published. Before uploading, put the ZIP and `SHA256SUMS.txt` in an otherwise empty folder and run `pwsh -File .github/scripts/Assert-PublicReleaseAssets.ps1 -AssetDirectory <folder> -VerifiedExe artifacts/single-win-x64/sutty.exe`. It stops when there is no app ZIP or more than one, when the ZIP is not the x64 single file, or when its `sutty.exe` differs from the EXE that passed the bundle check. The ZIP is unsigned.

다음 릴리스부터 공개 Windows 다운로드는 루트에 `sutty.exe`가 있는 `Sutty-<tag>-single-win-x64.zip` 하나입니다. 일반 폴더 빌드는 CI의 비교와 회귀 검증용으로만 남기고 게시하지 않습니다. 올리기 전에 ZIP과 `SHA256SUMS.txt`만 둔 폴더에서 위 `Assert-PublicReleaseAssets.ps1` 명령을 실행하세요. 앱 ZIP이 없거나 둘 이상일 때, x64 단일 파일 ZIP이 아닐 때, ZIP 안의 `sutty.exe`가 번들 검사를 통과한 EXE와 다를 때 중단합니다. ZIP은 서명되지 않았습니다.

The x64 single file uses the .NET single-file host. Its content is stored compressed and is all extracted on first start, including WinUI, XAML, PRI and terminal assets: about 176 MB in addition to the 77 MB EXE. Run the locked x64 restore from CI, then `pwsh -File .github/scripts/Publish-SingleFile.ps1`. Use a supported Windows 11 24H2+ x64 test VM with WebView2 Runtime and a private, writable per-user extraction directory. No separate launcher or download is used. Run `tests/msix/Test-PortableRename.ps1 -Payload artifacts/single-win-x64 -SingleFile -RequireSignature` on the signed candidate. Keep the original caller directory and its hash-verified backup. In an isolated copy, replace only the original executable, keep the caller settings unchanged and verify the renamed file’s signature and SHA-256. Restore the backed-up original and recheck its hash after testing.

Update shortcuts and automation from the old `sutty.UI.exe` to `sutty.exe`. For a new version, extract the single-file ZIP into a fresh directory and run its `sutty.exe`. If you still use an earlier regular ZIP, keep the whole folder together: its `sutty.exe` depends on the files beside it and does not start when moved out alone. Do not copy that EXE over a single-file install or the reverse. Do not edit MSIX files. For an authorized test, stop the caller, back up its original PuTTY directory and verify the backup hash. Stage a separate complete Sutty directory at the approved path, rename only its apphost to `putty.exe` and verify the hash and signature again. Stop if the caller requires a different publisher or hash. To roll back, close both apps, move the test directory aside and restore the original directory and shortcuts. Preserve `%LOCALAPPDATA%\sutty`.

기존 바로 가기와 자동화는 `sutty.exe`로 변경하세요. 새 버전은 단일 파일 ZIP을 새 폴더에 풀고 그 안의 `sutty.exe`를 실행합니다. 이전 일반 ZIP을 계속 쓴다면 폴더 전체를 함께 두세요. 일반 ZIP의 `sutty.exe`는 옆의 파일이 있어야 하므로 따로 옮기면 시작하지 않습니다. 그 EXE를 단일 파일 설치에 덮어쓰거나 반대로 하지 마세요. 호출 앱의 실행 파일을 바꾸는 시험은 격리한 Windows 환경에서 원본을 백업한 후 단일 파일 EXE로 교체하고 서명과 해시를 확인하세요. 승인된 환경에서 호출 앱을 종료하고 원본 PuTTY 폴더를 별도 백업한 뒤 해시를 확인하세요. 같은 경로에 ZIP 전체를 새로 배치하고 실행 파일만 `putty.exe`로 바꾼 뒤 해시와 서명을 다시 확인하세요. 서명·제품 검사가 실패하면 중단하세요. 복원 시 두 앱을 종료하고 시험 폴더를 분리한 뒤 원본 폴더와 바로 가기를 복원하세요. MSIX 내부 파일과 사용자 데이터는 그대로 둡니다.

직접 호스트 지정은 Direct 연결입니다. Bastion이 필요하면 경로를 설정한 Sutty SSH 프로필을 `-load`로 여세요. PuTTY 세션은 읽기 전용으로 조회하며, 이름이 중복되거나 지원하지 않는 설정이 있으면 연결을 중단합니다. `-m`은 로컬 UTF-8 파일을 검토하고 호스트 이름을 직접 입력한 뒤 전용 세션에서 한 번만 실행합니다. 연결은 60초로 제한하지만 명령 실행에는 시간 제한이 없으며, 창을 닫으면 취소됩니다. 취소 후 원격 상태를 확인하세요. 비밀번호 인자와 무인 실행은 지원하지 않습니다.

### Acceptance / 검증 (#16, #23, #68, #71, #72)

1. Record the commit, ZIP and EXE SHA-256, Authenticode status, OS build and architecture for every run. Run `tests/msix/Test-PortableRename.ps1 -Payload <fresh-extraction> -RequireSignature` on an interactive Windows 11 24H2+ x64 VM. Omit the switch only for unsigned development builds. Check terminal, SFTP, AI and settings separately. Run signed install, upgrade, rollback and uninstall against a disposable profile.
2. Alternate PuTTY and Sutty under the same caller, path, arguments and working directory. Compare process lifetime, foreground focus, keyboard input, close, forced exit, two simultaneous requests, authentication failures, changed keys and failed routes. Verify target, user, port, PTY, output, no command replay and no orphan sessions. Record only redacted observations.
3. For TERM-001 through TERM-006 and A12, repeat via Direct and a one-hop Bastion on Linux OpenSSH with bash and zsh. Capture versions, `tty`, `stty size`, `echo "$TERM"` and `infocmp "$TERM"`. Check Vim modes, search, paste, save and exit, nano smoke, tmux prefix, splits, windows, copy mode, detach/attach and nested tools with mouse on/off. Exercise htop refresh, arrows, F keys, high columns, resize, rapid output and return to the original shell. Record Pass, Fail or Blocked per combination in #23. Local Edge and loopback tests alone do not establish live compatibility.

### Local development observation · 2026-12-14

Windows x64 build 10.0.26300, SDK 10.0.400, unsigned Release publish from `72262672eda85ff93fba15512840c707cee68641`. This is a local development ZIP, outside the sealed release evidence workflow.

- ZIP SHA-256 `8613ADA99366F2E87FBDD7F23225368A1548F87C75BE704C5B1E1B72A1152A98`
- Apphost SHA-256 `16874A38CEF2AB2C34246B01C60C42AF89ECC220ADBDB728FA15C04DB9969073`
- **Pass** on fresh extraction with spaces and Hangul and a different working directory. Version window, clean exit and identical hash before rename, as `putty.exe`, and after restoring `sutty.exe`. Unsupported option returned 2. The renamed process showed the requested user, host and port for `-m`, then exited on cancellation. Product and description were Sutty. The SDK emitted `sutty.dll` for OriginalFilename.
- **Fail** for the regular ZIP apphost alone at this historical commit. Use the separate single-file build for isolated EXE testing. The apphost reported missing `sutty.dll` and exited with code -2147450726.
- **Blocked** for signed upgrade and rollback, clean VM, external caller comparison, remote command completion from the GUI and the Windows-to-Linux OpenSSH TUI matrix. These remain open for #16 and #23.
