# Sutty 일상 작업 안내

> **기획 우선순위 / Specification precedence (2026-12-29):** [PRODUCT_SPEC.md](PRODUCT_SPEC.md)가 현재 제품/UX/최소 CI·QA 기획의 단일 기준이다. 이 문서의 과거 단계, 세부 구현/검증 기록은 참고용이며, 최신 동작·지원 범위의 근거로 단독 사용하지 않는다. 현재 적용되는 기술적 안전성 및 실제 검증 결과는 유지한다.


개인과 10인 이하 팀이 Windows에서 SSH 접속, 터미널, SFTP 파일 작업과 터널을 하나의 앱으로 처리하는 개발 빌드입니다. 기존 .NET 10 / WinUI 3 / SSH.NET / xterm.js 기반을 확장했습니다. 계정 가입이나 Sutty 서버는 필요하지 않습니다. 이 문서는 현재 개발 작업의 사용법이며, 정식 출시 인증은 아닙니다.

## 중앙 셸과 보조 패널

앱을 새로 시작하면 중앙에 PowerShell이 열립니다. 상단 `+` 또는 `Ctrl+T`에서 **로컬 PowerShell**이나 **로컬 CMD**를 선택해 셸 탭을 추가합니다. 마지막 탭을 닫으면 셸을 새로 열지 않고 Home으로 돌아갑니다. 작업 공간 복원을 켜면 로컬 탭별 PowerShell/CMD 선택을 복원하며, 셸 정보가 없는 예전 항목은 PowerShell로 엽니다.

왼쪽의 Home·Hosts·Transfers·Commands는 터미널을 유지하면서 넓은 창에서는 오른쪽, 창 너비가 논리 픽셀 1100 미만이면 아래에 엽니다. **Settings는 셸을 가리는 전체 페이지**이며 열린 세션은 계속 실행됩니다. SSH 탭의 Files·Commands·Tunnels도 같은 서버의 터미널 옆이나 좁은 화면의 아래에 열립니다. 셸 탭을 바꿔도 선택한 보조 패널은 유지되고 카드·도구 모음·파일 패널은 너비에 맞춰 재배치됩니다. `Alt+8`로 설정을 나와 터미널로 돌아가고 `Alt+9`로 선택한 셸의 Files를 엽니다. PowerShell과 CMD 모두 실제 Windows ConPTY를 사용합니다. 이 배치와 CMD 입력·크기 변경의 수동 GUI 인수 검증은 아직 완료되지 않았습니다.

`CONPTY 235×79` 같은 표시는 터미널의 문자 열·행 크기입니다. 바로 옆 **현재 화면 텍스트 복사** 아이콘은 활성 터미널에서 지금 보이는 영역을 프롬프트와 입력한 명령까지 일반 텍스트로 복사합니다. 화면 밖 스크롤백은 제외하고, 스크롤을 올렸다면 보고 있는 위치를 복사합니다. Vim·tmux 같은 전체 화면 프로그램도 같습니다. 빈 화면이면 안내만 표시하고 클립보드를 바꾸지 않습니다.

Settings → Appearance에서 [96개 앱 테마](THEMES.md)를 고를 수 있습니다. 어두운 테마 64개와 밝은 테마 32개 모두에서 그라데이션 강조가 유지됩니다. Terminal의 **앱 테마에 맞춤**은 같은 테마의 배경·전경·ANSI 색상을 사용하며 터미널 팔레트를 별도로 고를 수도 있습니다.

Settings → Terminal의 **터미널 글꼴**은 Consolas, Cascadia Mono, Cascadia Code, JetBrains Mono, Fira Code, Source Code Pro, D2Coding, IBM Plex Mono 중 이 PC에 설치된 글꼴만 표시합니다. 이전에 고른 다른 글꼴은 직접 바꾸기 전까지 그대로 유지합니다. Sutty는 글꼴을 내려받거나 설치하지 않습니다.

글꼴 크기 등 숫자 설정은 증감 버튼 없이 직접 입력합니다. Settings → About 맨 아래의 **설정 초기화**와 **SQLite 초기화**는 서로 별개이며 ‘초기화’를 선택해야 실행합니다. 기본 선택은 ‘취소’입니다. 설정 초기화는 기본값을 즉시 저장·반영합니다. SQLite 초기화는 저장 호스트·접속 기록·명령·로컬 연결 즐겨찾기와 최근 기록 등 DB 사용자 데이터를 지우며 스키마와 마이그레이션 정보를 보존합니다. 열린 세션, 설정, 키 신뢰, 암호화 금고, 전송 복구 파일은 유지됩니다. 열린 세션에서 나중에 새로 발생한 활동은 다시 기록될 수 있습니다.

