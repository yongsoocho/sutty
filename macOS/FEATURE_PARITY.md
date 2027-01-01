# Windows v0.7.1 기능 비교

> 제품 기획의 단일 기준: [docs/PRODUCT_SPEC.md](../docs/PRODUCT_SPEC.md). 이 표는 Windows v0.7.1 포팅 및 실제 구현·검증 차이의 기록이며 별도 제품 기획이 아니다. Apple Silicon arm64만 지원한다.

기준은 v0.7.1 태그(`536d9f3`)의 소스, 자체 테스트, 문서입니다. 화면 구성, 문구, 설정 이름, 기본값, 제한값은 그 소스를 보고 옮겼습니다.

| 상태 | 뜻 |
|---|---|
| Implemented | 구현했고 macOS에서 자동 테스트가 통과했다 |
| Drawn | 구현했고 화면을 그려 눈으로 비교했다. 손으로 조작하는 확인은 하지 않았다 |
| Not Tested | 구현했지만 확인하지 못했다 |
| macOS Specific | macOS에 맞춰 Windows와 다르게 만들었다 |
| Windows Only | macOS에 만들지 않는다 |

확인은 macOS 15.8 Apple Silicon에서 Swift 6.1 명령줄 도구와 Xcode 26.3으로 했습니다. **`SuttyUITests`는 Not Tested입니다.** 지원 대상은 M1 이상이며 Intel Mac은 제외합니다.

## Windows v1.0.0-pre.1에 맞춘 것

