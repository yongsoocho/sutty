# 터미널 첫 입력, 화면 초기화, 사전 검사 구현 및 검증

2027-01-02 KST · Standard · 목표 버전 미정 · [#438](https://github.com/yongsoocho/sutty/pull/438) **Draft 구현 및 자동 검사 완료 · 병합과 실기 QA 대기**

[공통 기획](../PRODUCT_SPEC.md) R05·R06·R17 · [결정 이력](../PLANNING_HISTORY.md) · [#434의 승인 항목 2~4](https://github.com/yongsoocho/sutty/pull/434) · [#437 병합 기준 4e13130](https://github.com/yongsoocho/sutty/commit/4e1313090037ce42488572337f2a6c088324f7ef)

각 작업에서 재현 테스트를 먼저 만들고 수정 후 다시 실행했다. 아래 순서로 커밋을 분리했으며 [S01·S02](../ui/screens/main-terminal/README.md) 배치와 단축키, 기본값은 유지했다. [4절](#verification)에 결과와 남은 실기 확인을 구분해 기록했다.

| 작업 | 사용자에게 보이는 결과 | 구현 범위 |
| --- | --- | --- |
| [#424](#issue-424) | 처음 연 탭에 바로 친 `ip`가 한 번 남는다 | Windows 입력 대상, 화면과 셸의 준비 시점 |
| [#428](#issue-428) | 재연결하면 커서와 색이 돌아오고 새 셸의 제어도 동작한다 | Windows 터미널 페이지의 기존 초기화 경로 |
| [#423](#issue-423) | 기존 추천은 그대로 두고 잘못 작성한 새 사전 행을 생성 단계에서 거부한다 | 공통 사전 생성기, 작성 규칙과 테스트 |
| [검증](#verification) | 구현자가 시험한 항목과 실기 확인이 남은 항목을 구분한다 | 회귀 검사와 결과 기록 |
| [Codex 프롬프트](#prompts) | 구현에 사용한 지시를 보존한다 | 각 작업의 범위와 제출 기준 |

[기준 커밋](https://github.com/yongsoocho/sutty/commit/4e1313090037ce42488572337f2a6c088324f7ef)에 들어간 #422의 지연 출력 처리와 #425·#426·파이프 추천은 회귀 검사 대상으로만 다룬다. 아래 관측은 수정 전 기준이다. 실제 Windows 앱과 원격 재접속을 이번 기획 단계에서 시험하지 않았다.

<a id="issue-424"></a>

## 1. [#424](https://github.com/yongsoocho/sutty/issues/424) 처음 선택한 탭의 첫 글자 보존

**R05 · TERM-003 · S01 우선, S02 회귀 확인**

로컬 탭 두 개를 복원한다. 첫 번째 탭에서 `Ctrl+2`를 눌러 두 번째 CMD 탭을 처음 선택하고 로딩 중 `i`, 약 100ms 뒤 `p`를 친다. Enter 없이 입력줄을 확인한다. 이슈에서는 `p`만 남았고 재선택 때는 `ip`가 남았다. 100ms는 재현에 사용한 간격이다. 준비 여부는 이벤트로 판정한다.

### 입력 경로

1. `MainWindow.xaml.cs`의 `SelectTabWithShortcut`과 `MainWindow.Panes.cs`의 `FocusActivePane`에서 선택한 탭·분할과 실제 입력 대상을 확인한다. 같은 분할의 다른 탭도 `AllowsFocus`가 참일 수 있으므로 이 값만으로 대상을 정하지 않는다.
2. 수정 전에는 `FocusTerminal`이 준비 전에도 웹 화면에 포커스를 넘길 수 있었고 `Control_CharacterReceived`는 `_rendererReady`가 거짓이면 반환했다. 이제 `TerminalRendererControl`이 선택된 탭의 키보드를 유지하고 `TerminalHandoffInput`이 이번 셸 시작에만 속하는 인쇄 문자를 모은다. 기존 [#172](https://github.com/yongsoocho/sutty/issues/172)의 준비 후 짧은 포커스 인계는 보존한다.
3. `LocalTerminalView.xaml.cs`와 `SessionView.xaml.cs`의 `SendTerminalBytesAsync`는 `TerminalState.Open` 전에는 전송하지 않는다. 화면의 `ready`와 같은 셸의 `Open`을 모두 확인한다. 이미 열린 셸의 현재 상태와 나중에 도착하는 상태 변경을 모두 처리한다. RUNNING 표시, 로고가 사라지는 시점, 추천 ON 여부는 전송 조건으로 쓰지 않는다.

### 한 번만 보내는 규칙

| 상황 | 처리 |
| --- | --- |
| 입력 대상 확정, 화면 또는 셸 대기 | 해당 터미널 인스턴스와 이번 셸 시작에만 귀속되는 임시 메모리에 확정된 인쇄 문자만 보관한다. 전역 큐·파일·로그에 남기지 않는다. |
| 문자 조합 | `TerminalHandoffInput`의 문자 처리와 기존 인코딩 경로를 재사용한다. 한글 조합 중간값과 단독 서로게이트는 보내지 않는다. 완성된 문자, 공백, Shift·AltGr로 만든 인쇄 문자는 한 번만 전달한다. |
| Enter, Tab, Esc, Backspace, 제어 조합 등 | 준비 전에는 해당 키를 보관하거나 실행하지 않는다. 먼저 받은 인쇄 문자만 유지하고 준비될 때까지 뒤의 문자도 받지 않는다. `CharacterReceived`가 오지 않는 조합도 확인한다. 탭 전환 등 앱 단축키와 붙여넣기 확인은 원래 경로를 유지한다. |
| 화면·셸 모두 준비 | 같은 탭·분할·셸과 현재 포커스를 다시 확인한다. 보관분을 상태에서 한 번만 꺼내 기존 사용자 입력 경로로 순서대로 넘긴 뒤 화면에 포커스를 인계한다. 직후 일반 키가 앞지르지 않게 한다. 재호출이나 실패 시 자동 재전송하지 않는다. |
| 입력 대상 이탈, 패널·다른 탭 이동, 종료, 실패, 취소, 셸 교체 | 보관분·부분 문자·대기 상태를 폐기한다. 늦은 준비 통지가 포커스를 되찾거나 다른 연결에 문자를 전달하면 실패다. 같은 탭 내부의 정상 포커스 인계와 외부 이탈을 구분한다. |

고정 지연, 모든 탭 선로딩, 전역 키 가로채기, 입력을 붙여넣기나 명령 실행으로 바꾸는 우회는 사용하지 않는다. 일반 입력과 셸 응답·추천 수락을 같은 대기열에 넣지 않는다.

### 통과 기준

- 화면 먼저, 셸 먼저, 이미 열림, 중복 준비 통지를 각각 모의한다. 준비 전 전송 0회, 준비 후 `ip`가 순서대로 한 번만 도착하고 다음 `q`까지 결과가 `ipq`여야 한다.
- 준비 전 `ls` → Enter → `cd`는 `ls`만 남고 줄바꿈과 실행은 0회다. 제어 조합으로도 반복한다. 준비가 끝난 뒤의 Enter·Tab·Backspace는 원래 설정대로 작동한다.
- 같은 이름의 탭 A·B, 분할 전환, 패널 입력창, 닫기, 시작 실패, 연결 교체를 각각 시험한다. 이탈 후 늦은 통지를 보내도 A와 B 모두 폐기된 문자 수신 0회, 현재 입력창의 포커스 유지가 기준이다.
- `TerminalHandoffInputSelfTests.cs`에서 문자·취소·순서를 검사한다. Windows 실기에서는 첫 선택과 재선택, 자동완성 ON/OFF, 한글 조합, 빠른 영문, 선택 직후 패널 이동을 확인한다. 시험 창 소유 프로세스와 실제 포커스를 매 입력 직전에 확인한다.

<a id="issue-428"></a>

## 2. [#428](https://github.com/yongsoocho/sutty/issues/428) 새 셸의 커서·색 초기화

**R06·R17 · TERM-002·TERM-011 · S01·S02**

같은 페이지를 재사용할 때 이전 프로그램이 커서를 숨기거나 색을 바꾸고 종료하면 `terminal.reset()`과 `terminal.clear()` 뒤에도 그 상태가 남는다. 현재 커서가 숨겨져 있으면 추천을 표시하지 않는 규칙은 유지한다.

### 수정 전 관측과 통과 기준

#437 병합본의 실제 터미널 페이지에 합성 호스트 메시지를 넣었다. 각 조건은 별도 페이지에서 시작하고 한 조건 내의 초기화 전후에는 같은 페이지를 썼다. 정상 프롬프트에서 `df`에 ` -h`가 보이는 것을 먼저 확인했다. 초기화 뒤 같은 형식의 빈 프롬프트에서 `df`를 직접 입력하고 화면 반영과 그리기를 기다린 뒤 수락 키를 눌렀다.

| 이전 셸 | 새 셸 | 수정 전 커서·수락 | 수정 후 기대 |
| --- | --- | --- | --- |
| 보통 | 보통 | 보임, ` -h` 1회 | 동일 |
| 숨김 | 보통 | 숨김, 0회 | 보임, ` -h` 1회 |
| 숨김 | 명시적 표시 | 보임, ` -h` 1회 | 동일 |
| 보통 | 명시적 숨김 | 숨김, 0회 | 동일. 수락 키는 기본 입력 경로로 전달 |

위 네 조건 모두 초기화 전에 바꾼 전경색·배경색·팔레트 1번이 초기화 뒤에도 남았다. 테스트에서는 `CSI ?25l`과 `CSI ?25h`로 숨김·표시를, `OSC 10`, `OSC 11`, `OSC 4`로 색 변경을 모의한다. 색이 정말 바뀌었는지 먼저 확인한 뒤 초기화 전 사용자 테마의 기준값과 비교한다. 고정된 흰색·검은색을 기대값으로 삼지 않는다.

### 화면 재설정 경로

1. 새 셸 시작 시 `SessionView`와 `LocalTerminalView`의 `ResetTerminal` 호출을 확인한다. `TerminalRendererControl.SendNextWrite`는 출력 유실이 감지된 때에도 같은 `reset` 메시지를 보낸다. 두 경로 모두 한 곳에서 처리한다. 단순 연결 끊김, 탭 재선택, 포커스 이동, 정상 출력마다 화면을 초기화하지 않는다.
2. `sutty-terminal.js`의 `reset` 처리에서 기존 추천·복사·녹화·제목 정리와 화면 비우기를 유지한다. 초기화 직후, 안내 문구와 새 출력보다 먼저 로컬 화면에서만 커서 표시와 현재 테마의 전경·배경·팔레트를 한 번 복원한다. 사용자의 커서 모양·깜빡임 및 명암 설정을 보존한다. 비동기 쓰기라면 순서와 `writeComplete`의 원래 요청 ID를 지킨다.
3. 새 셸이 직접 숨기거나 색을 바꾸면 그 상태가 우선한다. `sutty-inline-suggestions.js`의 숨김·가시성·수락 검사와 #422의 대기 상태 초기화는 유지한다. 원격 전송, 셸 명령 삽입, 매번 커서를 강제 표시하는 타이머, 외부 렌더러 원본 수정은 피한다.

### 회귀 검사

- `browser-bridge.test.cjs`에 표의 네 경우와 자동완성 OFF, 다른 테마, 연속 초기화, 안내문이 있는 초기화, 초기화 직후 첫 출력에서 다시 숨김·색 변경을 추가한다. 커서 실제 표시, 화면 입력, 접미사, 키 전달 횟수와 초기화로 인한 추가 호스트 입력 0건을 함께 확인한다.
- 출력 유실로 화면을 재설정하면 이전 표시 신호도 유실됐을 수 있어 커서를 복원한다. 이후 프로그램의 숨김 명령은 그대로 처리한다. 끊긴 화면은 새 셸 시작 전까지 읽기·복사할 수 있어야 한다.
- `TerminalOutputQueueSelfTests.cs`의 유실·쓰기 순서와 기존 커서 모양, 복사, 녹화, 검색, 색 테스트를 유지한다. 같은 탭에서 실제 SSH 재접속과 출력 유실 복구를 각각 확인하고 모의 시험과 실기 결과를 구분한다.

<a id="issue-423"></a>

## 3. [#423](https://github.com/yongsoocho/sutty/issues/423) 사전에 앞쪽 옵션이 있는 금지 형태가 등록되는 문제

**R17 §5 P02 · TERM-011 · 공통 사전 생성 단계**

`autosuggest/build.cjs`의 `isNever`와 `neverForms`는 일정한 단어 위치나 문장 시작에서 금지 조합을 찾는다. 앞에 옵션을 넣으면 이 검사를 지나고, `change`는 파이프가 없으면 일찍 반환한다. 현재 원본의 일반 사전 1,702행은 기존 검사를 통과하며, 표의 금지 사례가 배포 사전에 들어 있다는 보고는 없다. 아래는 `compile`에 전달한 **메모리 내 사전 문자열**이다. 셸에서 실행하지 않는다.

| 합성 입력 예시 | 수정 전 조회 / 변경 | 기대 |
| --- | --- | --- |
| `systemctl --no-pager reboot` 및 같은 위치의 `poweroff`, `suspend` | 거부 / 통과 | 양쪽 거부 |
| `virsh --quiet shutdown {guest}` | 통과 / 통과 | 양쪽 거부 |
| `openstack --debug server reboot {name}` | 거부 / 통과 | 양쪽 거부 |
| `aws --profile demo ec2 stop-instances`, `az --debug vm stop` | 통과 / 통과 | 양쪽 거부 |
| `git --no-pager reset --hard` | 거부 / 통과 | 양쪽 거부 |
| `systemctl reboot` | 거부 / 거부 | 유지 |

### 생성기 검사와 경계

- `checkEntry`에서 조회·변경이 갈리기 전에 하위 명령 도구에만 공통 규칙을 적용한다. 우선 표의 여섯 도구와 기존 P02·금지 형태 검사에 명시된 동종 도구를 점검한다. 적용 목록과 이유를 `autosuggest/README.md`에 기록한다. 모든 명령의 첫 옵션을 금지하면 `df -h` 같은 일반 조회가 깨진다.
- 동작을 정하는 하위 명령 앞에 옵션이 오고 뒤에 다른 토큰이나 입력 자리표시가 남으면 거부한다. `expand` 뒤 고정 문자열만 보면 자리표시가 사라지므로 `entry.slot`도 확인한다. 옵션 하나로 끝나는 예외도 기존 금지 검사와 조회·변경 분류를 계속 통과해야 한다. 이름만 남겨 두는 `kubectl {subcommand}` 등은 보존한다.
- 옵션 하나로 끝나는 `aws --version`, `oci --version`, `ceph -s`, 정상 조회 `last -x reboot`, `virsh list --all`, `openstack server list`, 변경 분류의 `systemctl restart {unit}`을 보존한다. 일반 서비스 조작과 서버 전원 동작을 구분한다. 예를 들어 `systemctl --no-pager {unit}`은 고정 문자열에 옵션 하나만 남아도 뒤에 입력 자리가 있으므로 단일 옵션 예외에 포함하지 않는다.
- `az vm --debug stop`처럼 **하위 명령 사이**에 옵션이 끼는 형태는 이번 앞쪽 옵션 규칙으로 잡히지 않는다. 사전 리뷰에서 별도로 확인하고 한계로 기록한다. 임의의 옵션과 값을 지우는 범용 파서나 런타임 입력 차단·경고창은 추가하지 않는다.

### 통과 기준

- `autosuggest-dictionary.test.cjs`에서 위 음성 사례를 조회와 변경 각각에 넣는다. 거부 사유가 생성기에 남고 생성 대상 목록에서도 빠져야 한다. 양성 사례와 이름 보호, 하위 명령 뒤의 정상 옵션도 함께 검사한다.
- 현행 원본과 생성 자산의 변경은 예상하지 않는다. 변경 전후 같은 원본으로 만든 파일을 바이트 단위로 비교한다. 기준이 그대로라면 일반 항목 1,702행, 최초 표시 가능 1,682행, 이름 보호 19행, 미표시 1행과 별도 파이프 필터 6개가 유지된다. 수치를 제품에 하드코딩하지 않는다.
- 기존 항목이 빠지면 대상 도구와 규칙의 범위를 먼저 재검토한다. 통과를 위해 사전 행을 지우거나 P02를 약화하지 않는다.

<a id="verification"></a>

## 4. 구현 후 검증과 인계

### 수정 전후 결과

| 건 | 실패 재현 | 수정 후 확인 |
| --- | --- | --- |
| #424 · `215046a` | 준비 전 문자를 버리는 경로에서 첫 두 글자와 다음 키의 순서 검사가 실패했다. | 화면 먼저·셸 먼저·이미 열림을 모의했다. 준비 전 전달 0회, 양쪽 준비 후 `ip` 한 번, 다음 키까지 `ipq`였다. 제어 키 뒤 입력, 중복 통지, 포커스 이탈, 같은 이름의 다른 대상, 시작 취소와 교체 시 폐기를 확인했다. |
| #428 · `d2fab0a` | 같은 페이지를 재사용한 6건 중 5건에서 이전 색이 남았다. 이전 셸이 숨긴 커서는 새 셸의 보통 출력만으로 나타나지 않았다. | 6건 모두 통과했다. 화면 초기화로 모의 호스트에 전달된 입력은 0건이다. 안내문과 첫 출력 순서, 완료 ID, 사용자 테마와 커서 설정, 새 셸의 색 변경·숨김 우선 및 수락 키 전달을 확인했다. |
| #423 · `1e1de17` | 합성 사전 28행 중 조회 13행, 변경 28행이 생성 목록에 남았다. | 두 분류에서 각각 28행을 거부했고 목록에 남은 행은 0개다. [적용 도구와 리뷰 경계](../../autosuggest/README.md)를 기록했다. 금지 사례는 메모리 내 문자열로만 검사했다. |

| 로컬 자동 검사 | 통과 | 실패 | 생략 |
| --- | ---: | ---: | ---: |
| 설정·입력 자체 테스트(실행 단위) | 1 | 0 | 0 |
| 터미널 자체 테스트(실행 단위, `--skip-native-shell`) | 1 | 0 | 네이티브 셸 묶음 제외 |
| 화면 출력 | 16 | 0 | 0 |
| 헤드리스 브라우저 브리지 | 53 | 0 | 3 |
| 사전 | 26 | 0 | 0 |

- Windows x64 Debug UI 빌드에서 경고와 오류는 각각 0건이다. 브라우저 생략 3건은 실셸 녹화가 필요한 재생 2건과 별도 PTY 환경이 필요한 전체 화면 프로그램 1건이다.
- #437의 지연 출력·중복 수락 방지, 짧은 두 명령 수락 후 직접 공백을 입력하는 흐름, 최근 로그 조회와 파이프 필터 이어 추천이 통과했다. 사전 원본과 배포 자산은 기준 커밋 그대로다. 수정 전후 생성한 43,474바이트와 기존 자산이 일치했고 순위 보고서도 같았다. 일반 1,702행 중 최초 표시 가능 1,682행, 이름 보호 19행, 미표시 1행이며 필터는 별도 6개다.
- **Windows 실기 미검증.** GUI를 실행하지 않았다. 복원 탭의 첫 선택·재선택, 빠른 영문과 한글 조합·AltGr, 자동완성 ON/OFF, 분할·패널 전환 직후 포커스, 닫기와 실제 출력 유실 복구를 확인해야 한다.
- **실제 SSH 미검증.** 동일 탭에서 연결을 끊은 뒤 화면 보존·복사, 재접속 시 입력 대상과 커서·색·추천 복원, 새 셸이 다시 숨긴 커서 및 초기화 시 서버 입력이 없는지 확인해야 한다.

### 재현 명령

저장소 루트에서 해당 작업에 필요한 검사를 실행한다. Windows 자체 테스트는 의존성 복원 후, 브라우저 검사는 [터미널 테스트 환경](../../tests/terminal-output/README.md)을 준비한 뒤 실행한다.

```powershell
# 424 · 기존 인계 및 취소 테스트 포함
dotnet run --project tests/sutty.Setting.SelfTest/sutty.Setting.SelfTest.csproj --configuration Debug

# 424, 428 · 터미널과 화면 출력
dotnet run --project tests/sutty.Terminal.SelfTest/sutty.Terminal.SelfTest.csproj --configuration Debug -- --skip-native-shell
node --test tests/terminal-output/terminal-output.test.cjs
node --test tests/terminal-output/browser-bridge.test.cjs

# 423 · 사전 및 생성물
node --test tests/terminal-output/autosuggest-dictionary.test.cjs
node autosuggest/build.cjs --check
node autosuggest/build.cjs --report
$generated = [System.IO.Path]::GetTempFileName()
try {
    node autosuggest/build.cjs --out $generated
    if ($LASTEXITCODE) { throw "Dictionary build failed" }
    $asset = "src/sutty.UI/Assets/Terminal/sutty-autosuggest-data.js"
    if ((Get-FileHash $generated).Hash -ne (Get-FileHash $asset).Hash) {
        throw "Generated dictionary differs from the packaged asset"
    }
} finally {
    Remove-Item -LiteralPath $generated
}

git diff --check
```

- #423 변경 전후에는 동일한 원본과 병합 기준의 생성 파일을 비교한다. 사전이 그대로일 때 기준 생성 파일의 SHA-256은 `0915a5024e517664959a606f7fa450d6eafb87d6fc0a3948591f7a85e4401d0b`이다. 생성기와 자산을 동시에 고쳐 차이를 감추지 않는다.
- #437 회귀 확인에는 `git l`과 `mp`의 짧은 형태 수락 후 직접 공백을 입력해 긴 형태를 이어 받는 동작, `journalctl -n 100`, `ps -ef | grep nginx | wc`의 ` -l`, 지연된 출력에서 중복 수락이 없는 경우를 포함한다.
- 테스트용 데이터만 사용한다. 별도 시험 창의 프로세스와 포커스를 확인할 수 없으면 GUI 입력을 건너뛰고 사유를 남긴다. 원문 키 입력, 경로, 호스트, 자격증명을 로그·화면 증빙에 남기지 않는다.
- 이슈별로 변경 파일, 재현 전후 차이, 검사 명령과 통과·실패·생략 수, 남은 실기 확인을 PR에 기록한다. 브라우저 테스트가 환경 부족으로 모두 생략된 경우 성공으로 보고하지 않는다. 이번 단계에서 macOS 구현·릴리즈·CI 설정은 변경하지 않는다.

<a id="prompts"></a>

## 5. 이슈별 Codex 프롬프트

아래는 구현 당시의 작업 지시 원문이다. 검증 결과는 [4절](#verification)에 정리했다.

<a id="prompt-424"></a>

### #424 · 준비 중 첫 입력

```text
yongsoocho/sutty의 현재 Draft PR 브랜치에서 #424만 구현하라. AGENTS.md, docs/PRODUCT_SPEC.md §3 R05 및 §4, docs/proposals/2027-01-02-terminal-follow-up.md 1·4절과 이슈 #424를 먼저 읽어라. TERM-003과 기존 #172 인계 동작을 보존하라.

먼저 입력 대상 확정 후 두 번째 복원 탭에 ip를 바로 입력하면 글자가 유실되는 경로를 확인하고, 준비 순서·중복 통지·취소를 검증할 실패 테스트를 작성하라. MainWindow의 탭·분할 선택, TerminalRendererControl의 FocusTerminal·Control_CharacterReceived, TerminalHandoffInput 및 LocalTerminalView·SessionView의 실제 전송 조건을 함께 점검하라.

같은 활성 탭·분할·셸에서 화면 ready와 TerminalState.Open이 모두 확인될 때까지 키보드를 미준비 화면에 넘기지 말고 확정된 인쇄 문자만 일시 보관하라. 기존 인코딩·사용자 입력 경로로 순서대로 한 번 전달한 뒤 정상 포커스를 인계하라. Enter·제어 키와 그 뒤의 준비 전 입력은 예약하지 말고 앞선 문자만 보존하라. 대상 이탈·종료·셸 교체·실패 시 폐기하라. 지연 타이머, 전역 큐, 선로딩, 입력 로그를 추가하지 마라.

한글·AltGr·서로게이트, 탭 재선택, 패널 이동, 빠른 다음 키, 자동완성 ON/OFF를 확인하라. 4절의 관련 검사를 실행하고 실제 Windows QA와 모의 시험을 구분하라. 이슈 전용 커밋을 현재 Draft 브랜치에 푸시하고 결과와 미검증 항목을 보고하라. 다른 이슈, CI 설정, macOS는 변경하지 말고 자동 병합이나 이슈 종료는 하지 마라.
```

<a id="prompt-428"></a>

### #428 · 셸 초기화 후 커서와 색

```text
yongsoocho/sutty의 현재 Draft PR 브랜치에서 #428만 구현하라. AGENTS.md, docs/PRODUCT_SPEC.md R06·R17, docs/proposals/2027-01-02-terminal-follow-up.md 2·4절과 이슈 #428을 읽어라. TERM-002·TERM-011을 기준으로 한다.

tests/terminal-output/browser-bridge.test.cjs에 같은 페이지를 재사용하는 실패 테스트부터 작성하라. 이전 셸이 커서를 숨기고 전경·배경·팔레트를 바꾼 뒤 reset하면 새 프롬프트의 커서와 df 추천이 사라지고 색이 남는지 확인하라. 2절의 네 대조 조건을 분리하라.

TerminalRendererControl.SendNextWrite와 sutty-terminal.js의 reset 순서를 추적하라. 새 셸 시작과 출력 유실 복구에서 초기화 직후, 안내문과 첫 출력 전에 로컬 화면의 커서 표시와 사용자 테마를 한 번 복원하라. 서버 전송과 외부 렌더러 원본 수정은 금지한다. 새 셸의 명시적 숨김·색 변경, 커서 모양·깜빡임, 숨은 커서의 추천 및 수락 차단, #437의 입력 대기 처리, 복사·녹화·제목과 쓰기 완료 순서를 보존하라.

자동완성 ON/OFF, 연속 초기화, 첫 출력에서 다시 숨기는 경우, 초기화 자체로 인한 입력 전송 0건과 동일 탭 재접속을 검증하라. 4절 검사를 실행하고 환경 부족으로 생략된 항목을 구분하라. #428 변경만 커밋해 현재 Draft 브랜치에 푸시하고 결과를 보고하라. CI 설정과 macOS는 변경하지 말고 자동 병합이나 이슈 종료는 하지 마라.
```

<a id="prompt-423"></a>

### #423 · 사전 검사

```text
yongsoocho/sutty의 현재 Draft PR 브랜치에서 #423만 구현하라. AGENTS.md, docs/PRODUCT_SPEC.md R17 §5 P02, autosuggest/README.md, docs/proposals/2027-01-02-terminal-follow-up.md 3·4절과 이슈 #423을 읽어라. TERM-011을 기준으로 한다.

3절의 예시는 compile에 전달하는 합성 JSON으로만 검사하고 절대 실행하지 마라. tests/terminal-output/autosuggest-dictionary.test.cjs에 조회·변경 두 분류의 실패 테스트와 정상 대조군을 먼저 작성하라. autosuggest/build.cjs의 checkEntry에서 분류별 조기 반환 전에 하위 명령 도구에 한정하여 앞쪽 옵션 뒤에 다른 토큰이나 자리표시가 이어지는 행을 거부하라. 단일 옵션, 이름 보호, 일반 조회, 서비스 운영은 기존 검사와 함께 보존하라. 적용 도구와 하위 명령 사이 옵션의 한계를 autosuggest/README.md에 기록하라.

기존 사전 원본·생성 자산·추천 순위·파이프 필터를 유지하라. 셸 파서, 런타임 입력 제한, 경고창을 추가하지 마라. 4절의 사전 테스트와 생성물 검사, 원본 기준 바이트 비교를 수행하라. 차이가 있으면 원인을 밝히고 임의로 사전 행을 삭제하지 마라. 이슈 전용 커밋을 현재 Draft 브랜치에 푸시하고 전후 결과를 보고하라. 다른 이슈, CI 설정, macOS는 변경하지 말고 자동 병합이나 이슈 종료는 하지 마라.
```
