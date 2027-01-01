# Sutty for macOS

> 제품 기획은 [docs/PRODUCT_SPEC.md](../docs/PRODUCT_SPEC.md) (Windows/macOS 공통). 이 문서는 macOS 빌드 및 구현 정보만 다룬다.

Windows용 Sutty를 Swift, SwiftUI, AppKit으로 옮긴 네이티브 앱입니다. v0.7.1을 옮긴 뒤 공통 기획에 따라 Windows의 화면과 동작을 따라가며, 소스의 현재 버전은 Windows v1.0.0-pre.1에 맞춘 시험판 1.0.0-pre.1입니다. SSH, SFTP, 터널, Telnet, 로컬 셸, 분할 화면, 명령, Multi Command, AI 채팅을 같은 화면 구성과 문구로 제공합니다. **배포한 정식 빌드는 [0.8.2](https://github.com/yongsoocho/sutty/releases/tag/macos-v0.8.2)이며 Developer ID 서명과 공증은 없습니다.** 항목별 상태와 확인하지 못한 것은 [기능 비교](FEATURE_PARITY.md)에 있습니다.

Sutty for Windows, ported to a native app in Swift, SwiftUI and AppKit. It started as a port of v0.7.1 and follows the screens and behavior of Windows since; the source is now the test version 1.0.0-pre.1, matching Windows v1.0.0-pre.1. **The published stable build is [0.8.2](https://github.com/yongsoocho/sutty/releases/tag/macos-v0.8.2). It is not signed with a Developer ID or notarized.** The [feature comparison](FEATURE_PARITY.md) lists the state of each feature and what has not been tested.

AI 채팅에서 직접 운영하는 서버를 쓰려면 설정에서 **로컬 · vLLM**을 선택하세요. 기본 주소는 `http://127.0.0.1:8000`입니다. 주소와 모델 ID만 설정에 저장하며, 서버를 바꾸면 이 대화의 기록과 키를 지웁니다. 다른 컴퓨터의 `http` 주소도 쓸 수 있지만 질문과 키가 암호화되지 않으므로 HTTPS나 SSH 터널을 사용하세요. `SUTTY_AI_LOCAL_ONLY=1`에서는 이 Mac의 루프백 주소만 허용합니다. [사용 방법](../docs/AI_ASSISTANT.md)

## 빌드 / Build

Apple Silicon(M1 이상) Mac, macOS 14 이상, Xcode 16.4 이상이 필요합니다. Intel Mac은 지원하지 않습니다. .NET과 Visual Studio는 필요 없습니다.

1. `macOS/Sutty.xcodeproj`를 엽니다.
2. SwiftTerm의 빌드 플러그인을 신뢰할지 물으면 허용합니다. 버전 정보만 만드는 플러그인입니다.
3. Run을 누릅니다.

```sh
cd macOS
xcodebuild build -project Sutty.xcodeproj -scheme Sutty -derivedDataPath build -skipPackagePluginValidation
xcodebuild test  -project Sutty.xcodeproj -scheme Sutty -derivedDataPath build -skipPackagePluginValidation
Scripts/ssh-probe.sh        # SSH 라이브러리 확인. 처음에는 OpenSSL과 libssh2를 빌드한다
Scripts/check-isolation.sh  # Windows 쪽과 서로 참조하지 않는지 확인
```

비밀번호와 OTP 로그인 테스트에는 asyncssh가 있는 Python이 필요합니다. 경로를 `TEST_RUNNER_SUTTY_TEST_PYTHON`에 지정하며, 없으면 그 테스트만 건너뜁니다. CI는 이 값을 지정합니다.

UI 테스트는 화면을 직접 조작하고 클립보드의 텍스트를 바꿉니다. 데이터는 임시 폴더를 씁니다.

시험판 번호는 프로젝트의 `MARKETING_VERSION`(숫자만)과 `SUTTY_PRERELEASE`(예: `pre.1`)로 나눠 적고, 앱은 둘을 이어 표시합니다. 정식판에서는 `SUTTY_PRERELEASE`를 비웁니다.

`SUTTY_DATA=폴더`로 실행하면 평소 데이터와 섞이지 않는 별도의 앱처럼 동작합니다.

## 구조 / Layout

| 경로 | 내용 |
|---|---|
| `Sutty/App` | 시작, 창, 메뉴, 화면 전환, 연결 흐름 |
| `Sutty/Design` | 테마 96종, 색, 버튼·입력칸·확인창 |
| `Sutty/Settings`, `Sutty/Storage` | 설정 파일, SQLite, 키체인 |
| `Sutty/Features/Terminal`, `Workspace` | 셸 프로세스, 터미널 화면, 탭과 분할 |
| `Sutty/Features/Connections`, `SFTP` | SSH, 프록시, 터널, Telnet, 파일과 전송 |
| `Sutty/Features/Hosts`, `Commands`, `Assistant` | 호스트, 명령과 Multi Command, AI 채팅 |
| `Sutty/Features/Launch`, `Settings`, `Support` | 실행 인자와 URL, 설정 화면, 진단 |
| `SuttyTests` | 규칙, 실제 셸, 이 Mac의 OpenSSH 서버, 로컬 Telnet·프록시 서버로 하는 테스트 |
| `SuttyUITests` | 실제 창·키보드·클립보드 테스트 |
| `SSHProbe` | 앱에 넣기 전에 SSH 라이브러리를 확인하는 도구. 앱에 포함되지 않는다 |
| `Scripts` | 라이브러리 빌드, 번들·격리 검사, 측정 |

Windows 앱과는 소스, 의존성, 빌드를 공유하지 않습니다. 이 폴더와 `.github/workflows/macos-*.yml`을 지워도 Windows 쪽에는 아무 변화가 없습니다.

## 기술 선택 / Technology

| 항목 | 선택 | 라이선스 | 판단 |
|---|---|---|---|
| 터미널 | SwiftTerm 1.21.0 | MIT | 유지보수가 활발하고 AppKit 화면, 입력기, 검색을 제공한다. 셸 프로세스 관리는 종료와 입력 순서를 보장하려고 직접 만들었다 |
| SSH·SFTP | libssh2, OpenSSL 3.5 LTS | BSD-3-Clause, Apache-2.0 | 앱에 정적으로 포함한다. 아래 조건을 지켜야 한다 |

**libssh2의 보안 조건.** 최신 릴리스 1.11.1에는 이후 공개된 취약점(예: CVE-2026-55200, CVE-2026-66032)이 있고 이를 모두 고친 릴리스가 없습니다. 그래서 `Scripts/build-libssh2.sh`는 수정이 들어간 upstream 커밋을 고정합니다. 배포할 때마다 보안 공지를 다시 확인해야 합니다. 새 릴리스가 나오면 그 버전으로 바꿉니다.
