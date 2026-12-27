# Windows v0.7.1 기능 비교

기준은 v0.7.1 태그(`536d9f3`)의 소스, 자체 테스트, 문서입니다. 이 문서를 시작할 때 `main`과 같은 커밋이었습니다. 단계 번호는 이슈 #148의 PR 순서입니다.

| 상태 | 뜻 |
|---|---|
| Implemented | 구현했고 macOS에서 자동 테스트가 통과했다 |
| Partially Implemented | 일부만 구현했다 |
| Not Implemented | 아직 없다 |
| Windows Only | macOS에 만들지 않는다 |
| macOS Specific | Windows에는 없는 macOS 동작이다 |
| Not Tested | 구현했지만 확인하지 못했다 |

## 창과 화면

| Windows v0.7.1 | macOS | 단계 |
|---|---|---|
| 왼쪽 레일, 탭 줄, 정보 줄, 가운데 터미널 | Partially Implemented. 배치와 기본 색은 같다. 레일에는 로고만 있고, 동작하지 않는 메뉴는 표시하지 않는다 | 6 |
| 홈, 호스트, 전송, 명령, AI, Multi Command, 설정 화면 | Not Implemented | 3~6 |
| 창 하나, 다시 실행하면 기존 창에 새 탭 | Partially Implemented. 창은 하나다. 탭 연결은 없다 | 2 |
| 밝은·어두운 기본 테마 | Implemented. 시스템 설정을 따른다. 두 색의 화면을 그려 확인했다. 실행 중에 시스템 설정을 바꾸는 것은 Not Tested | 1 |
| 앱·터미널 테마 66종, 테마 선택 | Not Implemented | 4 |
| 한국어·영어 | Partially Implemented. 시스템 언어를 따르며 앱 안에서 바꿀 수 없다 | 4 |
| 창 크기와 위치 복원 | Not Tested. 시스템 기본 동작에 맡긴다 | 6 |
| 표준 메뉴 막대, 신호등 버튼, 전체 화면 | macOS Specific. Not Tested | 1 |

## 터미널

| Windows v0.7.1 | macOS | 단계 |
|---|---|---|
| 로컬 PowerShell, CMD (ConPTY) | macOS Specific. 계정의 로그인 셸(zsh, bash 등)을 의사 터미널에서 실행한다 | 1 |
| 탭 최대 16개, 끌어서 이동 | Not Implemented | 2 |
| 분할 최대 4열 × 2행, 이동, 합치기 | Not Implemented | 2 |
| ANSI 16·256·TrueColor, 대체 화면, 붙여넣기 묶음 처리 | Implemented | 1 |
| Vim, vi, nano, less, top | Implemented. 열고 나와서 셸로 돌아온다 | 1 |
| tmux, htop | Implemented. Apple Silicon에서 확인했다. Intel은 Not Tested | 1 |
| psql, ssh | Not Tested | 2 |
| 마우스 보고 | Not Tested. SwiftTerm 기능을 그대로 쓴다 | 2 |
| 유니코드, 한글 출력과 붙여넣기 | Implemented | 1 |
| 한글 입력기 조합 | Not Tested. 조합 신호를 흉내 낸 테스트만 있다. 실제 두벌식 입력은 확인하지 못했다 | 2 |
| 크기 변경 전달 | Implemented | 1 |
| 스크롤백 | Partially Implemented. 5,000줄 고정이고 설정이 없다 | 4 |
| 출력 검색 | Partially Implemented. SwiftTerm 검색 막대를 쓴다 | 2 |
| 화면의 텍스트 복사 버튼 | Implemented | 1 |
| 놓으면 복사, 더블클릭 단어, 세 번 클릭 줄 | Not Tested | 2 |
| Alt+드래그 사각형 선택 | Not Implemented | 2 |
| 우클릭 붙여넣기 | Not Tested | 2 |
| 긴 붙여넣기 확인 (10줄 또는 1,000자), 4 MiB 한도 | Implemented. 내용 미리 보기와 설정은 없다 | 4 |
| 프로그램의 클립보드 접근(OSC 52) 차단 | Implemented | 1 |
| 대비 보정, Ctrl+H·VT220 키 설정, 화면 낭독 | Not Implemented | 4 |
| 셸이 끝나면 탭 자동 닫기 | Partially Implemented. 끝난 것을 알리고 다시 시작할 수 있다 | 2 |
| 닫을 때 프로세스 트리 전체 종료 (Job Object) | macOS Specific. 셸과 작업에 종료를 알리고, 1초 뒤에는 셸을 강제로 끝낸다. tmux 서버와 nohup 프로세스는 다른 macOS 터미널처럼 남는다 | 1 |

## 키보드

