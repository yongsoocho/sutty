# Windows 서버 팀의 전환 기준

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

## SSH launch

The reference is [PuTTY 0.83, chapter 3](https://www.puttyssh.org/0.83/htmldoc/Chapter3.html).
Supported here means implemented in Sutty. Comparison against a real caller is still blocked.
This is a Windows GUI application. The version dialog identifies Sutty even under another filename.

| Request | Status | Contract |
|---|---|---|
| `--host`, `--help`, `--version`, `-V` | Supported | Existing saved ID or exact name, help or GUI version. |
| `[-ssh] [user@]host [-l user] [-P port] [-t]` | Supported | One direct interactive SSH target, default port 22. IPv6 may be bracketed. Missing login or password prompts in the window. No implicit saved profile lookup. |
| `-i`, `-agent`, `-noagent` | Supported subset | Absolute key path supported by the current SSH library, explicit agent authentication or no agent. No automatic fallback. Key and agent together are rejected. PPK variants and UNC access require independent validation. |
| `-hostkey SHA256:…` | Supported subset | One unpadded SHA-256 pin constrains target SSH and SFTP in addition to normal trust checks. Relaunch with the pin to reconnect. |
| `-load "Test Server"`, `"@Test Server"` | Supported subset | Standalone unique Sutty SSH profile name, case-insensitive. Saved routing and tunnel checks apply. Duplicate names and external command favorites fail. No registry lookup or writes. |
| `-L port:host:port`, `-R port:host:port`, `-D port` | Supported subset | Interactive direct connections only. Up to 16 loopback listeners, DNS or IPv4 destinations. Duplicate listeners rejected. |
| `-m "C:\Scripts\test.txt"` with optional `-T` | Supported subset | Direct SSH exec without PTY or forwarding. Absolute local UTF-8 file up to 64 KiB. Review the snapshot and type the target host before connecting. Connect and exec share a 60-second cancellation timer. The session disconnects before the GUI shows the exit status and up to 16,384 characters of output. Check remote state after cancellation. |
| `-pw`, `-pwfile`, `-N`, standalone `-T`, `-v`, `-t -m`, protocol switches, unknown flags and duplicate scalar options | Unsupported | Reject before connection. Never put passwords in process arguments. Verbose mode is unavailable. Use `--version` for version information. |
| PuTTY registry profiles, HWND embedding, Plink streams/exit codes, unattended execution | Unsupported | No emulation of process identity, UI classes or publisher. GUI lifetime includes user prompts and result dismissal. |
| EXE-only copy | Failed | The apphost requires sutty.dll and the rest of the deployment. |
| Approved caller, signed rename and clean VM | Blocked | No approved caller, signed candidate or clean VM evidence yet. |

### Migration and rollback / 전환과 복원

Update shortcuts and automation from the old `sutty.UI.exe` to `sutty.exe`. Keep the full ZIP in a fresh directory. Do not edit MSIX files. For an authorized test, stop the caller, back up its original PuTTY directory and verify the backup hash. Stage a separate complete Sutty directory at the approved path, rename only its apphost to `putty.exe` and verify the hash and signature again. Stop if the caller requires a different publisher or hash. To roll back, close both apps, move the test directory aside and restore the original directory and shortcuts. Preserve `%LOCALAPPDATA%\sutty`.

기존 바로 가기와 자동화는 `sutty.exe`로 변경하세요. EXE 하나만 복사하면 시작되지 않습니다. 승인된 환경에서 호출 앱을 종료하고 원본 PuTTY 폴더를 별도 백업한 뒤 해시를 확인하세요. 같은 경로에 ZIP 전체를 새로 배치하고 실행 파일만 `putty.exe`로 바꾼 뒤 해시와 서명을 다시 확인하세요. 서명·제품 검사가 실패하면 중단하세요. 복원 시 두 앱을 종료하고 시험 폴더를 분리한 뒤 원본 폴더와 바로 가기를 복원하세요. MSIX 내부 파일과 사용자 데이터는 그대로 둡니다.

직접 호스트 지정은 Direct 연결입니다. Bastion이 필요하면 경로를 설정한 Sutty SSH 프로필을 `-load`로 여세요. PuTTY 레지스트리는 읽거나 변경하지 않습니다. `-m`은 로컬 UTF-8 파일을 검토하고 호스트 이름을 직접 입력한 뒤 전용 세션에서 한 번만 실행합니다. 취소 후 원격 상태를 확인하세요. 비밀번호 인자와 무인 실행은 지원하지 않습니다.

### Acceptance / 검증 (#16, #23, #68, #71, #72)

1. Record the commit, ZIP and EXE SHA-256, Authenticode status, OS build and architecture for every run. Run `tests/msix/Test-PortableRename.ps1 -Payload <fresh-extraction> -RequireSignature` on an interactive Windows 11 24H2+ x64 VM. Omit the switch only for unsigned development builds. Check terminal, SFTP, AI and settings separately. Run signed install, upgrade, rollback and uninstall against a disposable profile.
2. Alternate PuTTY and Sutty under the same caller, path, arguments and working directory. Compare process lifetime, foreground focus, keyboard input, close, forced exit, two simultaneous requests, authentication failures, changed keys and failed routes. Verify target, user, port, PTY, output, no command replay and no orphan sessions. Record only redacted observations.
3. For TERM-001 through TERM-006 and A12, repeat via Direct and a one-hop Bastion on Linux OpenSSH with bash and zsh. Capture versions, `tty`, `stty size`, `echo "$TERM"` and `infocmp "$TERM"`. Check Vim modes, search, paste, save and exit, nano smoke, tmux prefix, splits, windows, copy mode, detach/attach and nested tools with mouse on/off. Exercise htop refresh, arrows, F keys, high columns, resize, rapid output and return to the original shell. Record Pass, Fail or Blocked per combination in #23. Local Edge and loopback tests alone do not establish live compatibility.

### Local development observation · 2026-12-14

Windows x64 build 10.0.26300, SDK 10.0.400, unsigned Release publish from `72262672eda85ff93fba15512840c707cee68641`. This is a local development ZIP, outside the sealed release evidence workflow.

- ZIP SHA-256 `8613ADA99366F2E87FBDD7F23225368A1548F87C75BE704C5B1E1B72A1152A98`
- Apphost SHA-256 `16874A38CEF2AB2C34246B01C60C42AF89ECC220ADBDB728FA15C04DB9969073`
- **Pass** on fresh extraction with spaces and Hangul and a different working directory. Version window, clean exit and identical hash before rename, as `putty.exe`, and after restoring `sutty.exe`. Unsupported option returned 2. The renamed process showed the requested user, host and port for `-m`, then exited on cancellation. Product and description were Sutty. The SDK emitted `sutty.dll` for OriginalFilename.
- **Fail** for EXE alone. The apphost reported missing `sutty.dll` and exited with code -2147450726.
- **Blocked** for signed upgrade and rollback, clean VM, external caller comparison, remote command completion from the GUI and the Windows-to-Linux OpenSSH TUI matrix. These remain open for #16 and #23.
