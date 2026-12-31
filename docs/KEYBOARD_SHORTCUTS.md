# Keyboard shortcuts / 키보드 단축키

> **공통 기획 / Common specification:** [PRODUCT_SPEC.md §4](PRODUCT_SPEC.md#4-단축키입력--keyboard-contract). 아래 Windows 상세 매핑과 [macOS 대응표](../macOS/FEATURE_PARITY.md)는 같은 사용자 동작의 플랫폼 구현을 설명한다.

> **Standard 1.0.0 예정 (R17 최종 확정, 현재 릴리즈 미포함):** Windows `Ctrl+;` / macOS `Control+;` (⌃;) — 실제로 보이는 유효 후보가 있을 때만 수락 조합을 소비해 접미사만 한 번 입력. 그 외 기존 키 처리 유지. 사용자 변경 가능(기본값 권장), 기존 Terminal 단축키 설정 사용. 모든 상세 조건과 QA는 [R17](PRODUCT_SPEC.md#r17--standard-100-터미널-인라인-자동완성) 기준; 아래 현재 구현 매핑은 바꾸지 않는다.


| Shortcut | 한국어 | English |
| --- | --- | --- |
| `Ctrl+1` … `Ctrl+9` | 창 전체에서 왼쪽부터 센 탭으로 전환. `Ctrl+9`는 마지막 탭 | Switch to a tab counted from the left across all panes; `Ctrl+9` is the last tab |
| `Ctrl+Alt+←/→/↑/↓` | 분할 중 인접 영역으로 포커스 이동. 가장자리에서는 이동하지 않음 | Focus the adjacent pane in a split layout. Stops at the edge |
| `Alt+₩` (`Alt+Backslash`) | 활성 영역을 좌우로 분할 | Split the active pane, adding one to the right |
| `Alt+Shift+₩` (`Alt+Shift+Backslash`) | 활성 영역을 상하로 분할 | Split the active pane, adding one below |
| `Ctrl+Shift+₩` (`Ctrl+Shift+Backslash`) | 가장 최근에 추가한 영역을 원래 영역으로 합치기 | Join the newest pane back into the pane it came from |
| `Ctrl+T` | 새 탭 `+` 메뉴 열기 | Open the new-tab `+` menu |
| `Ctrl+Shift+N` | Home을 열고 Quick Connect에 포커스 | Open Home and focus Quick Connect for a new SSH connection |
| `Ctrl+Shift+W` | 선택한 탭 닫기. 탭의 닫기 버튼과 같은 확인을 거침 | Close the selected tab, with the same prompts as its close button |
| `Ctrl+Shift+R` | 끊기거나 실패한 SSH 탭 재연결. 재연결할 수 없으면 무시 | Reconnect a failed or disconnected SSH tab; ignored when reconnect is unavailable |
| `Alt+1` | Home 보조 패널 열기/닫기 | Open or close the Home supporting pane |
| `Alt+2` | Hosts 보조 패널 열기/닫기 | Open or close the Hosts supporting pane |
| `Alt+3` | Transfers 보조 패널 열기/닫기 | Open or close the Transfers supporting pane |
| `Alt+4` | Commands 보조 패널 열기/닫기 | Open or close the Commands supporting pane |
| `Alt+5` | AI 채팅 보조 패널 열기/닫기 | Open or close the AI Chat supporting pane |
| `Alt+6` | 독립 Multi Command 탭 열기/닫기 | Open or close the separate Multi Command tab |
| `Alt+7` | 전체 페이지 Settings 열기/닫기 | Open or close full-page Settings |
| `Alt+8` | 선택한 로컬/SSH 터미널로 돌아가기 | Return to the selected local/SSH terminal |
| `Alt+9` | 선택한 셸 옆이나 아래에 Files 열기 | Open Files beside or below the selected shell |
| `Ctrl+,` | 전체 페이지 Settings 열기 | Open full-page Settings |
| `Ctrl+Shift+F` | 터미널 출력 검색 | Search terminal output, including in full-screen mode |
| `Ctrl+F` | 일반 셸에서는 검색, 전체 화면에서는 프로그램에 전달 | Search in the normal shell buffer, or send Ctrl+F to an alternate-screen program |
| `Ctrl+Shift+6` | 제어 문자 `^^`(0x1E)를 터미널로 전송. 일부 네트워크 장비의 중단 키 | Send the control character `^^` (0x1E), the break key of some network devices, to the terminal |
| `Ctrl+Insert` | 선택한 입력/터미널 텍스트 복사. 선택이 없으면 무시 | Copy selected input or terminal text; ignored without a selection |
| `Shift+Insert` | Commands 입력 또는 현재 터미널에 한 번 붙여넣기 | Paste once into Commands input or the active terminal |
| 터미널 드래그 / Terminal drag | 마우스를 놓으면 선택 영역 복사 | Copy the selection when the mouse button is released |
| 터미널 더블클릭 / Terminal double-click | 단어를 선택하고, 마우스를 놓으면 복사. 누른 채 드래그하면 단어 단위로 확장. 세 번 클릭하면 한 줄 | Select a word and copy it when the mouse button is released; keep holding and drag to extend by words. A triple click takes the line |
| `Alt` + 터미널 드래그 / Terminal drag | 같은 열만 사각형으로 선택하고, 마우스를 놓으면 복사 | Select a rectangular block of columns and copy it when the mouse button is released |
| 터미널 우클릭 / Terminal right click | 현재 터미널에 한 번 붙여넣기 | Paste once into the active terminal |
| `Shift+Enter` | Commands 입력에서 줄바꿈 | Insert a new line in Commands input |
| `Enter` (Quick Connect) | 입력한 SSH 연결 시작 | Start the entered SSH connection |
| `Enter` (Commands) | 명령 실행 | Run the command |
| `Right Arrow` | 입력 끝에서 보이는 제안 적용 | Accept a visible suggestion at the input end |
| `Tab` | 설정된 경우 보이는 제안 적용 | Accept a visible suggestion when enabled |

`Alt+1` … `Alt+7`은 왼쪽 메뉴의 위에서 아래 순서와 같습니다. 열려 있는 패널의 단축키를 다시
누르면 그 패널만 닫히고 선택한 터미널로 포커스가 돌아가며, 다른 번호를 누르면 바로 그
패널로 바뀝니다. 마우스로 연 패널도 같은 단축키로 닫힙니다. 키를 길게 눌러도 한 번만
동작하고, 탭과 연결은 유지됩니다. 열린 탭이 없으면 돌아갈 터미널이 없으므로 Home이 남습니다.

`Alt+1` … `Alt+7` match the left rail from top to bottom. Pressing the shortcut of the open
panel again closes only that panel and returns focus to the selected terminal; another number
switches straight to that panel. A panel opened with the mouse closes the same way. A held key
acts once, and tabs and connections are kept. With no open tab there is no terminal to return
to, so Home stays.

### 화면 분할 / Split panes

단일 영역에서는 방향키 조합을 기존대로 처리합니다. 한글을 조합하는 중에 단축키로 이동하면 조합하던 글자는 원래 터미널에 입력됩니다. 그래픽 유틸리티가 화면 회전 단축키를 먼저 처리하면 Ctrl+Alt+방향키가 앱에 전달되지 않을 수 있습니다.

A single pane keeps its usual arrow key handling. Moving with a shortcut while an IME composition is open commits that text to the terminal it was typed in. A graphics utility may intercept Ctrl+Alt+Arrow for display rotation before Sutty receives it.

탭 바의 분할 버튼에서 오른쪽·아래 분할과 합치기를 고를 수 있습니다. 새 영역은 비어 있으며, 탭 헤더를 끌어 다른
영역으로 옮깁니다. 분할, 이동, 합치기는 배치만 바꾸고 연결은 그대로 둡니다.

좌우로 최대 4열, 위아래로 최대 2행까지 나눌 수 있습니다. 빈 영역을 포함해 최대 8개이며, 일부 열이나 행만
나눠도 됩니다. 한 방향이 한도에 도달해도 다른 방향은 계속 사용할 수 있습니다. 활성 영역을 반으로 나눌 때
각 영역에 최소 240×200 논리 픽셀, 경계선마다 6픽셀이 필요합니다. 한도나 공간 때문에 나눌 수 없으면 메뉴에
이유가 표시됩니다. 창을 줄여도 세션은 유지됩니다.

마지막 탭이 떠난 영역은 접힙니다. 입력과 붙여넣기, 저장 명령, Files, AI 화면 캡처는
테두리로 표시한 활성 영역의 탭만 대상으로 합니다. 분할 배치는 다음 실행 때 복원하지 않고, 탭은 한 영역에 모입니다.

세 단축키는 Vim·tmux 같은 전체 화면 프로그램에서도 앱이 처리하고 원격으로 보내지 않습니다. 입력칸과 터미널 검색창에
포커스가 있으면 동작하지 않습니다. `Ctrl+1`~`Ctrl+8`은 왼쪽 영역의 첫 탭부터 오른쪽으로, 위아래로 나눈 곳은 위에서
아래로 셉니다. 탭을 끌어 옮기면 번호도 새 위치를 따릅니다.

새 설정이나 기본값 복원 후에는 `Ctrl+₩`가 터미널로 전달됩니다(SIGQUIT). 이전 기본값인 `Ctrl+₩`도 저장된 경우에는 그대로 유지합니다.
Settings → Terminal에서 세 단축키를 각각 바꾸거나 해제할 수 있습니다. Vim·tmux에서 `Alt+₩` 등을 쓰려면 해당 키를 해제하세요.
저장된 키와 해제 상태가 새 기본값보다 우선합니다. 설정 파일에 같은 키를 여러 번 지정하면 오른쪽 분할, 합치기, 아래 분할 순으로 첫 동작만 유지합니다.

The split button in the tab strip offers right, down, and join. A new pane is empty; drag a tab header
to move a session there. Splitting, moving, and joining change only the layout and keep every
connection.

Split side by side into up to 4 columns and vertically into up to 2 rows, for up to 8 panes including
empty ones. You can split just some rows or columns. Reaching one limit leaves the other direction
available if there is room. Halving the active pane requires at least 240×200 logical pixels per pane
plus 6 for each divider. The menu explains any limit or lack of space. Shrinking the window keeps
sessions open.

A pane folds when its last tab leaves. Typing, pasting, saved commands, Files, and AI capture use only the tab
of the outlined active pane. The layout is not restored on the next start; the tabs return in one pane.

The app takes all three shortcuts in full-screen programs such as Vim and tmux as well, and does not send
them to the remote side. They do nothing in text fields and the terminal search box.
`Ctrl+1` to `Ctrl+8` count from the first tab of the leftmost pane to the right, and from top to bottom
where panes are stacked. A dragged tab takes the number of its new place.

New or restored defaults pass `Ctrl+Backslash` to the terminal (SIGQUIT). Saved bindings, including the old
default `Ctrl+Backslash`, and disabled shortcuts take priority over new defaults. Change or turn off
any of the three in Settings → Terminal to use keys like `Alt+Backslash` in Vim or tmux. For duplicate
keys in a settings file, the first action wins in this order — split right, join, split down.

### 단축키 번호 변경 / Changed shortcut numbers

v0.4.1까지의 번호에서 다음이 바뀌었습니다. `Alt+1` … `Alt+4`는 그대로입니다. 특히 `Alt+8`은
이제 Multi Command가 아니라 선택한 터미널로 돌아갑니다.

The numbers changed from v0.4.1 as follows. `Alt+1` … `Alt+4` are unchanged. Note that `Alt+8`
now returns to the selected terminal instead of opening Multi Command.

| 대상 / Destination | 이전 / Before | 현재 / Now |
| --- | --- | --- |
| AI 채팅 / AI Chat | 없음 / none | `Alt+5` |
| Multi Command | `Alt+8` | `Alt+6` |
| Settings | `Alt+5` | `Alt+7` |
| 선택한 터미널 / Selected terminal | `Alt+6` | `Alt+8` |
| 선택한 셸의 Files / Files of the selected shell | `Alt+7` | `Alt+9` |

Vim·less·tmux가 대체 화면을 쓰는 동안에도 탭 이동(`Ctrl+1`~`Ctrl+9`)과 설정된 분할·합치기는 앱이 처리합니다. 터미널에 포커스가 있으면 `Alt+숫자`는 해당 프로그램으로 전달됩니다.

On the alternate screen, Sutty still handles tab selection (`Ctrl+1` through `Ctrl+9`) and configured split and join keys. A focused terminal sends `Alt+number` to the program.

상단 `+` 버튼과 `Ctrl+T`는 동일한 메뉴를 엽니다. 기본 강조 항목은 **New SSH
connection**이며, **Open saved host**, **Local PowerShell**, **Local CMD**, **Import hosts**를 함께
제공합니다.

The top `+` button and `Ctrl+T` open the same menu. **New SSH connection** is the default
emphasized action, followed by **Open saved host**, **Local PowerShell**, **Local CMD**, and **Import hosts**.

`Ctrl+N`, `Ctrl+W`, `Ctrl+R`은 셸이 쓰는 키라서 그대로 터미널로 전달되고, 앱 동작에는 `Shift`를 함께
누릅니다. `Ctrl+Shift+N`은 `+` 메뉴의 **New SSH connection**, `Ctrl+Shift+R`은 탭의 **재연결** 버튼과
같습니다. Vim·tmux 같은 전체 화면 프로그램에서는 세 키 모두 그 프로그램으로 전달됩니다. Settings나
Multi Command가 탭을 가리고 있으면 `Ctrl+Shift+W`와 `Ctrl+Shift+R`은 동작하지 않습니다. 분할·합치기에
같은 키를 지정했다면 그 설정이 우선합니다.

`Ctrl+N`, `Ctrl+W`, and `Ctrl+R` are shell keys and still reach the terminal; the app actions add
`Shift`. `Ctrl+Shift+N` matches **New SSH connection** in the `+` menu and `Ctrl+Shift+R` matches a
tab's **Reconnect** button. Full-screen programs such as Vim and tmux receive all three keys. While
Settings or Multi Command covers the tabs, `Ctrl+Shift+W` and `Ctrl+Shift+R` do nothing. A split or
join shortcut set to the same key takes priority.

새로 시작하면 PowerShell을 열고 마지막 탭을 닫으면 셸을 새로 열지 않고 Home으로 돌아갑니다. Home·Hosts·
Transfers·Commands는 넓은 창에서 오른쪽, 논리 픽셀 1100 미만 창에서 아래 패널에 엽니다.
SSH Files·Commands·Tunnels도 좁은 화면에서는 아래에 배치하며 터미널은 계속 보입니다.
Settings는 전체 페이지로 셸을 가리지만 세션은 계속 실행됩니다. `Alt+8`로 설정을 나와
터미널로 돌아갑니다. 셸 탭을 바꿔도 선택한 보조 패널은 유지됩니다. 작업 공간 복원은 각 로컬 탭의 PowerShell/CMD 선택을 기억합니다.

A fresh start opens PowerShell, and closing the last tab returns to Home without starting a shell.
Home/Hosts/Transfers/Commands open on the right in wide windows and below the terminal under
1100 logical pixels. SSH Files/Commands/Tunnels also move below the terminal in narrow layouts.
Settings covers the shell as a full page while sessions keep running; `Alt+8` returns to the
terminal. Switching shell tabs preserves the selected supporting pane. Workspace restoration preserves each local tab's PowerShell/CMD choice.

선택 영역이 UTF-16 코드 단위 4,194,304개를 초과하면 기존 클립보드를 유지하고 선택 범위를 줄이도록 안내합니다.
터미널에서 복사가 실제로 클립보드에 기록되면 ‘복사되었습니다.’ 말풍선이 서서히 나타나 약 1초 표시된 뒤 사라집니다.
화면 복사 버튼은 ‘현재 화면이 모두 복사되었습니다.’로 안내합니다. 말풍선 글자는 터미널 글자 크기보다 항상 2 작습니다.
정상 붙여넣기, 빈 선택, 복사 실패에는 표시하지 않습니다. 키를 길게 눌러도 복사와 붙여넣기는 한 번만
동작하며 Enter를 따로 보내지 않습니다. Vim이나 tmux처럼 마우스를 직접 쓰는 프로그램에서는
클릭, 드래그와 우클릭이 그 프로그램으로 전달됩니다. `Shift`를 누르면 터미널에서 선택하고 복사합니다.

일반·bracketed paste 모두 원문 한도는 UTF-16 코드 단위 4,194,304개입니다. 브리지는 제어문자 12개를 추가로 허용합니다. 확인을 꺼도 한도를 넘으면 전송 전에 커서 위치의 같은 말풍선으로 약 4초 안내하며 일부만 보내지 않습니다.

터미널에 붙여넣을 내용이 10줄 이상이거나 1,000자 이상이면 줄 수와 글자 수를 보여주고 예/아니요를
묻습니다. 내용은 **내용 보기**를 눌렀을 때만 읽기 전용으로 표시합니다. 기본 선택은 ‘아니요’이며, 답하기
전에 탭을 바꾸거나 다시 연결하면 붙여넣지 않습니다. 기준과 사용 여부는 Settings → Terminal에서
바꿉니다. Commands 입력창은 바로 실행되지 않으므로 묻지 않습니다.

Selections over 4,194,304 UTF-16 code units leave the clipboard unchanged and prompt you to select less text.
A “Copied.” bubble appears for about one second once a terminal copy has really reached the
clipboard; it is not shown for a paste, an empty selection, or a failure. A held key copies or
pastes once, and no Enter is sent. Programs that read the mouse themselves, such as Vim or tmux,
keep clicks, drags and the right click; hold `Shift` to select and copy in the terminal instead.

Both normal and bracketed paste accept up to 4,194,304 UTF-16 code units of clipboard text. The bridge reserves 12 more units for framing. Larger pastes show the same bubble at the cursor for about four seconds and send nothing, even with confirmation disabled.

Pasting at least 10 lines or 1,000 characters into a terminal first shows the line and character
counts and asks Yes or No. The text appears, read-only, only after **Show text**. No is the default,
and switching tabs or reconnecting before answering discards the paste. Change the limits or turn
the question off in Settings → Terminal. The Commands input does not ask, because pasting there
runs nothing.

`CONPTY` / `PTY` 크기 옆의 클립보드 아이콘은 **현재 화면 텍스트 복사**입니다. 활성 터미널에서
지금 보이는 영역을 프롬프트와 입력한 명령까지 일반 텍스트로 복사합니다. 화면 밖 스크롤백은 제외하고,
스크롤을 올렸다면 보고 있는 위치를 복사합니다. SGR 8로 숨긴 셀은 표시 폭만큼 공백으로 바꿉니다. 빈 화면이면 안내만 표시하고 클립보드를 바꾸지 않습니다.
`Ctrl+Insert`의 선택 영역 복사와는 별도 동작입니다. 테마는 Settings → Appearance의 [96개 팔레트](THEMES.md)에서 고릅니다.

The clipboard icon beside `CONPTY` / `PTY` dimensions is **Copy visible screen text**. It copies
what the active terminal shows right now as plain text, including prompts and typed commands. Spaces replace SGR 8 hidden cells at their displayed width.
Scrollback outside the view is left out, and a scrolled-back view copies the rows being read. A
blank screen only shows a notice and leaves the clipboard unchanged. `Ctrl+Insert` continues to copy
the selection. Choose among [96 palettes](THEMES.md) in Settings → Appearance.

`Alt+1` … `Alt+9`는 문자 키 위의 상단 숫자열을 사용합니다. 숫자 키패드의 숫자는 이
단축키에 포함되지 않습니다. `Alt+9`는 SSH에서는 같은 세션의 Files, PowerShell/CMD에서는
프롬프트가 알린 현재 로컬 폴더를 엽니다. 선택한 셸이나 경로가 없으면 로컬 홈만 열며 다른 서버를 대신 선택하지 않습니다. `Alt+8`은 선택한 터미널로 돌아갑니다. 빈 분할 영역에서는 Files가 열린 채로 유지됩니다.

`Alt+1` … `Alt+9` use the top number row above the letter keys; numeric-keypad digits are not
included. `Alt+9` opens the same SSH session's Files or the current local directory reported by
a PowerShell/CMD prompt. Without a selected shell or known path, Files opens the local home folder and never chooses another server. `Alt+8` returns to a selected terminal and leaves Files open in an empty pane.

사용자에게 보이는 이름은 **Commands**입니다. 기존 설정과 작업 공간 복원 호환성을 위해
내부 저장값 `Repl`은 유지되며, 사용자가 변경할 필요는 없습니다. Commands에서 현재 줄이
Bash의 `\` 또는 PowerShell의 backtick으로 끝나면 Enter는 명령을 보내지 않고 다음 줄을
추가합니다. Terminal은 Tab과 방향키를 원격 PTY에 그대로 전달합니다.

The visible product label is **Commands**. Its internal persisted value remains `Repl` so existing
settings and restored workspaces remain compatible; users do not need to change it. In Commands,
Enter adds another line instead of executing when the current line ends in Bash `\` or a PowerShell
backtick. Terminal sends Tab and arrow keys directly to the remote PTY, preserving remote-shell
completion.
