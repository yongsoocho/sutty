# Sutty 0.6.0 GUI 리뷰 · 2026-12-24~25 KST

**배포 전에는 화면 복사 두 건과 Hosts 검색 포커스를 먼저 수정하는 것을 권장한다.** 화면에 보이지 않는 문자가 복사되고, 분할 창에서 먼저 요청한 복사가 나중 값을 덮을 수 있다. Hosts를 열어도 입력 포커스가 터미널에 남는 경우도 확인했다. 세 문제 모두 `main`에서 재현했다.

[12월 24~25일 변경 11개 커밋·55개 파일](https://github.com/yongsoocho/sutty/compare/1ed9842...65d6bbb)을 검토했다. 현재 작업 폴더, 병합된 코드, 검토 중인 PR은 구분했다. 우선순위와 수정안은 이번 리뷰의 제안이다.

| 대상 | 기준 | 판정 |
| --- | --- | --- |
| 병합본 | [main · 65d6bbb](https://github.com/yongsoocho/sutty/commit/65d6bbb) | 기본 검증 기준. 최대 4영역. 로컬 Files와 전송 메뉴 수정 포함 |
| 현재 작업 폴더 | `codex/filter-app-themes` · `87b5e7e` 및 미커밋된 Root의 `KeyboardAcceleratorPlacementMode="Hidden"` | 테마 필터와 자동 툴팁 억제는 병합본과 동일. [#128](https://github.com/yongsoocho/sutty/pull/128)과 [#129](https://github.com/yongsoocho/sutty/pull/129)의 수정은 빠져 있음 |
| 분할 확장 | [PR #133 · 1042250](https://github.com/yongsoocho/sutty/pull/133) | `main`에 해당 PR 변경을 적용해 비교. GitHub의 변경 파일 6개와 로컬 패치의 변경 구간이 일치함. 최대 4열 × 2행 |

## 우선 수정할 문제

### P1 · 1. 화면 복사에 숨김 텍스트가 포함된다

- **재현** 일반 버퍼와 대체 버퍼에 SGR 8로 가린 합성 문자열 `DEMO`만 출력하고 상단 화면 복사를 요청한다. 두 버퍼 모두 기존 값이 `DEMO`로 바뀌었다. Edge에서도 `left\x1b[8m한글\x1b[28mright`가 `left한글right`로 복사됐다.
- **영향** 눈으로 확인할 수 없는 내용이 문서나 다른 세션에 붙여넣어질 수 있다. [#119 재리뷰 1번](https://github.com/yongsoocho/sutty/pull/119#pullrequestreview-6489682080)이 병합본에 남아 있다.
- **수정 및 통과 기준** [visibleText() 127행](https://github.com/yongsoocho/sutty/blob/65d6bbb/src/sutty.UI/Assets/Terminal/sutty-output-capture.js#L122-L131)에서 화면 복사에 한해 숨김 셀을 표시 폭만큼 공백으로 바꾼다. 한글 두 글자 자리에는 공백 4칸이 남고, 숨김뿐인 화면은 기존 클립보드를 유지해야 한다. 기록과 선택 복사는 분리한다.

### P1 · 2. 분할 창에서 A의 재시도가 B의 복사를 덮어쓴다

- **재현** A와 B를 동시에 표시한다. A의 첫 클립보드 쓰기만 실패하도록 테스트 대역을 설정하고 A에서 화면 복사를 시작한다. 재시도 전에 B를 활성화해 복사한다. 실제 처리 순서는 **A 쓰기 실패 → B 성공 → A 재시도 성공**이었다. 최종 값이 A로 돌아왔다. `main`에서 2회, 현재 브랜치에서 1회 확인했다.
- **원인** [활성 탭 전환](https://github.com/yongsoocho/sutty/blob/65d6bbb/src/sutty.UI/Views/MainWindow.xaml.cs#L4297-L4304) 시 [SetPasteActive(false)](https://github.com/yongsoocho/sutty/blob/65d6bbb/src/sutty.UI/Controls/TerminalRendererControl.cs#L64-L68)는 붙여넣기만 취소한다. 분할 상태에서 A는 계속 표시돼 `Unloaded`가 오지 않는다. [기존 재시도](https://github.com/yongsoocho/sutty/blob/65d6bbb/src/sutty.UI/Helpers/ClipboardHelper.cs#L19-L29)가 그대로 진행된다.
- **수정 및 통과 기준** 비활성화 즉시 [CancelOutputCopy()](https://github.com/yongsoocho/sutty/blob/65d6bbb/src/sutty.UI/Controls/TerminalRendererControl.cs#L434-L442)로 요청 ID와 재시도를 함께 취소한다. A→B 및 A→B→A에서도 마지막으로 성공한 B 값이 남아야 한다. 실제 Windows 클립보드 점유는 모의했다. [#119 재리뷰 2번](https://github.com/yongsoocho/sutty/pull/119#pullrequestreview-6489682080)의 우려를 앱 내부에서 재현한 결과다.

### P1 · 3. Alt+2로 Hosts를 열어도 검색창에 포커스가 가지 않는다

- **재현** 로컬 터미널에 포커스가 있을 때 Hosts 열기와 닫기를 반복한다. 전면 창에서 `main` 3회, #133 3회 모두 열린 뒤 약 490ms 시점의 XAML 포커스가 기존 WebView2에 남았다. 검색어를 바로 입력하면 셸 쪽으로 갈 위험이 있다. 실제 키를 전송하지는 않았다.
- **원인 확인** [한 번 예약한 콜백](https://github.com/yongsoocho/sutty/blob/65d6bbb/src/sutty.UI/Views/MainWindow.xaml.cs#L2454-L2461)이 [FocusSearch()](https://github.com/yongsoocho/sutty/blob/65d6bbb/src/sutty.UI/Views/HostListPanel.xaml.cs#L372)를 호출할 때 `SearchBox.IsLoaded=false`, `Focus()=false`였다. 별도 대조 실행에서 로드 후 같은 메서드를 호출하자 둘 다 `true`가 되고 검색 TextBox로 이동했다. 이 경로는 이번 이틀 전부터 존재한다.
- **수정 및 통과 기준** 검색창이 준비되면 한 번만 포커스를 요청한다. 그 사이 닫거나 다른 패널로 옮겼으면 취소한다. 처음 열기, 재열기, 빠른 패널 전환을 구분하고 첫 글자가 검색창에만 들어가는지 확인한다.

## 추가로 재현한 문제

### P2 · 4. 4열의 오른쪽 위 탭과 조작 버튼이 잘린다

150% 배율에서 좌우로 2등분한 뒤 양쪽을 각각 좌우로 나누고 각 열에 탭을 하나씩 둔다. #133에서는 각 열을 다시 위아래로 나눴다. 두 버전에서 같은 현상이 발생했다.

| 오른쪽 위 영역 폭 | 탭 바 실측 폭 | 관측 결과 |
| --- | --- | --- |
| 310 DIP | 132 DIP | 선택 탭의 제목과 닫기 버튼이 보이지 않는다. [8영역 화면](images/gui-review-2026-12-25/pr133-4x2-wide.png) |
| 242 DIP | 64 DIP | 왼쪽 화살표만 남고 새 탭과 분할 버튼도 사라진다. [main 4열](images/gui-review-2026-12-25/main-4x1.png) · [PR 4열 × 2행](images/gui-review-2026-12-25/pr133-4x2.png) |

[오른쪽 위 탭 바 여백 계산](https://github.com/yongsoocho/sutty/blob/65d6bbb/src/sutty.UI/Views/MainWindow.TitleBar.cs#L58-L85)이 창 제목 버튼에 170 DIP를 예약하고, [탭 바](https://github.com/yongsoocho/sutty/blob/65d6bbb/src/sutty.UI/Views/PaneView.xaml#L28-L39)는 왼쪽에 8 DIP를 더 쓴다. 폭 242 DIP에서 분할 버튼의 시작 위치는 영역 왼쪽 기준 107 DIP였다. 탭 바가 차지하는 8~72 DIP 바깥이다.

**권장** 창 버튼의 클릭 영역은 유지한다. 공간이 부족할 때 이 영역의 탭 바를 제목 표시줄 아래로 옮기거나 탭 선택·닫기·추가·분할을 모은 메뉴를 제공한다. 240~310 DIP에서 선택한 탭 식별과 모든 조작이 가능해야 한다. 8영역을 4영역으로 줄여도 4열이면 재현된다.

### P2 · 5. 빈 영역에서도 AI 캡처 버튼이 활성화된다

A와 B를 한 번씩 캡처한 뒤 빈 분할 영역을 선택했다. 활성 탭과 붙여넣기 대상은 사라졌지만 [캡처 버튼](https://github.com/yongsoocho/sutty/blob/65d6bbb/src/sutty.UI/Views/AssistantPanel.xaml.cs#L295-L305)은 활성 상태였다. 누르면 터미널을 열라는 오류가 뜬다. [한국어 화면](images/gui-review-2026-12-25/empty-ai.png)과 영어 UI에서 확인했다. 첨부는 2개 그대로였고 이전 세션이 대신 캡처되지 않았다.

[기획 #121](https://github.com/yongsoocho/sutty/issues/121)에 맞춰 캡처 가능한 활성 탭이 있을 때만 버튼을 켠다. 탭을 선택하면 첨부와 초안을 보존하고 즉시 다시 켜져야 한다. 비동기 완료 시의 기존 대상 재검사는 유지한다.

### P2 · 6. 붙여넣기 크기가 상한에 가까우면 입력이 조용히 사라진다

Edge에서 bracketed paste를 켜고 ASCII 합성 문자열을 렌더러에 전달했다. [앱의 원문 한도](https://github.com/yongsoocho/sutty/blob/65d6bbb/src/sutty.UI/Helpers/TerminalPaste.cs#L69-L88)까지 허용한 뒤 xterm이 앞뒤 제어 문자를 덧붙인다. [입력 메시지 생성](https://github.com/yongsoocho/sutty/blob/65d6bbb/src/sutty.UI/Assets/Terminal/sutty-terminal.js#L627-L631)에서 다시 같은 한도를 적용해 초과분이 있는 요청 전체가 사라졌다.

| 원문 길이 · UTF-16 단위 | xterm 출력 길이 | 앱에 전달된 입력 메시지 |
| ---: | ---: | ---: |
| 4,194,292 | 4,194,304 | 1개 |
| 4,194,293 | 4,194,305 | 0개 |
| 4,194,304 | 4,194,316 | 0개 |

제어 문자까지 고려해 경계값을 맞춘다. 보낼 수 없는 크기는 확인창 전에 이유를 안내하고 일부만 잘라 보내지 않는다. [#119에서 이미 제기된 한도 문제](https://github.com/yongsoocho/sutty/pull/119#pullrequestreview-6489682080)로, 이번 실행은 브리지의 입력 메시지 생성까지 확인했다.

## 기획과 리뷰 반영 여부

확인한 이슈·PR·리뷰 안에서 소유자 결정과 직접 배치되는 별도 기능 추가는 찾지 못했다. 아래는 의견이 갈렸거나 후속 결정을 구분해야 하는 항목이다.

| 항목 | 근거와 판단 |
| --- | --- |
| 복사 정책 | [#119의 확정 요청](https://github.com/yongsoocho/sutty/pull/119)대로 화면에 보이는 프롬프트와 명령도 복사한다. 빈 화면의 예문 대체는 제거됐다. **후속 재리뷰의 숨김 셀 처리, 대상 전환 시 복사 취소, 두 브리지 테스트의 CI 편입은 미반영**이다. |
| 창 전체 탭 번호 | [#125 본문](https://github.com/yongsoocho/sutty/pull/125)은 활성 영역 기준이라는 초기 리뷰와 달리 작성자 요청으로 창 전체를 센다고 명시한다. [#132의 보존 조건](https://github.com/yongsoocho/sutty/issues/132)과도 일치한다. `Ctrl+9`는 마지막 탭이다. [사이트 안내](../site/guide.html#L198)의 9번째 탭 설명과 [단축키 문서](KEYBOARD_SHORTCUTS.md#L85)의 대체 화면 설명은 수정이 필요하다. Edge의 대체 화면에서 `Ctrl+9`는 앱에 `selectTab(9)`을 보냈다. |
| 4영역과 8영역 | [소유자의 후속 결정](https://github.com/yongsoocho/sutty/issues/121#issuecomment-8037833352)은 4열 × 2행, 최소 240 × 200이다. #133이 이를 담당한다. [#131](https://github.com/yongsoocho/sutty/issues/131)의 좌우 `Alt+₩`, 상하 `Alt+Shift+₩`와 기존 설정 이전은 별도 미완료 범위다. 현재 기본값은 좌우 `Ctrl+₩`, 상하는 메뉴, 병합은 `Ctrl+Shift+₩`다. |
| 더블·세 번 클릭 | [#124](https://github.com/yongsoocho/sutty/issues/124)의 두 번째 버튼 해제 즉시 복사 동작을 보존한다. [#126 리뷰](https://github.com/yongsoocho/sutty/pull/126)에서 세 번 클릭 시 단어와 줄 두 요청을 허용 가능한 부작용으로 다뤘다. Windows 클립보드 기록에 중간 단어가 남을 수 있다. 지연을 추가해 단어 복사를 늦추는 변경은 별도 결정이 필요하다. |
| AI 디자인 | [#115](https://github.com/yongsoocho/sutty/issues/115)의 탭 구조와 활성 화면 1회 첨부를 유지했다. [#117](https://github.com/yongsoocho/sutty/pull/117)에서 키 보관 안내를 접고 코드와 일반 문장을 별도 요소로 표시해 이어서 선택하기 어려워졌다. PR에 명시된 디자인 선택이다. 두 선택의 개별 승인 기록은 확인하지 못했다. 전송·인증 정책이 바뀌었다는 근거는 없다. |
| 빈 영역에서 Files | `Alt+9`는 로컬 홈 탐색기를 열고 다른 세션에 연결하지 않았다. 이때 `Alt+8`은 선택한 탭이 없어 패널을 닫지 않았다. [일상 작업 가이드](DAILY_WORKFLOW.md#L25)는 로컬 홈을, [단축키 표 아래 설명](KEYBOARD_SHORTCUTS.md#L142)은 안내를 명시한다. 빈 영역에서 로컬 홈을 허용할지와 복귀 동작을 명시하면 된다. |
| CI 실행 범위 | [#122](https://github.com/yongsoocho/sutty/pull/122)의 중복 실행 제거와 선택 통합 작업 수동화는 PR에 명시됐다. 별개로 [Windows 필터](../.github/workflows/ci.yml#L263)와 [TUI 필터](../.github/workflows/ci.yml#L77)가 모두 [화면 복사](../tests/terminal-output/browser-bridge.test.cjs#L371)와 [Insert·Ctrl+Shift](../tests/terminal-output/browser-bridge.test.cjs#L926) 테스트를 제외한다. 로컬에서는 두 건 모두 통과했다. |

## 통과한 동작과 남은 검증

| 범위 | 확인 결과 |
| --- | --- |
| 설정과 테마 | [#130](https://github.com/yongsoocho/sutty/pull/130)의 Dark 46개, Light 20개로 분리됐다. 해당 기본 테마가 맨 위에 오고 나머지는 이름순이다. 설정 재진입 후 선택 유지, 터미널 팔레트 67개와 선택 인덱스 유지 확인. [Light 화면](images/gui-review-2026-12-25/light-theme.png) |
| 탐색과 Files | `Alt+1~7`에 대응하는 열기·닫기 동작과 Root의 자동 단축키 표시 억제를 확인했다. Hosts의 **검색 포커스**는 별도 실패다. 로컬 `Alt+9` 무반응과 전송 재선택 후 파일 영역 소실은 작업 폴더에서만 재현했다. `main`은 같은 패널을 유지했고 두 탭 전환 시 B→A→B로 각자의 시험 폴더를 표시했다. |
| 복사와 붙여넣기 | Edge에서 더블·세 번 클릭, 단어 확장, 일반·사각 드래그, 검색 중 키 처리와 빈 화면 복사 테스트가 통과했다. 9/10줄, 999/1,000자와 확인 끄기 경계를 자체 테스트로 확인했다. 1,000자 시 WinUI에서 미리보기가 접히고 ‘아니요’에 포커스가 있었다. 대상 전환 시 창이 닫히고 승인 결과는 거짓이었다. |
| AI | 두 분할에서 각각 한 번 캡처해 첨부 수가 1→2로 증가했다. 두 PNG의 표식이 각 활성 세션과 일치했다. 설정 버튼을 거쳐 복귀한 뒤 선택 세션이 유지됐다. 실제 공급자에 전송하지 않았다. |
| 분할 방향과 병합 | #133에서 열 우선과 행 우선 모두 8영역을 만들었다. 4열에서 5열만 거절하고, 2행에서 3행만 거절했다. 두 순서 모두 7회 병합으로 한 영역에 복귀했다. 열 우선에서는 추가 병합도 무동작이었다. 탭과 렌더러 8개가 보존됐고 테스트 세션이 다시 열리지 않았다. |
| 분할 포커스와 이동 | #133의 행 우선 배치에서 8개 탭을 차례로 선택해 분할 거절 후 확인한 8회 모두 활성 영역·테두리·WebView2 포커스가 일치했다. 병합 후 8탭을 유지한 채 두 영역 사이 4회 왕복 이동과 자동 접기를 확인했다. 열 우선에서는 취소 후 원위치도 확인했다. **모두 앱 내부 이벤트 경로의 표본**이다. 실제 마우스 드래그와 첫 키 전달을 판정할 근거는 부족하다. |

### 검사 방법과 한계

- Windows x64, .NET SDK 10.0.400, Debug, 화면 배율 150%에서 검증했다. `main`의 잠금 복원과 솔루션 빌드는 경고·오류 0건이다. Setting, Terminal, Command, Sftp, Core.Security 자체 테스트 5종과 #133의 Terminal 자체 테스트가 통과했다.
- PowerShell·CMD의 실제 ConPTY 출력 재생을 포함한 Node·Edge 테스트는 **43건 통과, 0건 실패, 1건 건너뜀**이다. 건너뛴 항목은 Vim·tmux 통합 테스트다. 위 6건의 추가 재현은 이 통과 수에 포함하지 않았다.
- 별도 프로세스에서 창 소유 PID를 검증하고 테스트용 설정·WebView2 저장소를 사용했다. 실제 WinUI·WebView2를 띄운 복사본에서 UI 핸들러와 컨트롤을 호출했다. 셸은 서로 다른 표식과 경로가 있는 테스트 대역으로, 클립보드 쓰기는 메모리 대역으로 대체했다. 기존 세션, 사용자 클립보드와 설정은 그대로 유지했다.
- 첨부 화면은 WinUI의 `RenderTargetBitmap` 결과다. 별도 합성되는 WebView2 본문과 Windows 창 버튼은 포함되지 않는다. 큰 회색 부분은 캡처 방식의 한계다. AI 첨부는 WebView2의 PNG를 직접 확인했다.
- 실제 키보드·IME, 네이티브 드래그, 간헐적 `Alt+1` 툴팁의 장시간 재현, 실서버 SSH·Bastion·Telnet 및 진행 중인 SFTP 전송, 장기 성능, MSIX 설치·업그레이드는 미검증이다. [#133의 전면 창 첫 입력 검증](https://github.com/yongsoocho/sutty/pull/133#pullrequestreview-6498878445)과 [#134의 16세션 동시 연결](https://github.com/yongsoocho/sutty/issues/134)은 별도 과제로 남긴다.

## 고도화 제안

1. **회귀 테스트가 빠지지 않게 한다.** Windows Edge 작업에서 필수 시나리오가 실제 실행됐는지 이름과 건수로 확인한다. 숨김 셀, 클립보드 재시도 중 대상 변경, Hosts 로드 전후 포커스를 첫 추가 대상으로 삼는다.
2. **좁은 화면에서 대상을 명확히 표시한다.** 탭 조작을 복구한 뒤, AI 첨부 미리보기에 캡처한 탭의 짧은 이름을 로컬 표시로만 붙인다. 세션 전환 뒤에도 출처를 구별할 수 있어야 하며 전송 데이터에는 추가하지 않는다. 영문 기본 폭에서 잘리는 모델 이름은 툴팁으로 전체를 확인할 수 있게 한다.
3. **Dark와 Light의 마지막 선택을 따로 기억한다.** 현재는 설정을 다시 열면 선택이 유지되지만 모드를 왕복하면 각 기본값으로 돌아간다. 기존 동작이므로 별도 UX 개선으로 다룬다. 터미널 팔레트는 계속 독립적으로 유지한다.
