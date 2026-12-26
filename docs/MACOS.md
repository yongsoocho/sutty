# macOS 앱 개발 기록 / macOS app development notes

> **개발 중이며 배포하지 않습니다.** 지원 플랫폼은 [Supported environments](SUPPORTED_ENVIRONMENTS.md)를 따릅니다.
>
> **In development and not released.** See [Supported environments](SUPPORTED_ENVIRONMENTS.md) for what Sutty supports today.

이 문서는 이슈 #148의 1단계(기술 검증) 결과와 다음 단계의 설계입니다. 기준은 v0.7.1(`536d9f3`)이며, 시작할 때 `main`과 같은 커밋이었습니다.

## 분리 원칙

macOS 전용 경로는 아래가 전부입니다. 이 경로를 모두 지워도 Windows의 빌드, 테스트, 배포는 달라지지 않습니다.

| 경로 | 내용 |
|---|---|
| `src/sutty.UI.Mac/` | Avalonia 앱, 기존 터미널 화면을 연결하는 스크립트, 패키지 점검 기능 |
| `src/sutty.Platform.Mac/` | Unix PTY, WKWebView |
| `tests/sutty.Mac.SelfTest/` | PTY 자동 테스트 |
| `macos/` | `sutty.mac.slnx`, 패키징, 플랫폼 경계 검사, 번들 검사 |
| `.github/workflows/ci-macos.yml` | macOS CI |
| `docs/MACOS.md` | 이 문서 |

`macos/Assert-PlatformBoundary.ps1`이 다음을 자동으로 확인합니다.

- macOS 전용 경로 밖의 어떤 프로젝트, 솔루션, 스크립트, 워크플로, 소스도 macOS 경로를 언급하지 않는다.
- macOS 프로젝트는 공통 프로젝트와 자기 폴더만 참조한다. Windows 앱 폴더에서는 `Assets/Terminal/`을 데이터(`Content`)로 읽는 것만 허용한다.
- 공통 프로젝트는 어느 쪽 UI도 참조하지 않고 macOS 분기를 두지 않는다.
- 잠금 파일에 다른 플랫폼의 패키지가 없다.
- 저장소 루트의 솔루션은 `sutty.slnx` 하나다. 둘이 되면 루트에서 실행하는 `dotnet build`가 실패하므로 macOS 솔루션은 `macos/`에 둔다.

`macos/Assert-AppBundle.ps1`은 만들어진 `.app`을 열어 Windows 구성 요소, 다른 아키텍처의 코드, 시스템에 없는 라이브러리 의존이 없는지 확인합니다.

## 기존 프로젝트 분석

| 프로젝트 | TargetFramework | macOS에서 그대로 쓰는 부분 | Windows에만 해당하는 부분 |
|---|---|---|---|
| `sutty.Core` | `net10.0` | SSH, SFTP, Telnet, Bastion, host key, AI 클라이언트, `IInteractiveTerminal` | `WindowsConPtyTerminal`, `LocalCredentialVault`(DPAPI), `ProxyCommandBridge`(`cmd.exe`), `LocalTerminalLaunchPlan`과 `ExternalEditorCommand`(`.exe`만 허용) |
| `sutty.Command` | `net10.0` | 호스트, 명령, 가져오기, URI 해석. SQLite는 macOS 네이티브 파일을 제공 | 레지스트리에서 세션 가져오기. 이미 Windows에서만 실행 |
| `sutty.Setting` | `net10.0` | 전부. 설정은 `~/Library/Application Support/sutty` | 없음 |
| `sutty.SshAgent` | `net10.0` | `SSH_AUTH_SOCK` | Pageant. 이미 Windows에서만 실행 |
| `sutty.UI` | `net10.0-windows10.0.26100.0` | `Assets/Terminal/`(xterm.js 화면) | 나머지. WinUI 3, WebView2, MSIX |

공통 프로젝트는 고치지 않아도 macOS에서 컴파일됩니다. Windows 전용 코드는 함께 컴파일되지만 macOS 앱이 호출하지 않습니다.

## 기술 선택

| 항목 | 선택 | 이유 |
|---|---|---|
| UI | Avalonia 12.2 (MIT) | 전체 `Avalonia.Desktop` 대신 `Avalonia.Native`, `Skia`, `HarfBuzz`만 참조해 Windows와 X11 구성 요소가 들어오지 않는다. |
| 터미널 화면 | WKWebView를 Objective-C 런타임으로 직접 호출 | 무료 `Avalonia.Controls.WebView`(MIT)도 검토했다. 페이지 스크립트보다 먼저 실행할 스크립트와 전용 URL 스킴이 필요한데 공개 API에서 찾지 못했고, 직접 호출하면 패키지 1.5 MB도 줄어든다. |
| 로컬 셸 | `posix_spawn`과 `/dev/ptmx` | `forkpty`는 .NET 프로세스에서 자식이 관리 코드를 실행하게 되어 안전하지 않다. 별도 도우미 실행 파일도 필요 없다. |
| 프레임워크 | `net10.0` | macOS 워크로드나 Xcode 프로젝트 없이 어느 OS에서나 컴파일된다. |

유료 구성 요소는 없습니다. Avalonia, SkiaSharp, HarfBuzzSharp, MicroCom, SSH.NET, BouncyCastle은 모두 MIT입니다. Avalonia의 빌드 원격 측정은 CI에서 `AVALONIA_TELEMETRY_OPTOUT=1`로 끕니다. 앱 실행에는 관여하지 않습니다.

### 기존 터미널 화면을 고치지 않고 쓰는 방법

`sutty-terminal.js`는 `window.chrome.webview`로만 앱과 통신합니다. `terminal-bridge.js`가 페이지보다 먼저 실행되어 같은 모양의 객체를 WKWebView 위에 만듭니다. 파일은 `sutty-terminal://local/`에서만 읽고, 그 밖의 이동과 새 창은 거부하며, 저장소는 디스크에 남기지 않습니다.

페이지는 Ctrl+T, Ctrl+F, Ctrl+숫자, Alt+숫자를 Windows 앱 단축키로 씁니다. macOS에서는 이 키를 셸로 보내고 앱 단축키는 Command를 씁니다.