**Multi Command**는 왼쪽 메뉴나 `Alt+6`에서 독립적으로 엽니다. 이 화면에서는 중앙 셸을 가리고 **3×3 세션 그리드**를 표시하며, 열린 셸은 계속 실행됩니다. 각 칸에 열린 SSH·PowerShell·CMD 세션 하나를 표시합니다. 탭이 10개 이상이면 이전·다음 버튼으로 두 페이지를 오갈 수 있습니다. 좁은 화면에서도 세 열을 유지하며 스크롤할 수 있습니다.

오른쪽은 기존 **명령 모음집**을 재사용하므로 검색·추가·삭제·`$1`, `$2` 값 입력을 그대로 사용할 수 있습니다. 위쪽에 직접 입력한 명령과 저장 명령 모두 **체크한 세션에만** 실행합니다. Sutty SSH는 구조화된 exec를 사용합니다. 로컬·외부 탭은 매 실행마다 기본 해제된 고급 입력 확인을 별도로 승인해야 합니다. 이 입력은 현재 전경 프로그램에 전송되므로 편집기·인증 대기 화면에서도 명령으로 해석된다고 보장하지 않습니다. 종료 코드를 알 수 없으면 완료·종료 코드 미확인으로 표시합니다. 실행 전 전체 대상 수·정확한 대상과 명령을 확인하며 취소해도 초안을 유지합니다. SSH exec는 현재 터미널의 cd·환경변수·sudo 상태를 공유하지 않습니다. 명령은 시간 제한 없이 끝날 때까지 실행하며, 대기 취소가 원격 작업의 종료를 보장하지는 않습니다. **현재 페이지 선택**은 이 페이지의 실행 중인 로컬·외부 탭과 연결된 Sutty SSH를 모두 체크합니다. 미연결 탭의 수는 페이지별로 표시합니다. 페이지를 바꾸거나 Multi Command에 진입하면 선택을 해제하며, 새로 연 세션은 처음에 선택 해제 상태입니다. 같은 열린 세션의 마지막 결과·진행 상태는 유지합니다. 취소한 저장 명령은 매개변수 입력과 사용 횟수를 유지합니다. 각 칸에서 세션 상태와 마지막 결과를 확인하고 최대 16,384자의 출력 미리보기를 스크롤해 읽을 수 있습니다. 환경·태그와 무관하게 모든 대상이 같은 확인을 한 번 거칩니다(R11, [#372](https://github.com/yongsoocho/sutty/issues/372)). PROD 전용 추가 확인은 Windows에서 제거했으며([#374](https://github.com/yongsoocho/sutty/issues/374)) 이 변경 이전 빌드에는 남아 있습니다.

### 터미널 명령어 자동완성 (Windows 개발 빌드)

CMD에서 `ip`를 직접 입력하면 뒤에 `config`가 흐리게 표시됩니다. 일반 SSH 셸에서는 `df` 뒤에 ` -h`가 표시됩니다. **Ctrl+;** 를 누르면 보이는 부분만 채웁니다. 실행은 **Enter**로 합니다. 추천을 무시하고 Enter를 누르면 직접 입력한 내용만 실행됩니다.

설정 → 터미널에서 **터미널 명령어 자동완성**을 끄거나 수락 단축키를 바꿀 수 있습니다. 기본값은 켬입니다. PowerShell 자체 추천처럼 커서 오른쪽에 글자가 있거나, 남은 칸이 부족하거나, 프롬프트를 인식하지 못하면 추천을 생략합니다. Telnet과 화면 읽기 프로그램 모드에서도 표시하지 않습니다. 이 기능은 공개된 `v1.0.0-pre.1` 이후에 추가됐습니다.

## 접속과 파일 탐색

Transfers나 `Alt+9`의 파일 탐색은 현재 선택한 셸을 따릅니다. SSH에서는 같은 세션의 Local/Remote Files를, PowerShell/CMD에서는 프롬프트가 알린 현재 작업 폴더를 표시합니다. 다른 서버를 대신 선택하지 않으며 외부 탭이나 선택한 셸이 없으면 이 PC의 로컬 홈 폴더를 표시하고 별도 SSH 연결을 안내합니다. 로컬 탐색기의 폴더 이동은 셸의 디렉터리를 바꾸지 않고 **현재 셸 폴더**로 다시 따라갈 수 있습니다. 직접 실행한 SSH/Multipass는 터미널 전용이며 원격 Files·Tunnels를 통합하지 않습니다. 호스트 가져오기 또는 저장 호스트 연결로 통합 도구를 사용하세요.

1. Home 패널에서 빠른 연결을 하거나 Hosts에서 저장 호스트를 엽니다. 저장 호스트를 오른쪽 클릭하고 **연결 정보 편집**을 누르면 Home 양식에서 주소·포트·계정을 고칠 수 있으며, 연결에 성공하면 갱신합니다. 처음 보는 SSH 호스트 키는 지문을 확인합니다.
2. 서버 탭의 Files를 터미널 옆이나 아래에 엽니다. 넓은 Files 화면에서는 왼쪽이 이 PC, 오른쪽이 선택한 서버이며, 좁아지면 두 패널을 위아래로 배치합니다.
3. 각 패널의 경로 입력, 뒤로/앞으로, 상위 폴더, 새로고침으로 이동합니다. 이름·크기·수정일 정렬, 역순, 숨김 항목 표시를 선택할 수 있습니다. 폴더가 먼저 표시됩니다.
4. 원격 즐겨찾기 메뉴에서 현재 경로를 저장하거나 삭제합니다. 즐겨찾기는 저장 호스트별로 구분되며 로컬에만 보관됩니다.
5. 파일·폴더를 선택하고 반대쪽 패널 또는 폴더로 드래그합니다. 업로드·다운로드 버튼과 Windows 탐색기에서 원격 패널로 드롭하는 방법도 사용할 수 있습니다. 드롭은 복사이며 원본을 삭제하지 않습니다.

전송은 대기열·부분 파일·검증·최종 반영 절차를 거칩니다. 같은 이름이 실제로 있을 때만 건너뛰기·덮어쓰기·새 이름을 묻고, **이 전송 작업의 나머지 충돌에도 적용**을 체크한 경우에만 같은 선택을 이어서 씁니다. 폴더는 새 이름을 한 번만 정하고 안의 이름은 그대로 둡니다. 따로 실행한 Sutty는 자기 대기열을 쓰며 같은 전송을 동시에 실행하지 않습니다. 다른 탭으로 이동해도 전송 대상 서버와 경로는 고정됩니다. 보통 전송의 일시정지·재개·재시도는 Transfers에서 처리합니다. 연결되지 않은 서버에는 실행할 수 없는 동작을 활성화하지 않습니다.

로컬 셸이나 프로그램이 끝나면 기본적으로 해당 탭만 자동으로 닫습니다. SSH·Telnet 셸이 끝나거나 연결이 끊긴 탭은 닫지 않고 출력과 재연결 버튼을 남깁니다. 서버의 시간 초과와 로그아웃을 확실히 구별할 수 없으므로 `exit`로 나간 경우도 같습니다. 설정에서 자동 닫기를 끄면 종료된 탭을 유지합니다. 마지막 탭이 닫히면 직접 닫았든 자동으로 닫혔든 Home으로 돌아가며 셸을 다시 실행하지 않습니다. 설정에서 **마지막 세션을 닫으면 Sutty 종료**를 켜면(기본 꺼짐) 마지막 탭이 닫힐 때 Sutty도 종료합니다. 로컬 탭이나 Sutty를 닫으면 그 탭의 셸과 콘솔을 끝냅니다. 셸에서 따로 실행한 프로그램이 계속 실행될지는 Windows와 셸의 기본 동작을 따릅니다. 최초 연결 실패는 진단하도록 남겨두고, 전송·편집 복구가 필요하면 기존 확인창을 유지합니다. 입력한 logout 문자열이 아닌 실제 PTY·프로세스·연결 상태를 사용합니다.

A 서버 터미널에서 `ssh B`를 실행해도 Files는 A에 연결된 상태입니다. B 파일을 보려면 새 연결의 목적지를 B로 입력하고 **고급 연결 옵션 → 연결 경로 → SSH Jump**에서 A를 경유 서버로 지정하세요. 그러면 Terminal과 Files가 모두 B에 연결됩니다. A가 TCP forwarding과 B 접근을 허용하고 B가 SFTP를 제공해야 합니다. 목적지 인증은 이 PC에서 사용할 수 있어야 하며 A에만 있는 키는 자동 재사용하지 않습니다. Files 상단에서 실제 SFTP 대상을 확인할 수 있습니다.

전송 중에도 다른 원격 폴더로 이동할 수 있습니다. `내 PC`의 별 버튼에서 즐겨찾기를 관리합니다. 열 제목을 누르면 정렬하고, 다시 누르면 순서를 뒤집습니다. 폴더 트리, 새 폴더, 편집본과 탐색기 열기는 각 목록의 `⋯` 메뉴에 있습니다. 서버 목록의 `⋯` 메뉴에 있는 **폴더 비교**는 두 패널에 보이는 이름·크기·수정 시각(초)을 비교합니다. 결과를 패널에서 선택한 다음 방향을 확인하고 전송 버튼을 누르세요. 하위 폴더 내용은 비교 대상에서 제외됩니다. 폴더 트리는 한 번에 256개씩 펼치며 100,000개를 넘는 디렉터리는 하위 경로를 직접 입력해야 합니다.

SFTP로 파일을 주고받으면 원본의 수정 시각을 초 단위로 보존합니다. 원격 파일을 덮어쓰거나 외부 편집기로 저장할 때는 기존 Unix 권한·소유자·그룹을 임시 파일에 적용한 뒤 확인합니다. 서버가 속성을 거부하면 기존 파일을 유지하고 전송 오류를 표시합니다.

## tmux 세션 유지와 재접속

연결을 끊은 뒤에도 작업을 이어가려면 SSH로 Linux 호스트에 접속한 뒤 그 안에서 `tmux new -s work`를 실행하세요. 기본 키 설정에서 `Ctrl+B` 다음 `d`로 분리합니다. 원격 tmux 서버가 계속 실행 중이면 같은 호스트와 계정으로 다시 접속해 `tmux attach -t work`로 돌아갈 수 있습니다.

**Windows 로컬 MSYS2에서는 세션 유지를 보장하지 않습니다.** [#145](https://github.com/yongsoocho/sutty/issues/145)의 tmux 3.8a 검사에서 Sutty 로컬 탭이 tmux 서버까지 시작한 경우, 분리 후 클라이언트가 종료되자 같은 소켓에서 서버를 찾을 수 없었습니다. 당시 Sutty는 탭을 닫을 때 로컬 자식 프로세스를 모두 종료했습니다. 지금도 창이 없는 백그라운드 프로세스는 탭과 함께 종료하므로 tmux 서버는 유지되지 않습니다.

로컬 작업이 필요하면 Sutty 밖의 MSYS2 셸에서 `tmux -L work new-session -d -s work`로 서버를 먼저 시작하세요. Sutty에서도 같은 MSYS2 환경과 계정으로 `tmux -L work attach -t work`를 실행합니다. 재접속할 때도 같은 소켓 이름(`-L work`)을 사용하세요. 외부 서버를 사용한 위 검사에서는 재접속 후 두 분할 영역과 편집 내용이 유지됐습니다.

## 한 줄 로컬 연결

**한 줄 연결**은 Home의 새 연결 아래 독립 카드입니다. 저장한 명령은 **Hosts 즐겨찾기**에 나타납니다. 같은 명령을 다시 저장하면 기존 항목을 갱신하며, 예전 명령 즐겨찾기는 한 번만 이전하고 원본 데이터는 보존합니다. 외부 명령 즐겨찾기는 공유 JSON과 작업 공간 자동 복원에서 제외됩니다. 호스트 카드의 빈 별은 즐겨찾기에 추가하고 채운 별은 해제합니다. 최근 호스트 접속 기록은 Hosts에 남아 있습니다.

Home의 **한 줄 연결**은 열기에 성공하면 입력을 비웁니다. 여는 중에 새로 입력한 내용과 실행하지 못한 초안은 유지합니다. **한 줄 연결**에 `ssh worker1` 또는 `multipass connect master`처럼 평소 쓰는 로컬 연결 명령을 입력하고 실행합니다. Sutty는 Windows의 직접 실행 파일을 새 로컬 터미널에 열므로 `ssh worker1`은 현재 PC의 `.ssh/config`, `IdentityFile`, Windows SSH Agent와 `PATH` 설정을 그대로 사용합니다. `multipass connect master`도 설치된 Multipass 실행 파일을 같은 방식으로 엽니다.

명령은 `cmd.exe`나 PowerShell을 거치지 않는 하나의 직접 실행 파일과 인수로만 실행합니다. 셸 연결·리디렉션 문법, 실행 파일 경로, 명령 인터프리터는 허용하지 않습니다. SSH 바로가기에는 대화형 호스트/별칭만 넣을 수 있으며 원격 명령은 넣을 수 없습니다.

검증된 명령은 **★ 저장**으로 즐겨찾기에 저장하고, 즐겨찾기나 최근 기록을 한 번 눌러 다시 엽니다. 오른쪽 클릭 메뉴로 항목을 제거합니다. 즐겨찾기는 호스트 저장 한도 10,000개를 공유하고 최근 명령 기록은 최대 15개입니다. 모두 이 PC의 Sutty 데이터베이스에 저장됩니다. 해석된 실행 파일 경로와 터미널 출력은 저장하지 않고, 비밀번호·토큰·passphrase 형태의 인수는 저장을 거부합니다. 임의의 문자열이 비밀값인지 모두 식별할 수 없으므로 비밀값은 명령에 직접 넣지 마세요. 종료한 명령은 탭 재진입이나 앱 재시작으로 자동 실행되지 않습니다. 이 탭은 로컬 프로그램의 터미널이며 SFTP 파일 패널은 별도 SSH 연결을 사용합니다. 실제 SSH Agent·키 파일·Multipass·UI 상호작용 검증은 아직 완료되지 않았습니다.

## 원격 파일 편집

1. Settings → Connection의 원격 파일 편집기에서 원하는 `.exe`를 선택합니다. 비워 두면 Windows 메모장을 사용합니다. VS Code 등의 인수에는 `{file}`을 포함합니다. 예: `--reuse-window {file}`. 앱은 이 자리에 인용 처리한 로컬 파일 경로를 넣습니다.
2. Files에서 원격 일반 파일의 메뉴 → **외부 편집기로 열기**를 선택합니다. 8 MiB 이하 텍스트 파일을 지원하며, 심볼릭 링크·폴더·바이너리는 일반 다운로드를 사용합니다.
3. 외부 편집기에서 저장합니다. Files의 **편집본** 영역에 로컬 변경 상태가 표시됩니다.
4. **서버에 반영**에서 호스트·환경·원격 경로를 확인합니다. 원격 크기·수정시각·SHA-256 내용이 기준본과 다르면 자동 반영을 중지하고 덮어쓰기, 다른 절대 경로로 저장, 다시 내려받기를 검토합니다. 읽기·검증 실패도 자동 반영을 중지합니다. 다른 이름은 기존 파일을 덮어쓰지 않습니다.
5. **이번 파일만 저장 시 자동 반영**을 켜면 안정된 저장 내용을 감지해 업로드합니다. 원격 충돌·오류·연결 종료 시 자동 반영은 멈춥니다. 서버 명령, 서비스 재시작이나 배포 작업은 실행하지 않습니다.
6. 작업이 끝나면 외부 편집기를 저장·닫은 뒤 **편집 종료**를 선택합니다.

업로드마다 별도 고정 복사본을 만들어 편집기의 다음 저장이 진행 중인 전송을 바꾸지 않게 합니다. 8 MiB 한도 내에서 SFTP로 원격 내용을 읽어 기준본의 SHA-256과 비교하므로 같은 크기·시각의 변경도 검출합니다. 읽기나 검증 실패 시 자동 반영을 중지합니다. 서버 측 잠금은 아니므로 비교 직후 다른 사용자가 수정하는 경쟁까지 방지하지 못합니다.

외부 편집기의 아직 저장하지 않은 내용은 감지할 수 없습니다. 앱·세션 종료는 열린 편집본과 진행 중인 전송을 먼저 알립니다. 실패나 종료 뒤에도 `%LOCALAPPDATA%\sutty\edits`에 원본 편집본과 업로드 사본을 보관합니다. Settings 또는 Files → 편집본의 **보관 폴더**에서 찾을 수 있으며, `RECOVER.txt`에 서버·원격 경로가 기록됩니다. 민감한 파일도 남을 수 있으므로 작업이 끝나면 필요한 사본을 옮기고 보관 폴더를 직접 정리하세요.

앱 재시작 후 편집 세션은 자동 복원하지 않습니다. 서버의 현재 파일을 다시 확인하고 보관한 로컬 변경을 적용하세요. 편집 전송 기록은 일반 큐의 재시도로 실행할 수 없습니다. 이전 원격 상태에 대한 승인을 재사용하지 않기 위한 동작입니다.

## 터미널과 터널

Files의 **터미널에서 열기**는 안전하게 인용한 `cd` 명령을 준비하고 복사합니다. 터미널에 입력하거나 실행하지 않습니다. 사용자는 정상 셸 프롬프트인지 확인한 뒤 직접 붙여넣고 실행합니다. `Alt+9`로 같은 서버의 Files를 열어 경로 칸에 절대 경로를 입력하면 그곳으로 이동합니다. 서버 출력을 자동으로 읽거나 주기적으로 `pwd`를 실행하지 않습니다.

서버 탭을 오른쪽 클릭하고 **포트 포워딩**을 열어 Local·Remote·Dynamic 규칙의 시작·중지·실패 상태를 확인합니다. **추가**는 이번 세션에 중지 상태로 규칙을 만들고 **시작**으로 실행합니다. 기본 수신 주소는 `127.0.0.1`이며 외부 주소는 노출 경고를 확인해야 합니다. 포트 충돌이나 목적지 연결 오류는 해당 터널에 표시되고 정상 SSH 연결은 유지됩니다. 세션 종료 시 수신 포트를 정리합니다. 실행 중 추가한 규칙은 이번 세션에만 적용되며, 계속 사용할 규칙은 저장 호스트의 연결 설정에서 구성합니다.

## 호스트 정리와 공유

저장 호스트 메뉴의 **복제**로 비슷한 서버를 추가할 수 있습니다. 복제는 새 프로필을 만들고 저장된 비밀번호 참조를 복사하지 않습니다. **인증 별칭**은 각 PC에서 연결할 계정·키를 설명하는 이름입니다. 별칭만으로 비밀번호를 공유하거나 자동 연결하지 않습니다.

기존 설정 가져오기는 Settings의 OpenSSH, Windows 저장 세션, INI, SFTP Site Manager XML에서 시작합니다. 적용 전에 추가·변경·중복·오류를 보고 항목별 추가·건너뛰기·복제·갱신을 선택합니다. **새 항목 선택**으로 새 프로필만 한 번에 선택할 수 있습니다. 호환되는 기존 호스트·인증·연결 경로를 갱신할 때만 이 PC의 인증 연결을 유지합니다.

설정 → 연결의 **팀 설정 공유·가져오기 (JSON)** 에서 선택한 호스트·명령의 원문을 검토하고 파일로 저장합니다. 받는 사람은 같은 메뉴에서 JSON을 열고 항목별 변경을 확인합니다. 알 수 없는 필드나 로컬 키 경로가 들어 있는 파일은 적용 전에 전체를 거부합니다. Hosts의 **이름·그룹·태그 편집**에서 운영 환경을 지정해도 기존 연결과 개인 경로는 유지됩니다.

공유 파일에는 비밀번호·OTP·개인키 내용·로컬 키 경로·금고 ID·호스트 키 신뢰·실행 기록을 넣지 않습니다. 호스트명·사용자명·서버 경로와 사용자가 명령에 직접 넣은 토큰은 민감할 수 있으므로 공유 전에 내용을 확인하세요. 외부 ProxyCommand 본문은 내보내지 않으며 해당 프로필의 가져오기는 차단합니다. 각 PC에서 직접 구성해야 합니다. 잘못된 간접 연결을 직접 연결로 바꾸어 적용하지 않습니다.

## 확인 범위

소스의 기능 구현과 자동 검사 결과는 [구현 상태](IMPLEMENTATION_STATUS.md)를 참고하세요. 이 개발 작업에서는 실서버 접속·GUI 드래그·편집기 저장·깨끗한 PC 설치를 완료했다고 주장하지 않습니다. 이전 실서버 점검은 Docker Desktop 엔진이 실행되지 않아 시작할 수 없었습니다. **2026-09-22 Windows 화면 자동 확인은 사용자의 Escape 입력으로 중단**되었으며, 다시 빌드한 화면의 인수 검증과 수동 출력 복사 확인은 미완료입니다. 서명된 설치본과 장시간 터미널·서버 호환성 확인도 남아 있습니다.

10인 기준은 대상 사용자 규모이며 호스트 수나 서버 수를 10개로 제한하는 값이 아닙니다. 현재의 16개 탭, 세션별 열린 편집본 8개, 세션별 터널 32개 한도는 각각 앱의 자원 관리 기준입니다.

## English

### Central shell and supporting panes

When a local shell or program ends, its tab closes automatically by default. An SSH or Telnet tab whose shell ended or whose connection was lost stays open with its output and a reconnect button. A timeout on the server cannot be told from a logout for certain, so this also holds after `exit`. Disable automatic close in Settings to retain the ended tab. Closing a local tab or Sutty ends that tab's shell and console. Whether a program you started from the shell goes on running is up to Windows and the shell. Automatic last-tab closure returns to Home without a replacement shell; initial failures remain visible and pending transfers or edits retain close confirmation. This follows actual PTY/process/connection state, never typed logout text.

A fresh start opens PowerShell in the center. Use `+` or `Ctrl+T` to add **Local PowerShell** or **Local CMD** tabs. Closing the last tab returns to Home without starting a shell. Optional workspace restoration preserves each local tab's shell choice; older entries without a shell value restore PowerShell.

Global Home, Hosts, Transfers, and Commands keep the terminal visible, opening on the right in wide windows and below it under 1100 logical pixels. **Settings fills the workspace and covers the shell**, while existing sessions keep running. An SSH tab's Files, Commands, and Tunnels open beside or, in narrow layouts, below its terminal for the same host. Switching shell tabs preserves the selected supporting pane. Cards, toolbars, and file panes adapt to their available width. `Alt+8` leaves Settings and returns to the terminal; `Alt+9` opens the selected shell's Files. Both PowerShell and CMD use Windows ConPTY. Manual GUI acceptance for this layout and CMD input/resize remains unverified.

The `CONPTY` / `PTY` dimensions show terminal character columns and rows. The adjacent **Copy visible screen text** icon copies what the active terminal shows right now as plain text, including prompts and typed commands. Scrollback outside the view is left out, and a scrolled-back view copies the rows being read. Full-screen programs such as Vim and tmux work the same way. A blank screen only shows a notice and leaves the clipboard unchanged.

Settings → Appearance offers [96 app themes](THEMES.md), 64 dark and 32 light, all retaining gradient accents. The terminal's **Follow application theme** choice follows the named background, foreground, and ANSI palette; an independent terminal palette is also available.

Numeric settings use direct input without spin buttons. Settings → About provides separate **Reset settings** and **Reset SQLite data** actions, each requiring confirmation with Reset. Cancel is selected by default. Settings reset immediately saves and applies defaults. SQLite reset deletes database user data, including saved hosts, history, commands, and launcher favorites/history, while preserving schema and migration metadata. Open sessions and separate settings, trusted keys, vault, and transfer-recovery files remain. Later activity from an open session can create new records.

Open **Multi Command** from the left navigation or `Alt+6`. It covers the central shell with a **3×3 session grid** while open shells keep running. Each occupied cell represents one open SSH, PowerShell, or CMD session. Previous and Next appear when 10 or more tabs are open, with up to nine tabs per page. Narrow windows retain three columns with scrolling.

The right side reuses the existing **command library**, including search, add/delete, and `$1`, `$2` parameter inputs. Both free-form commands entered above it and saved commands run **only on checked sessions**. Sutty SSH uses structured exec. Local/external targets require separate, default-off advanced input approval for every run. Input goes to the foreground program and may reach an editor or authentication prompt; completion without an exit status is labeled unverified. Review the exact command, all visible targets before approval; cancellation preserves the draft. SSH exec does not share the terminal directory, environment, or sudo state. Commands run until they finish, without a time limit; the cancel-wait action keeps unknown remote outcomes explicit. **Select page** checks running local/external and connected Sutty SSH sessions on the current page. The grid counts disconnected tabs on that page. Changing pages or entering Multi Command clears every target. New sessions start unchecked. Last results and running state remain available for the same open sessions. Cancelled saved commands retain parameter inputs and do not increment usage. Each cell shows session state and the last result, with a scrollable output preview of up to 16,384 characters. Every target goes through the same single review regardless of environment or tags (R11, [#372](https://github.com/yongsoocho/sutty/issues/372)). Windows no longer has the production-only confirmation ([#374](https://github.com/yongsoocho/sutty/issues/374)); builds before this change still show it.

Transfers and `Alt+9` follow the selected shell: the same SSH session's Local/Remote Files or the current directory reported by a PowerShell/CMD prompt. External tabs, missing shells, and unknown local paths retain an explicitly labeled local PC browser without choosing another server. Browsing locally does not change the shell directory; **Current shell folder** resumes following it once available. Directly launched SSH/Multipass programs are terminal-only: remote Files/Tunnels are not integrated. The connection button opens Home for a separate integrated SSH connection.

Folders remain browsable during a transfer. The star button of **This PC** manages PC bookmarks. Select a column heading to sort, and select it again to turn the order around. The folder tree, new folder, edits and Explorer are in the `⋯` menu of each list. **Compare folders** in the menu of the server list compares visible names, sizes and modification times to the second. Select a result in the panes and choose the transfer direction. The comparison is shallow. The folder tree expands in groups of 256. Enter a subfolder path directly for directories exceeding 100,000 entries.

SFTP transfers preserve the source file's modification time to the second. When you overwrite a remote file or save an external edit, Sutty verifies the original Unix mode, owner and group on the staged file before replacing the destination. If the server declines the attributes, the transfer reports an error and keeps the existing file.

### Inline command suggestions (Windows development build)

Type `ip` in CMD or `df` at a supported SSH prompt. **Ctrl+;** inserts the dimmed suffix (`config` or ` -h`) once. Press **Enter** to run the command. Pressing Enter without accepting runs only what you typed.

Settings → Terminal lets you turn off **Inline command suggestions** or change the shortcut. Suggestions start enabled. They stay hidden if the shell has its own prediction on the line, the suffix will not fit, the prompt is unrecognized, or the session uses Telnet or screen reader mode. This feature was added after `v1.0.0-pre.1`.

### Keeping and reattaching tmux sessions

To resume work after disconnecting, connect to Linux over SSH and run `tmux new -s work` on the remote host. Detach with the default `Ctrl+B`, then `d`. If the remote tmux server is still running, reconnect to the same host and account and run `tmux attach -t work`.

**Local MSYS2 sessions on Windows may not survive detaching.** In the tmux 3.8a test in [#145](https://github.com/yongsoocho/sutty/issues/145), a server started inside a Sutty local tab was unreachable on the same socket after the client detached and exited. At that time Sutty ended every local child process with its tab. Background processes without a window still end with the tab, so a tmux server does not survive.

For local work, start the server in an MSYS2 shell outside Sutty with `tmux -L work new-session -d -s work`. From the same MSYS2 environment and account in Sutty, run `tmux -L work attach -t work`. Reuse the same socket name (`-L work`) each time. In the external-server test, both panes and the edits survived reattachment.

### One-line local connections

If you run `ssh B` inside server A's terminal, Files remains connected to A. To browse B, create a
new connection with B as the destination and choose **Advanced connection options → Connection
route → SSH Jump**, supplying A as the relay. Terminal and Files then use B. The relay must allow
TCP forwarding and reach B, and B must support SFTP. Supply destination authentication usable from
this PC; a key present only on A is not automatically reused. Files shows its actual SFTP endpoint.

A successful Open clears the submitted one-line input. A newer draft typed while opening and a rejected launch remain intact. On Home, enter a usual local connection command such as `ssh worker1` or `multipass connect master` in **One-line connection**. Sutty opens the direct Windows executable in a new local terminal, so `ssh worker1` continues to use the current PC's `.ssh/config`, `IdentityFile`, Windows SSH Agent, and `PATH`; Multipass uses its installed executable the same way. The launcher sends one executable plus arguments directly, never through `cmd.exe` or PowerShell. Shell chaining/redirection, executable paths, and command interpreters are rejected. SSH shortcuts are interactive host or configuration aliases only; they cannot include a remote command.

Use **★ Save** to keep a validated command, then select a favorite or recent entry to reopen it. Right-click an entry to remove it. Saved commands appear in Hosts favorites under the shared 10,000-profile limit; recent commands are bounded to 15 entries. Both remain local to this PC. Legacy favorites migrate once with original rows retained, and repeated saves update the same command. External favorites are excluded from sharing JSON and automatic workspace restoration. Empty stars add host favorites; filled stars remove them. Recent host connections remain in Hosts. The one-line connection card now sits separately below New connection on Home. Sutty stores neither the resolved executable path nor terminal output, and rejects common credential-shaped arguments from storage. Arbitrary positional secrets cannot all be recognized; keep secrets out of command text. Finished commands are never replayed by switching tabs or restarting the app. These tabs host local programs; SFTP uses a separate SSH connection. Live SSH Agent/key/config, Multipass, and UI-interaction validation remains unverified.

This development build adds folder navigation history, sorting, hidden-file controls, per-host remote bookmarks and copy-only pane-to-pane drag and drop. Remote text editing uses a local executable, explicit upload by default, an optional per-file save-upload switch, immutable upload copies, size/time and bounded remote SHA-256 content conflict checks and the existing verified transfer queue. Files remain recoverable under `%LOCALAPPDATA%\sutty\edits`; close the external editor and remove sensitive copies yourself when finished. Generic queue retry cannot bypass edit review after failure/restart. Edited files are limited to 8 MiB, with eight open copies per session.

Files → Terminal prepares/copies a quoted command without injecting or executing it. `Alt+9` opens the same session's Files, whose path box accepts an absolute path. **Port forwarding** in the tab's right-click menu provides session-local add/start/stop and real listener/error states with loopback defaults and explicit external-bind consent. Host menus provide duplication and authentication aliases; Settings retains host import. The Hosts/History sharing/import button is removed; sharing storage/preview code remains in the source. Each host/history card has an upper-right X with confirmation. Deleting a recent record preserves saved hosts, favorites, and other records. Export omits credentials, local key paths, trust records and history. External ProxyCommand profiles must be configured manually on the receiving PC.

Use the existing Windows Alpha build/publish commands. This is still an Alpha implementation: real-server/editor/drag-and-drop acceptance, the terminal compatibility matrix and production-signed installation remain unverified for these changes. **Windows UI automation on 2026-09-22 was stopped by the user's Escape input**, before acceptance of the rebuilt layout and manual clipboard interaction. The earlier live-server attempt was blocked by the unavailable local Docker engine. No new account service, cloud backend or central administration has been introduced.