Windows v0.8.2와 v1.0.0-pre.1(`9c3313c`) 사이에 바뀐 화면과 동작(#391, #408, #410, R27 P01~P03)입니다. 시험용 창에서 1280×800 한국어·어두운 테마와 영어·밝은 테마, 저장 실패는 800×600으로 그려 확인했습니다. 손으로 하는 조작과 실제 서버는 Not Tested입니다.

| Windows v1.0.0-pre.1 | macOS |
|---|---|
| 홈·호스트·명령 패널의 제목과 닫기 버튼을 한 줄에 (P01) | Drawn. macOS Specific: 명령 패널은 제목 아래에 실행 대상을 계속 표시한다 |
| 다중 명령의 칸 최소 190×200, 터미널 헤더와 같은 상태 문구, 0건인 안내 생략 (P02) | Implemented. 1280×800에서 9칸이 모두 보이는지 자동 테스트가 확인한다 |
| 설정 저장 안내 (S14, P03) | Implemented. 시작할 때 설정 파일을 읽지 못하면 원인만 표시한다. 일시적인 저장 실패에는 본문 아래에 원인과 ‘다시 저장’을 표시한다. 파일 접근이 복구되면 다음 저장 때 원본을 다시 읽고 변경한 값만 반영한다 |
| 전송 큐 (S06, R15, #405) | Implemented. 첫 갱신 전에 끝나는 새 작업도 큐를 펼친다. 사용자가 접으면 같은 작업의 진행·완료로 다시 펼치지 않는다. 펼치면 탭의 전송 목록을 숨기고 ‘복원 작업 재개’를 큐 제목 옆에 둔다 |
| 전송 실패 안내에 방향과 파일 이름, 원인은 카드·큐·툴팁에. 받기·올리기 높이 30 | Implemented. 언어를 바꾸면 앱의 실패 안내와 원인도 바뀐다. 새 전송 기록에서 두 언어의 원인이 다를 때만 영어 원인(`error`)과 한국어 원인(`errorKorean`)을 함께 저장한다. 한 언어로만 남은 기존 기록과 서버 원문은 그대로 표시한다 |
| Alt+8·Alt+9로 돌아오면 바로 입력 (#404) | Implemented. ⌥⌘8은 원래 맞았고 ⌥⌘9를 고쳤다. 파일 경로를 편집 중이면 그 칸에 머문다 |
| Telnet 로그인 안내와 주소 칸 예시, 초기화 / 취소 버튼, 한국어 화면의 영어 라벨 정리 | Drawn |
| AI 모델 버튼과 상태 안내 (S08) | Drawn. 선택지가 하나인 추론 강도는 생략한다. 모델 조회 안내와 API 키 입력 오류를 포함한 상태 문구는 언어 변경 후에도 현재 언어로 표시한다 |
| 정보 화면의 제작자 및 라이선스 카드. 앱에 든 원문을 열고, 없으면 웹 사본 (#391) | Drawn. 원문이 앱에 들어 있는지는 자동 테스트가 확인한다. 링크를 누르는 동작은 Not Tested |
| SSH 연결 정보 창의 앱 테마 색 (W3) | Not Tested |
| 태그 보존(#403), 새 탭 메뉴 위치(#406), 입력칸 세로 가운데(W5), 고급 옵션 라벨, 접는 칸의 폭 | 해당 없음. macOS에는 같은 결함이 없었다 |
| 터미널 자동완성의 내장 사전과 접두어 검색(R17, #397) | 넣지 않았다. Windows에서도 아직 화면에 나오지 않으며, macOS는 Windows 구현과 실기 확인 뒤에 옮긴다 |

## Windows v0.8.1에 맞춘 것

v0.7.1을 옮긴 뒤의 공통 기획(R07, R13, R15, R24~R27)과 Windows v0.8.1(`27569e9`)의 화면을 따라 맞춘 항목입니다. 화면 기준은 [Windows 기준과 macOS 작업 지침](../docs/ui/figma.md)과 화면별 명세입니다. 여기의 상태는 이 절의 항목에만 해당하고, 아래 표들은 v0.7.1 기준 그대로입니다.

| Windows v0.8.1 | macOS |
|---|---|
| 직접 운영 서버의 모델 조회·대화, 선택적 인증과 주소별 키·대화 분리 (#254, R07) | Swift 요청·응답 모의 테스트 통과. macOS 화면과 실제 서버는 Not Tested |
| AI 답변의 제목·목록·굵은 글씨·인라인 코드·표·인용·구분선 표시, 코드 블록별 복사, 첨부 이름 분리, 보낼 내용이 없으면 전송 끔 (R24) | Swift 서식 테스트 통과. macOS 화면은 Not Tested. macOS Specific: 글자 선택은 문단 단위다 |
| 화면 복사·선택 복사·붙여넣기 한도 초과 안내를 같은 그라데이션 말풍선으로 (R25) | Not Tested. macOS Specific: 말풍선은 창 위에 뜨는 별도 창이고 페이드만 한다 |
| Hosts 블록형·목록형 보기 전환과 선택 저장, Home 인증 버튼 폭 (R26) | Not Tested |
| 전송과 세션 Files의 A안 배치, 받기·올리기와 받을 위치, 접히는 전송 큐, 서버가 위인 위아래 배치 (R15, R27 D1·D4) | Not Tested |
| 저장한 크기가 없으면 1920 × 1080으로 열고 화면 안에 맞춤, 넓은 창의 패널 기본 폭 420 (R27 D2·D5) | Not Tested. macOS Specific: 창의 위치와 크기는 macOS가 기억한 것이 있으면 그것이 먼저다 |
| 설정을 열어도 탭 줄 유지, SSH 헤더의 순서(상태 → 기록 중 → PTY → 인코딩 → 재연결 → 복사), 레일·헤더 아이콘 (R13, R27) | Not Tested |
| 다중 명령은 같은 계정·호스트·포트·경로의 SSH 탭에 한 번만 실행 | Not Tested |
| 저장 호스트를 지운 뒤의 직접 접속 기록, 설정의 스크롤백·인코딩 배치, 터널 카드의 글자와 포커스 | 해당 없음. macOS에는 같은 결함이 없었다 |

## 창과 화면

| Windows v0.7.1 | macOS |
|---|---|
| 왼쪽 레일, 탭 줄, 정보 줄, 가운데 터미널, 오른쪽 패널(좁은 창에서는 아래) | Drawn |
| 홈, 호스트, 전송, 명령, AI, Multi Command, 설정 화면 | Drawn |
| 세션의 터미널·파일·명령·터널 | Drawn. macOS Specific: 세션 오른쪽 위의 전환 버튼과 "Files에서 경로 열기…"는 없다(#259). ⌥⌘8, ⌥⌘9, 명령 화면과 이동 메뉴의 포트 포워딩으로 연다. SSH 탭의 정보 줄은 로컬 탭과 같은 한 줄이며, SSH 연결 정보와 작업 기록은 그 줄을 오른쪽 클릭해 연다(#271) |
| 앱·터미널 테마 96종, 앱 테마에 맞추기, 대비 보정 | Implemented. 256색과 TrueColor는 보정하지 않는다 |
| 한국어·영어를 앱 안에서 전환 | Drawn. Windows와 같은 문구다 |
| 확인창 | Drawn. 창 안에서 테마에 맞춰 표시한다. 입력칸과 체크박스가 모두 나오는지는 자동 테스트가 통과했다 |
| 창 크기, 패널 너비 저장 | Not Tested. 정하지 않은 크기는 설정에 0으로 남고 `자동`으로 표시한다 |
| 창 하나, 다시 실행하면 기존 창에 새 탭 | Implemented |
| 작업공간 복원(최대 16개 탭, SSH는 먼저 확인) | Implemented |
| 메뉴 막대, 신호등 버튼, Dock | macOS Specific. 창을 닫으면 앱을 끝낸다 |

## 터미널

| Windows v0.7.1 | macOS |
|---|---|
| 로컬 PowerShell, CMD | macOS Specific. 계정의 로그인 셸과 bash |
| 탭 최대 16개, 분할 최대 4열 × 2행, 이동, 접기, 합치기 | Implemented. 탭을 마우스로 끄는 동작은 Not Tested |
| ANSI 16·256·TrueColor, 대체 화면, 크기 변경 전달 | Implemented |
| Vim, nano, less, top, tmux, htop | Implemented. 열고 나와서 셸로 돌아온다. tmux와 htop은 설치된 경우에만 검사한다 |
| 한글 출력, 붙여넣기 | Implemented |
| 한글 입력기 조합, 조합 중 영역 이동과 다른 키, 한글 자판의 Ctrl·Option 조합 | 조합 신호와 한글 자판의 키 값을 넣은 테스트는 통과했다. 실제 두벌식 입력은 Not Tested |
| 스크롤백, 글꼴, 커서, Ctrl+H, Home/End 코드 설정 | Implemented |
| 원격 세션별 문자 인코딩(R16): UTF-8, EUC-KR, CP949, ISO-8859-1 | Implemented(설정의 기본값, 탭별 메뉴, 받는 글자와 보내는 글자의 변환). `read`처럼 서버가 줄을 편집하는 곳의 Backspace는 SSH 탭이 연결될 때의 인코딩을 따른다. 재연결한 탭은 이전 탭의 인코딩을 이어받는다. 명령 패널과 Multi Command의 SSH exec는 대상 탭의 인코딩으로 명령을 보내고 결과를 읽으며, 쓸 수 없는 문자가 있으면 그 대상에는 보내지 않는다. 실제 EUC-KR 서버와 화면은 Not Tested |
| 놓으면 복사, 더블클릭 단어, 세 번 클릭 줄 | Not Tested |
| Alt+드래그 사각형 선택 | Implemented. ⌥+드래그 |
| 우클릭 붙여넣기 | Not Tested |
| 긴 붙여넣기 확인과 기준 설정, 4,194,304자 한도 | Implemented |
| 화면의 텍스트 복사(숨긴 글자는 공백) | Implemented |
| 프로그램의 클립보드 접근(OSC 52) 차단 | Implemented |
| 출력 검색 | Not Tested. SwiftTerm 검색 막대를 쓴다 |
| 출력이 너무 많으면 버리고 안내 | macOS Specific. 버리지 않고 읽는 속도를 늦춘다 |
| 화면 낭독 모드 | Not Tested |
| 셸이 끝나면 탭 자동 닫기, 끄기 | Implemented. 로컬 셸과 프로그램에만 적용한다 |
| 마지막 탭을 닫으면 새 셸 없이 Home, 설정을 켜면 Sutty 종료 | Implemented. 종료 여부 판단과 설정 저장은 자동 테스트가 통과했다. 직접 닫는 조작은 Not Tested |
| 확인창에 답한 뒤 터미널로 입력 복귀 | Implemented. 자동 테스트가 통과했다 |
| 닫을 때 프로세스 트리 종료(Job Object) | macOS Specific. 셸과 작업에 종료를 알리고 1초 뒤 강제로 끝낸다. tmux 서버와 nohup 프로세스는 남는다 |

## 키보드

Command만 앱 단축키로 씁니다. Control 조합은 모두 셸로 가므로 Ctrl+C는 항상 SIGINT입니다.

| Windows | macOS |
|---|---|
| Ctrl+Insert / Shift+Insert | ⌘C / ⌘V |
| Ctrl+F, Ctrl+Shift+F | ⌘F |
| Ctrl+T 새 탭 메뉴 | ⌘T |
| Ctrl+1~9 탭 전환 | ⌘1~9 |
| Alt+1~9 화면 이동 | ⌥⌘1~9 |
| Ctrl+, 설정 | ⌘, |
| Alt+₩, Alt+Shift+₩, Ctrl+Shift+₩ 분할·합치기 | ⌘D, ⇧⌘D, ⇧⌘J. 설정에서 바꾸거나 끌 수 있다 |
| Ctrl+Alt+방향키 영역 이동 | ⌥⌘방향키 |
| Alt+Enter AI 줄바꿈 | ⌥Return |
| Page Up/Down을 셸에 전송 | macOS 관례대로 화면을 스크롤한다. Vim, less 같은 전체 화면 프로그램에는 전송한다 |
| Ctrl+Shift+W 탭 닫기, Ctrl+Shift+N 새 SSH 연결, Ctrl+Shift+R 재연결 | ⌘W, ⌘N, ⌘R |

## 연결

| Windows v0.7.1 | macOS |
|---|---|
| 개인 키(Ed25519, ECDSA, RSA)와 키 암호, SSH Agent | Implemented. 실제 OpenSSH 서버로 확인했다 |
| PPK v2·v3 키 | Implemented |
| 비밀번호, 여러 단계 OTP | Not Tested. `passwordsAndCodes` 테스트에 asyncssh가 필요하고 CI에서만 실행된다 |
| host key 확인, 이번만 허용, 변경 시 차단, 교체 사유 기록 | Implemented |
| SSH Jump, HTTP CONNECT, SOCKS4·5, ProxyCommand | Implemented |
| 경로를 강제하고 직접 연결 차단 | Implemented |
| 로컬·원격·동적 터널, 터널별 오류 | Implemented |
| 끊김 감지, 재연결 | Implemented. 원격 셸의 종료는 종료 코드나 직전 입력과 관계없이 로그아웃으로 추정하지 않고 탭과 출력을 남긴다(R06 B안). 다른 프로그램이 연 탭은 셸이 끝나면 호출자에게 결과를 돌려주고 탭은 남긴다. Windows는 #338에서 맞춘다. 재연결하면 출력이 있는 이전 탭은 그대로 두고 옆에 새 탭을 연다 |
| 연결 진단 9단계, 오류 코드, 연결 정보 | Implemented |
| Telnet, 평문 경고, Home 양식의 SSH/Telnet 선택, 저장·기록·재연결 | Implemented. 공유 JSON과 작업공간 복원에서는 제외한다 |
| 한 줄 연결(`ssh worker1`, `multipass …`) | Implemented |
| `--host`, `--version`, `--help`, PuTTY 형식 인자, `sftp://` | Implemented. 터미널에서 실행하면 터미널에 답한다 |
| 없음 | macOS Specific. `ssh://`와 `telnet://`도 연다. 다른 앱이 연 주소는 먼저 확인한다 |
| PuTTY 저장 세션(레지스트리) | macOS Specific. `~/.putty/sessions`를 읽는다 |
| PuTTY 실행 파일 이름으로 동작, `.role` 파일, Pageant | Windows Only |

## SFTP

| Windows v0.7.1 | macOS |
|---|---|
| 로컬·원격 두 패널, 정렬, 숨김 항목, 즐겨찾는 폴더, 폴더 비교 | 원격 작업은 Implemented, 화면은 Drawn. 손으로 하는 조작은 Not Tested |
| 업로드·다운로드, 폴더 전송, 링크 제외 | Implemented. 직접 고른 링크도 전송하지 않는다. 폴더에서 제외한 링크는 개수를 결과에 표시한다. 내려받아 교체한 파일은 원래 권한을 유지하고, 새로 만든 파일과 폴더는 양방향 모두 원본의 권한에서 받는 쪽의 umask를 뺀 권한을 갖는다. 전송 중에는 소유자만 읽을 수 있다. 서버가 그렇게 만들지 못하면 새 파일은 서버의 기본 권한으로 올리고, 다른 사용자가 비공개 파일을 읽을 수 있을 때만 내용을 보내기 전에 묻는다. 기존 파일은 권한을 지킬 수 없으면 덮어쓰지 않는다 |
| 충돌 확인, 임시 이름으로 올린 뒤 교체, SHA-256·시각·권한 보존 | Implemented. 실제로 같은 이름을 만났을 때만 묻고, 폴더의 새 이름은 한 번만 정한다 |
| 전송 큐, 일시 정지, 재시도, 이어받기, 재시작 뒤 복구 | Implemented. 이어받기 기록은 다른 Sutty 프로세스의 것을 지우지 않는다. 전송 큐는 저장할 때 다른 Sutty가 저장한 내용을 지키고, 실행 중인 다른 Sutty의 전송은 이어받지 않는다. 이어받을 근거가 맞지 않으면 이유를 알리고 처음부터 다시 전송할지 묻는다. 손상된 큐 파일은 따로 보관하고 새 전송을 계속한다. 두 앱을 함께 띄운 실기는 Not Tested |
| 새 폴더, 이름 바꾸기, 삭제, 권한 변경 | Implemented. macOS Specific: 권한 창은 고정값 대신 그 항목의 현재 권한으로 시작한다 |
| 끌어서 놓기, Finder에서 놓기 | Not Tested. Windows처럼 원격 파일을 Finder로 끌 수는 없다 |
| Multi SFTP 1→N, N→1 | Not Tested. 설정의 동시 전송 수를 단일 전송과 함께 지킨다. 같은 파일을 쓰는 전송이 끝나기를 기다리는 것은 자동 테스트가 통과했다 |
| 외부 편집기로 원격 파일 편집(8 MiB) | Not Tested. 기본 편집기는 텍스트 편집기다. 파일을 어떻게 해석하고 저장하는지는 편집기에 맡긴다 |

## 호스트, 명령, 설정

| Windows v0.7.1 | macOS |
|---|---|
| 저장 호스트, 그룹, 환경, 태그, 즐겨찾기, 기록 | Implemented. 경유 경로를 썼던 기록은 직접 연결하지 않고 편집기에서 경로를 다시 확인한다. 호스트 메뉴의 `연결 정보 편집…`은 연결에 성공해야 저장하며, 대상이 바뀌면 이전 비밀번호를 쓰지 않는다 |
| 비밀번호 보관(DPAPI) | macOS Specific. 키체인에 저장하며 이 Mac 밖으로 옮겨지지 않는다. Windows의 암호화 데이터는 옮길 수 없다 |
| 공유 JSON(schemaVersion 1, 비밀정보 제외), OpenSSH config 가져오기 | Implemented |
| 명령 라이브러리와 팩, `$1` 값, 제안 | Implemented |
| Multi Command 3×3, 대상 확인, 결과 | 명령 전달과 결과 읽기, 카드의 선택과 결과 표시는 Implemented, 나머지 화면은 Drawn. 이 화면이 열린 동안 터미널은 키보드 입력을 받지 않는다 |
| 설정 전체, 설정 초기화, SQLite 초기화 | 값과 저장은 Implemented, 화면은 Drawn. 다른 Sutty 프로세스가 저장한 값은 유지하고, 시작할 때 읽지 못한 설정 파일은 초기화하기 전까지 덮어쓰지 않는다. 내용이 손상된 파일은 `.damaged`로 보관한 뒤 새로 쓴다 |
| 지원 ZIP(호스트·계정 이름 제외) | Implemented. `macOSBuild` 항목이 추가된다 |

데이터는 `~/Library/Application Support/sutty`에 있습니다. `SUTTY_DATA`로 다른 폴더를 지정하면 별도의 앱처럼 동작합니다.

## AI

| Windows v0.7.1 | macOS |
|---|---|
| Ollama, LM Studio, OpenAI, Claude, Gemini | 요청과 답변 형식은 Implemented. 실제 서비스와의 대화는 Not Tested |
| 클라우드로 보내기 전 확인, API 키는 메모리에만 보관 | Implemented |
| 대화 탭, 파일 첨부, 코드 복사, 실패하면 질문 복원 | Implemented |
| 터미널 화면을 그림으로 첨부 | Drawn |

이슈 #148은 스트리밍과 키 저장을 언급하지만 v0.7.1에는 둘 다 없습니다. "그대로 포팅"에 맞춰 v0.7.1과 같게 했습니다.

## 배포

| Windows v0.7.1 | macOS |
|---|---|
| 단일 EXE, MSIX | Windows Only |
| 별도 런타임 없음 | macOS 14 이상. v0.7.1은 Developer ID 서명과 공증 없이 시험판으로 배포한다. 정식 배포에는 둘 다 필요하다 |

Windows 테스트: SKIPPED (platform not affected). `macOS/` 밖의 파일은 바꾸지 않았습니다.
