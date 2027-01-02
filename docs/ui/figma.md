# Windows 기준과 macOS 작업 지침

2027-01-01 [#432](https://github.com/yongsoocho/sutty/pull/432) 승인으로 S04·S05·S06·S09·S10·S11·S14는 각 화면 README의 시안과 변경 내용을 우선한다. 아래 도면과 캡처는 실기 확인 후 갱신한다.

정책: [PRODUCT_SPEC §10 R27](../PRODUCT_SPEC.md). Figma 파일: [Sutty UI 표준](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR). 이 문서는 Figma 페이지 ①에 대응한다. D1~D5의 2026-12-30 확정 내용은 저장소 명세가 우선하며, 도면과 캡처는 2027-01-01에 Windows 330f1b1 화면으로 갱신했다. 소유자 승인 전까지 기준 후보다. Figma 접근이 없거나 오래된 경우 이 문서와 화면별 README만으로 작업한다.

## 1. 결정: Windows 먼저, macOS 후속

- 배경: 두 플랫폼을 동시에 만들면서 배치·문구·순서가 자꾸 어긋났다
- 화면 변경은 항상 이 순서로 한다: ① 기획 승인 → ② Windows 구현 → ③ Windows 실기 확인 → ④ 이 파일 갱신 → ⑤ macOS 구현 → ⑥ macOS 캡처를 옆에 붙여 비교
- macOS가 먼저 화면을 바꾸거나 새 버튼을 넣지 않는다. 더 나은 안이 있으면 ①로 돌아가 제안한다
- 코드는 계속 따로 둔다. 공통 UI 코드, 이미지 비교 CI, 새 출시 차단 검사는 만들지 않는다
- 기존 R23의 '별도 디자인 도구를 쓰지 않는다'는 부분만 이 결정이 대체한다. 나머지 R23은 그대로다

## 2. macOS에서 작업하는 Claude에게

- 작업할 화면의 S번호를 정하고, 아래 '화면 목록'에서 명세 노드를 먼저 읽는다. 다음에 도면 노드에서 색·크기를 확인하고, 캡처로 전체 인상을 본다
- Figma 무료 요금제는 읽기 호출이 한 달 약 20회다(두 컴퓨터 합산). 파일 전체를 읽지 말고 필요한 노드만 지정한다. 같은 노드를 다시 읽지 않도록 내용을 작업 메모에 옮긴다
- 수치는 DIP = pt로 그대로 쓴다. 캡처 이미지는 1.5배라 이미지 픽셀을 재지 말고 명세의 숫자를 쓴다
- 빨간 글씨 '따라 하지 말 것'은 Windows 결함이다. 옮기지 않는다
- 명세에 없거나 이상하면 추측하지 말고 소유자에게 묻는다
- 흰 테두리가 보이는 캡처는 키보드 포커스 표시다. 디자인 요소가 아니다

## 3. 같게 할 것과 달라도 되는 것

| 같게 한다 | 달라도 된다 |
| --- | --- |
| 영역 배치와 비율, 창 크기별 전환 지점 | 신호등 버튼, 메뉴 막대, Dock |
| 버튼·메뉴의 위치, 순서, 이름 | 글꼴(시스템 글꼴, SF Mono)과 글자 렌더링 |
| 아이콘의 뜻 | 아이콘 그림(SF Symbols) |
| 여는 방법, 열고 닫는 동작, 포커스 이동 | 단축키 조합(아래 표의 짝) |
| 색 역할, 상태 색, 테마 이름 | 스크롤바, 스위치, 콤보 상자의 OS 모양 |
| 한국어·영어 문구 | OS를 가리키는 낱말: 내 PC → 이 Mac, 탐색기 → Finder |

## 4. 단축키 짝

| 동작 | Windows | macOS |
| --- | --- | --- |
| Home / Hosts / Transfers / Commands / AI | Alt+1 / 2 / 3 / 4 / 5 | ⌥⌘1 / 2 / 3 / 4 / 5 |
| Multi Command / Settings | Alt+6 / 7 | ⌥⌘6 / 7 |
| 터미널로 / 세션 Files | Alt+8 / 9 | ⌥⌘8 / 9 |
| 새 탭 / 새 SSH 연결 | Ctrl+T / Ctrl+Shift+N | ⌘T / ⌘N |
| 탭 닫기 / 재연결 | Ctrl+Shift+W / Ctrl+Shift+R | ⌘W / ⌘R |
| 좌우 / 상하 분할 / 합치기 | Alt+₩ / Alt+Shift+₩ / Ctrl+Shift+₩ | ⌘D / ⇧⌘D / ⇧⌘J |
| 분할 포커스 이동 | Ctrl+Alt+방향키 | ⌥⌘방향키 |
| 출력 검색 / 설정 | Ctrl+Shift+F / Ctrl+, | ⌘F / ⌘, |

## 5. 창 크기별 규칙

아래 표는 Windows 330f1b1(2027-01-01)의 **기준 후보 캡처**를 기록한다. 보조 패널 기본 폭은 [공통 기획 §10.1](../PRODUCT_SPEC.md#settings-local-data)에 따라 400 DIP다. 800×600 등의 작은 창은 접근성/결함 확인용이지 모든 화면의 완벽한 최적화나 필수 시험 매트릭스가 아니다. 물리 픽셀이 아닌 OS 논리 단위로 비교한다.

| 캡처 크기 | 창 폭 | 보조 패널 | 세션 도구 (Files·터널) | 전송 목록 | 설정 메뉴 |
| --- | --- | --- | --- | --- | --- |
| 좁은 창 800×600 | 1100 미만 | 아래 | 아래 (세션 폭 960 미만) | 위아래 | 아이콘만 |
| 중간 창 1040×700 | 1100 미만 | 아래 | 오른쪽 | 좌우 (폭 900 이상) | 아이콘만 |
| 기준 1280×800 | 1100 이상 | 오른쪽 400 | 오른쪽 약 512 | 위아래 | 이름까지 |
| FHD 최대화 1920×1040 | 1100 이상 | 오른쪽 400 | 오른쪽 640 | 위아래 | 이름까지 |
| 4K 최대화 2560×1392 | 1100 이상 | 오른쪽 400 | 오른쪽 640 | 위아래 | 이름까지 |

- 패널이 아래로 갈 때 높이 비율은 터미널 1.2 : 패널 1. 세션 도구는 1.4 : 1
- 보조 패널 폭은 400~800 DIP에서 끌어 조절하고 기억한다. 창 폭과 관계없이 사용자 미지정 기본 폭은 400이다. 옆에 터미널 520을 가능한 한 남긴다. 일시적으로 줄어든 폭은 저장하지 않는다.
- Multi Command는 예외로 항상 오른쪽 패널을 쓴다
- 최대화해도 글자와 버튼 크기는 그대로다. 터미널과 목록만 넓어진다. 설정 본문은 1040, AI 대화는 760에서 멈춘다
- 표의 분기점은 위 숫자 변수(breakpoint/*)와 같다

## 6. 소유자 확정 결정 (2026-12-30 KST) — D1~D5

권장 기준은 OS 배율 적용 후 논리 작업 영역 약 1920×1080(FHD급) 이상이다. 작은 창에서도 핵심 기능은 사용 가능해야 하나 모든 해상도에 맞는 복잡한 반응형 구성을 새로 도입하지 않는다.

| 번호 | 확정 정책 |
| --- | --- |
| D1 | 좁은 창의 파일 목록 최소 4행은 강제하지 않는다. 기존 배치 및 필요 최소 스크롤로 파일 목록, 파일 선택·전송 버튼·필수 상태/확인 조작에 접근할 수 있게 한다. 잘리거나 접근 불가능한 실제 결함을 고친다. |
| D2 | 일반 보조 패널의 기본 폭은 400 DIP다. 사용자 지정 범위는 400~800, 터미널에 가능한 한 520을 확보한다. 일시 축소는 저장하지 않는다. |
| D3 | 보조 패널은 논리 창 폭 1100, 세션 도구는 세션 영역 폭 960의 독립 분기점을 그대로 유지한다. 각 기준을 양 플랫폼에서 맞추고 둘을 억지로 통일하지 않는다. |
| D4 | Alt+3/Alt+9 및 macOS 대응 화면의 위아래 파일 목록은 서버 위, 로컬 아래. 좌우는 기존 로컬 왼쪽/서버 오른쪽 유지. 로컬 전용 화면·기존 파일/전송 동작은 변경하지 않는다. |
| D5 | 저장된 크기가 없는 최초 실행 시 기본 창 1920×1080 논리 단위(DIP/pt). 현재 모니터 작업 영역에 맞춰 화면 안에 배치하고, 이후 사용자 지정 창 크기 및 기존 복원 계약을 존중한다. 버전업으로 초기화하지 않으며 임시 축소는 사용자 크기로 저장하지 않는다. |

- 결정은 기획 승인이다. 구현 여부와 실기 검증은 별도이며 기존 도면·캡처를 승인 완료로 보지 않는다. Windows 구현·실기 기준을 갱신한 뒤 macOS가 독립 구현한다.
- README·홈페이지의 짧은 권장 영역 안내는 [#354](https://github.com/yongsoocho/sutty/issues/354)를 따른다.

## 7. 지금 macOS가 다른 곳 (소스 3c75687 비교, 실행 확인은 안 함)

| 번호 | 화면 | macOS 현재 | 맞출 값 |
| --- | --- | --- | --- |
| M1 | S06 S11 | R15 A안 이전 배치. 폴더 비교 버튼이 위, 버튼 열 112, 최소 높이 760 | A안 배치. 버튼 열 170, 최소 높이 560, 폴더 비교는 ⋯ 메뉴 |
| M2 | S04 S05 | 블록/목록 보기 전환 없음 | R26 구현, 선택 저장 |
| M3 | S14 | 설정을 열면 탭 줄이 사라짐 | 탭 줄 유지 |
| M4 | S02 | 재연결 버튼이 상태 알약 왼쪽 | 알약 → PTY → 인코딩 → 재연결 → 복사 |
| M5 | 공통 | 비선택 레일 아이콘이 TextMuted | TextFaint |
| M6 | 공통 | 헤더 아이콘 13, 패널 닫기 28×28 | 15, 32×32(평소 배경 없음) |
| M7 | S01 S02 | 화면 복사 안내 문구가 R25와 다름 | 현재 화면이 모두 복사되었습니다. (그라데이션 말풍선) |

## 8. macOS PR 확인 목록

- S번호와 R번호를 PR 본문에 적었다
- 관련 화면의 대표 논리 작업 영역(약 1920×1080 또는 그 이상)에서 캡처 비교하고, 영향을 받은 작은 창에서 필수 조작 접근 불가·잘림만 확인했다. 기존의 5개 크기는 참고 후보이며 모든 PR에서 반복 캡처할 필요는 없다
- 버튼·메뉴의 순서와 이름이 같다
- 어두운 테마와 밝은 테마, 한국어와 영어를 확인했다
- 달라진 점은 이유와 함께 적었다. 이유가 'OS 관례'가 아니면 소유자에게 물었다
- 확인하지 못한 것은 '미검증'으로 적었다

## 9. 대화상자와 빈 화면 규칙

- 실행 버튼은 왼쪽, 취소는 오른쪽. 순서를 바꾸지 않는다
- 그라데이션(기본) 버튼은 안전한 쪽에 둔다. 삭제, 덮어쓰기, 붙여넣기, 다중 명령 실행은 취소가 기본이다. OTP 전송, 작업공간 복원, 이름 바꾸기는 실행이 기본이다
- 무엇에 하는 일인지(서버, 경로, 개수)를 본문에서 다시 보여준다
- 꼭 확인할 것이 있으면 체크박스를 두고, 체크 전에는 실행 버튼을 끈다
- 입력칸이 있는 창과 Home 양식은 닫지 않고 그 자리에 이유를 쓴다. 다중 명령에서 대상을 고르지 않았을 때만 안내 창을 띄운다
- 호스트와 접속 기록이 모두 비면 설명과 새 SSH 연결 버튼을 둔다. 명령, 터널, 폴더 목록이 비면 한 줄 안내만 둔다. SFTP를 쓸 수 없거나 열린 탭이 없을 때만 아이콘을 함께 쓴다

## 10. 옮기지 말 Windows 결함

| 번호 | Windows 결함 | macOS에서는 |
| --- | --- | --- |
| W5 | 입력칸 글자가 가운데보다 위에 있다. Home·Hosts·Commands는 고쳤다(#410). 설정의 숫자 칸(S14)과 다중 SFTP 경로 칸(S09-8)은 [#433 변경 후 캡처](first-use-2027-01-01.md)를 참고한다 | 세로 가운데 |
| W6 | 좁은 창의 아래 패널에서 전송/AI/명령 결과 및 필수 조작이 잘려 접근하기 어렵다 (D1) | 옮기지 않음. D1에 따라 최소 행 수 강제 없이 필수 내용/조작에 접근 가능하게 |

W1, W2(터널 카드의 빈 글자와 이름 없는 버튼)는 Windows에서 고쳤다(#358). W3(앱 테마를 따르지 않던 SSH 연결 정보 창)은 Windows에서 고쳤다(#410). W4(탭 줄 왼쪽 끝에 열리던 새 탭 메뉴)는 Windows에서 + 버튼 아래로 고쳤다(#408). 번호는 다시 쓰지 않는다.

## 11. 화면별 상황 묶음

| 묶음 | 담은 상황 | Figma | 문서 |
| --- | --- | --- | --- |
| 공통 대화상자 | OTP, 키 변경, Telnet 경고, 긴 붙여넣기, 작업공간 복원 | [12:16](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=12-16) | [보기](screens/connection-dialog/README.md) |
| S02 터미널 | 연결 중, Telnet, 메뉴, 연결 정보, 인코딩, 검색, 복사, 기록, 탭 넘침 | [12:35](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=12-35) | [보기](screens/main-terminal/README.md) |
| S03 Home | 인증 4종, 오류, 저장, 고급, Jump, 포워딩, Telnet, 한 줄 연결 | [12:70](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=12-70) | [보기](screens/home/README.md) |
| S04 Hosts | 빈 목록, 검색, 메뉴, 편집, 복제, 별칭, 경로, 삭제 | [12:108](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=12-108) | [보기](screens/session-manager/README.md) |
| S06 Transfers | 로컬 탭, SFTP 불가, 메뉴, 파일 작업, 검색, 비교, 충돌, 실패, 정지 | [12:143](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=12-143) | [보기](screens/transfer-queue/README.md) |
| S07 Commands | 새 명령, 값 입력, 검색 결과 없음, 활성 셸 실행 | [12:206](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=12-206) | [보기](screens/commands/README.md) |
| S08 AI 채팅 | 모델, 작성 중, 답변, 오류, 캡처 첨부, 대화 목록 | [12:227](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=12-227) | [보기](screens/ai-assistant/README.md) |
| S09 Multi Command | 대상 없음, 선택, 확인 2종, 실행 중, 결과, SFTP | [12:258](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=12-258) | [보기](screens/multi-command/README.md) |
| S10 세션 터널 | 추가, 잘못된 포트, 추가 직후, 수신 중, 충돌 | [12:295](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=12-295) | [보기](screens/tunnels/README.md) |
| S12 분할 | 더 나눌 수 없음 | [12:315](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=12-315) | [보기](screens/split-view/README.md) |
| S14 Settings | 테마 목록, 아래쪽 항목, 신뢰한 호스트 키, 로그, 번들, 초기화 | [12:323](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=12-323) | [보기](screens/settings/README.md) |

## 화면 목록과 Figma 노드

| 번호 | 화면 | 명세 노드 | 도면 노드 | 전체 노드 | 문서 |
| --- | --- | --- | --- | --- | --- |
| S01 | 로컬 터미널 | [2:3](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=2-3) | [5:16](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=5-16) | [2:2](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=2-2) | [main-terminal](screens/main-terminal/README.md) |
| S02 | SSH 터미널 | [2:27](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=2-27) | [5:85](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=5-85) | [2:26](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=2-26) | [main-terminal](screens/main-terminal/README.md) |
| S03 | Home (새 연결) | [2:51](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=2-51) | [5:167](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=5-167) | [2:50](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=2-50) | [home](screens/home/README.md) |
| S04 | Hosts · 블록형 | [2:77](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=2-77) | [5:305](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=5-305) | [2:76](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=2-76) | [session-manager](screens/session-manager/README.md) |
| S05 | Hosts · 목록형 | [2:101](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=2-101) | [5:470](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=5-470) | [2:100](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=2-100) | [session-manager](screens/session-manager/README.md) |
| S06 | Transfers | [2:125](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=2-125) | [5:635](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=5-635) | [2:124](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=2-124) | [transfer-queue](screens/transfer-queue/README.md) |
| S07 | Commands | [2:151](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=2-151) | [5:829](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=5-829) | [2:150](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=2-150) | [commands](screens/commands/README.md) |
| S08 | AI 채팅 | [2:175](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=2-175) | [5:978](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=5-978) | [2:174](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=2-174) | [ai-assistant](screens/ai-assistant/README.md) |
| S09 | Multi Command | [3:3](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=3-3) | [5:1096](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=5-1096) | [3:2](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=3-2) | [multi-command](screens/multi-command/README.md) |
| S10 | 세션 터널 | [3:27](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=3-27) | [5:1253](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=5-1253) | [3:26](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=3-26) | [tunnels](screens/tunnels/README.md) |
| S11 | 세션 Files | [3:53](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=3-53) | [5:1345](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=5-1345) | [3:52](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=3-52) | [sftp](screens/sftp/README.md) |
| S12 | 분할 · 좌우 | [3:79](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=3-79) | [5:1536](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=5-1536) | [3:78](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=3-78) | [split-view](screens/split-view/README.md) |
| S13 | 분할 · 빈 영역 | [3:103](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=3-103) | [5:1630](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=5-1630) | [3:102](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=3-102) | [split-view](screens/split-view/README.md) |
| S14 | Settings | [3:127](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=3-127) | [5:1735](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=5-1735) | [3:126](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=3-126) | [settings](screens/settings/README.md) |
| S21 | 열린 탭이 없을 때 | [3:151](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=3-151) | [5:1852](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=5-1852) | [3:150](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR?node-id=3-150) | [home](screens/home/README.md) |

4K 최대화, 설정 나머지 6개 항목, 밝은 테마, 영어, 상황별 좁은 창·FHD 캡처는 Figma 페이지 ②와 ③에만 있다.

## 상태와 메뉴

| 번호 | 상태 | 기준 | 캡처 |
| --- | --- | --- | --- |
| T22 | 처음 보는 SSH 호스트 | 가운데 대화상자(폭 약 540, 모서리 8). 주소 → 키 종류 → 지문(고정폭, AccentTeal). 기본 버튼은 취소. 순서: 신뢰하고 저장 · 이번만 연결 · 취소 | [T22](states/T22.png) |
| T23 | 새 탭 메뉴 | 활성 영역의 + 바로 아래에 연다. 새 SSH 연결 → 저장 호스트 열기 → 구분선 → 로컬 셸 → 호스트 가져오기 | [T23](states/T23.png) |
| T24 | 분할 메뉴 | 오른쪽으로 분할 · 아래로 분할 · 마지막 분할 합치기. 오른쪽에 단축키 표시. 할 수 없으면 비활성 + 이유 | [T24](states/T24.png) |
| T25 | 탭 오른쪽 클릭 | SSH 탭: 포트 포워딩… | [T25](states/T25.png) |
| T26 | 연결 끊김 | 탭과 출력은 그대로. 점·알약이 빨강, 재연결 버튼이 나타난다. 자동 재연결은 하지 않는다 | [T26](states/T26.png) |
| T27 | 연결 실패 | 탭에 원인과 확인할 것 → 재연결·연결 정보 편집 → 진단 상세·안전한 요약 복사. T22 취소는 재연결·탭 닫기 | [변경 후](screens/connection-dialog/situations/T27-failed.png) · [이전](states/T27.png) |
| T28 | 파일 선택 | 전송 버튼이 켜지고 받을 위치를 표시. 선택한 줄은 SelectionBg | [T28](states/T28.png) |
| T29 | 전송 중 | 큐가 펼쳐진다. 큐 요약 '진행 중 1', 항목마다 이름 · 방향 · 경로 · 진행률 막대 4 | [T29](states/T29.png) |
| T30 | 전송 완료 | 큐는 펼친 채 유지. 항목 상태 '최종 반영 완료' 100% | [T30](states/T30.png) |
| T31 | Home 저장 및 분류 펼침 | 표시 이름 → 저장 → 자격 증명 저장 → 그룹/환경/즐겨찾기 → 태그 | [T31](states/T31.png) |
| T32 | AI 설정 | 1. 연결(공급자) → 2. 모델(찾기, 선택, 추론 강도) → 완료(폭 전체). 첫 줄의 톱니가 ← 로 바뀐다 | [T32](states/T32.png) |
| T34 | 8영역 분할 (4K 최대화) | 4열 × 2행. 활성 영역만 테두리. 빈 영역 안내는 영역마다 | [T34](states/T34.png) |

## 색

| 역할 | Dark | Light | 쓰는 곳 |
| --- | --- | --- | --- |
| `AppBg` | `#0B0E11` | `#EDF0F3` | 창 바탕, 탭 줄 |
| `PanelBg` | `#0A0D10` | `#FFFFFF` | 본문, 설정 화면 |
| `SidePanelBg` | `#10141A` | `#F7F9FA` | 보조 패널 |
| `RailBg` | `#0E1216` | `#E4E9EE` | 왼쪽 레일 |
| `CardBg` | `#12171D` | `#FFFFFF` | 카드, 메뉴, 버튼 |
| `CardBgHover` | `#161C22` | `#E4E9EE` | 마우스를 올린 카드 |
| `ActiveTabBg` | `#151B22` | `#FFFFFF` | 선택한 탭 |
| `PillBg` | `#12171D` | `#EDF0F3` | 알약, 눌린 버튼 |
| `InputBg` | `#0C1015` | `#FFFFFF` | 입력칸, 명령 상자 |
| `SelectionBg` | `#121F2D` | `#D5DFEB` | 선택 배경, 태그 |
| `SelectionBgHover` | `#132334` | `#CDDAE9` | 선택 + 마우스 |
| `ShellBorder` | `#20252A` | `#E4E5E7` | 영역 경계 |
| `CardBorder` | `#2B3137` | `#D7D9DC` | 카드 테두리 |
| `InputBorder` | `#63676C` | `#848587` | 입력칸 테두리 |
| `Divider` | `#1D2227` | `#E7E9EA` | 얇은 구분선 |
| `TextPrimary` | `#E8EDF2` | `#1C2530` | 본문, 제목 |
| `TextMuted` | `#AEB3B7` | `#4F565E` | 보조 글자 |
| `TextFaint` | `#8D9195` | `#5C5F65` | 라벨, 꺼진 레일 아이콘 |
| `AccentBlue` | `#2BC7B5` | `#0A6A62` | 링크, 포커스 테두리 |
| `AccentTeal` | `#5BDCCB` | `#096A62` | 강조 아이콘, 활성 영역 |
| `AccentViolet` | `#78A9EE` | `#1F5FAA` | 제안 표시 |
| `AccentForeground` | `#000000` | `#FFFFFF` | 그라데이션 위 글자 |
| `GradientStart` | `#2E7CD6` | `#2570C8` | 주 버튼 왼쪽 |
| `GradientEnd` | `#14A79C` | `#0B7C72` | 주 버튼 오른쪽 |
| `TerminalBg` | `#0A0D10` | `#FFFFFF` | 터미널 배경 |
| `TerminalFg` | `#9FB0C0` | `#48545F` | 터미널 글자 |
| `StatusGreen` | `#66D9A6` | `#156C46` | 연결됨 |
| `StatusGreenBg` | `#111D1C` | `#EDF4F1` | 연결됨 배경 |
| `StatusAmber` | `#F6C76A` | `#815600` | 연결 중, 폴더 아이콘 |
| `StatusAmberBg` | `#1D1C17` | `#F7F3EB` | 연결 중 배경 |
| `StatusRed` | `#FF7B86` | `#B91E29` | 끊김, 실패 |
| `StatusRedBg` | `#1E1619` | `#FBEDEE` | 끊김 배경 |

## 글자

| 이름 | 크기 | 굵기 | 종류 |
| --- | --- | --- | --- |
| 화면 제목 | 16 | Bold | 시스템 글꼴 |
| 패널 제목 | 15 | Bold | 시스템 글꼴 |
| 카드 이름 | 12.5 | Bold | 시스템 글꼴 |
| 입력 글자 | 12.5 | Regular | 시스템 글꼴 |
| 버튼 | 12 | Regular | 시스템 글꼴 |
| 보조 글자 | 11 | Regular | 시스템 글꼴 |
| 라벨 | 10.5 | Bold | 시스템 글꼴 |
| 태그 | 9.5 | Regular | 시스템 글꼴 |
| 헤더 이름 | 11.5 | SemiBold | 고정폭 |
| 헤더 상태 | 10.5 | Regular | 고정폭 |
| 주소와 명령 | 11 | Regular | 고정폭 |
| 터미널 | 13 | Regular | 고정폭 |

## 치수 (DIP = pt)

| 변수 | 값 | 쓰는 곳 |
| --- | --- | --- |
| `layout/rail-width` | 48 | 왼쪽 레일 폭 |
| `layout/titlebar-height` | 38 | 탭 줄 높이 |
| `layout/panel-default` | 400 | 창 폭에 공통으로 적용하는 기본값. 기존 `layout/panel-wide-default` 분기는 폐기한다. |
| `layout/panel-min` | 400 | 보조 패널 최소 |
| `layout/panel-max` | 800 | 보조 패널 최대 |
| `layout/terminal-min-beside-panel` | 520 | 패널 옆 터미널 최소 |
| `layout/pane-min-width` | 240 | 분할 영역 최소 폭 |
| `layout/pane-min-height` | 200 | 분할 영역 최소 높이 |
| `layout/pane-boundary` | 6 | 분할 경계 폭 |
| `layout/settings-nav` | 196 | 설정 메뉴 폭 |
| `layout/settings-content-max` | 1040 | 설정 본문 최대 |
| `layout/chat-max` | 760 | AI 대화 최대 |
| `breakpoint/panel-stack` | 1100 | 창 폭이 이보다 작으면 보조 패널이 아래 |
| `breakpoint/session-tools-stack` | 960 | 세션 폭이 이보다 작으면 도구가 아래 |
| `breakpoint/transfer-side-by-side` | 900 | 목록 영역이 이 이상이면 좌우 |
| `breakpoint/auth-one-line` | 420 | 인증 버튼 한 줄 |
| `breakpoint/date-column` | 330 | 수정일 열 표시 |
| `breakpoint/settings-expanded` | 1000 | 설정 메뉴 이름 표시 |
| `breakpoint/settings-compact` | 640 | 설정 메뉴 아이콘만 |
| `control/input-height` | 36 | 입력칸 |
| `control/auth-height` | 34 | 인증 버튼 |
| `control/primary-height` | 40 | 연결 버튼 |
| `control/tool-button` | 30 | 도구 버튼 |
| `control/tab-height` | 32 | 탭 |
| `control/rail-button-width` | 40 | 레일 버튼 폭 |
| `control/rail-button-height` | 36 | 레일 버튼 높이 |
| `control/file-row` | 30 | 파일 줄 |
| `radius/card-large` | 10 | 큰 카드 |
| `radius/card` | 8 | 카드, 레일 버튼, 주 버튼 |
| `radius/input` | 7 | 입력칸 |
| `radius/pill` | 10 | 상태 알약 |
| `radius/composer` | 16 | AI 입력 상자 |
| `space/panel` | 12 | 패널 여백, 카드 사이 |
| `space/form` | 14 | 양식 항목 사이 |
| `space/list` | 6 | 목록 카드 사이 |

## 아이콘 짝

| 뜻 | Windows (Segoe Fluent Icons) | macOS (SF Symbols) |
| --- | --- | --- |
| 홈 | E80F | house |
| 호스트 | E968 | server.rack |
| 전송 | E898 | arrow.up.to.line |
| 명령 | E945 | bolt |
| AI 채팅 | E8BD | text.bubble |
| 다중 명령 | E8F1 | books.vertical |
| 설정 | E713 | gearshape |
| 새 탭 / 분할 | E710 / E89F | plus / rectangle.split.2x1 |
| 화면 복사 | E8C8 | doc.on.doc |
| 셸 | E756 | apple.terminal |
| 즐겨찾기 | E734 / E735 | star / star.fill |
| 더 보기 | E712 | ellipsis |