| Windows | macOS | 상태 |
|---|---|---|
| Ctrl+Insert, Ctrl+Shift+C / Shift+Insert, Ctrl+Shift+V | Cmd+C / Cmd+V | Implemented |
| Ctrl+F, Ctrl+Shift+F | Cmd+F | Implemented |
| Ctrl+T 새 탭, Ctrl+1~9 탭 전환 | Cmd+T, Cmd+1~9 | Not Implemented, 2단계 |
| Alt+1~9 화면 이동 | 미정. Option은 글자 입력과 Meta에 쓰인다 | Not Implemented, 6단계 |
| Ctrl+, 설정 | Cmd+, | Not Implemented, 4단계 |
| Alt+₩ 분할, Ctrl+Alt+방향키 이동 | 미정 | Not Implemented, 2단계 |
| 없음 | Cmd+R 셸 다시 시작, Cmd+W 창 닫기 | macOS Specific |

앱 단축키는 Command만 씁니다. Control 조합은 모두 셸로 갑니다.

## 연결

| Windows v0.7.1 | macOS | 단계 |
|---|---|---|
| 비밀번호, 개인 키, 키 암호, SSH Agent, 다단계 OTP | Not Implemented. 키, 키 암호, Agent는 라이브러리에서 확인했다 | 2 |
| PPK v2·v3 키 | Not Implemented. libssh2는 PPK를 읽지 못한다. 변환 안내나 별도 읽기가 필요하다 | 2 |
| host key 확인, 변경 시 차단 | Not Implemented. 라이브러리에서 확인했다 | 2 |
| Bastion, HTTP CONNECT, SOCKS4·5, ProxyCommand | Not Implemented. Bastion에 필요한 채널만 라이브러리에서 확인했다 | 2 |
| 로컬·원격·동적 터널 | Not Implemented. 이슈의 단계 목록에 없어 2단계에서 범위를 정해야 한다 | 2 |
| Telnet, 평문 경고, SFTP 비활성화 | Not Implemented | 2 |
| 외부 실행 인자, `sftp://` | Not Implemented. macOS는 URL 처리로 만든다 | 2 |
| PuTTY 실행 파일 대체, 레지스트리 세션, Pageant | Windows Only | |

## SFTP

| Windows v0.7.1 | macOS | 단계 |
|---|---|---|
| 로컬·원격 탐색, 정렬, 여러 개 선택, 즐겨찾는 폴더 | Not Implemented | 3 |
| 업로드·다운로드, 폴더 전송, 끌어서 놓기 | Not Implemented. 64 MiB 왕복, 한글 이름, 기존 파일 보호를 라이브러리에서 확인했다 | 3 |
| 전송 큐, 진행률, 일시 정지, 재시도, 이어받기 | Not Implemented | 3 |
| 임시 이름으로 올린 뒤 교체, SHA-256 확인 | Not Implemented | 3 |
| 이름 바꾸기, 이동, 삭제 확인, 권한 변경 | Not Implemented | 3 |
| 외부 편집기로 원격 파일 편집 | Not Implemented. 이슈의 단계 목록에 없다 | 3 |
| Finder에서 끌어 놓기 | macOS Specific. Not Implemented | 3 |

## 호스트, 명령, 설정

| Windows v0.7.1 | macOS | 단계 |
|---|---|---|
| 저장 호스트, 그룹, 환경, 태그, 기록 (SQLite) | Not Implemented | 4 |
| 비밀번호 보관 (DPAPI) | Not Implemented. Keychain을 쓴다. Windows의 암호화 데이터는 옮길 수 없다 | 4 |
| 명령 라이브러리, 리눅스 명령 28종, 제안 | Not Implemented | 4 |
| Multi Command, 대상 확인, PROD 경고 | Not Implemented | 4 |
| JSON 가져오기·내보내기 (schema v1, 비밀정보 제외) | Not Implemented. 두 앱이 정보를 주고받는 형식으로 쓴다 | 4 |
| OpenSSH config, SFTP XML, INI 가져오기 | Not Implemented | 4 |
| 작업공간 복원 | Not Implemented | 4 |
| 연결 진단, 지원 번들 | Not Implemented. 이슈의 단계 목록에 없다 | 6 |

## AI

| Windows v0.7.1 | macOS | 단계 |
|---|---|---|
| Ollama, LM Studio, OpenAI, Claude, Gemini | Not Implemented | 5 |
| 모델과 추론 강도, 대화 탭, 파일 첨부, 화면 캡처 | Not Implemented | 5 |
| 답변을 한 번에 표시 | Not Implemented. 이슈는 스트리밍을 요구하므로 Windows보다 넓은 범위다 | 5 |
| API 키를 메모리에만 보관 | 이슈는 Keychain 저장을 요구한다. Windows와 다르므로 5단계에서 저장 여부를 사용자가 고르게 할지 정해야 한다 | 5 |
| 터미널 화면을 그림으로 첨부 | Not Implemented. `cacheDisplay`로 그리면 터미널 배경이 투명하게 나오는 것을 확인했다. 배경을 먼저 칠해야 한다 | 5 |

## 배포

| Windows v0.7.1 | macOS | 단계 |
|---|---|---|
| 단일 EXE, MSIX, PuTTY 이름으로 바꿔 쓰기 | Windows Only | |
| 실행에 필요한 것 | macOS 14 이상. 별도 런타임이 없다 | 1 |
| ZIP | Partially Implemented. 개발용 ZIP만 있다. 정식 배포에는 Developer ID 서명과 공증이 필요하다 | 7 |
