# 인라인 자동완성 내장 사전 / Built-in autosuggestion dictionary

[PRODUCT_SPEC §5 R17](../docs/PRODUCT_SPEC.md#r17--standard-100-터미널-인라인-자동완성)(TERM-011)의 사전 원본이다. 사용자가 편집하는 파일이 아니며 앱과 함께 교체된다. 개인 명령, 서버 이름, 경로, 자격증명은 넣지 않는다.

This is the reviewed source of the R17 dictionary. It ships inside the app, is never edited by users, and holds no personal commands, host names, paths or credentials.

| 파일 | 역할 |
| --- | --- |
| `commands.json` | 사람이 고치는 원본 |
| `build.cjs` | 검사, 목록 생성, 순위 보고 |
| `sutty-autosuggest-data.js` | Windows 빌드가 `obj` 아래에 만들어 패키지에 넣는 산출물. 저장소에 두지 않는다 |

## 구조

셸 집합 → 분류 → 명령 → 꼬리 문자열. 순서는 모두 배열 순서이고, 앞에 있을수록 먼저 추천된다.

```json
{ "name": "unix", "sudo": true, "groups": [
  { "group": "linux-common", "commands": [
    { "cmd": "df",   "tails": ["-h"] },
    { "cmd": "tail", "tails": ["-f {file}", "-n 100 {file}"] }
  ]},
  { "group": "change", "kind": "change", "commands": [
    { "cmd": "tar", "tails": ["-xzvf {archive}"] }
  ]}
]}
```

- `""`: 명령 이름만으로 끝나는 항목(`lsblk`).
- `{name}`: 사용자가 직접 넣는 값. 추천 문자열은 첫 자리표시 앞에서 끝난다. `"-f {file}"`은 `tail -f `가 된다. 이름은 소문자·숫자·`-`만 쓴다.
- `"{subcommand}"`: 이름 뒤 공백에서 멈춘다. 하위 명령이 여러 갈래인 도구(`kubectl `)에 쓴다.
- 하위 명령은 계층을 늘리지 않고 꼬리에 쓴다: `"get pods -o wide"`.
- 같은 문자열이 뒤 분류에 또 나오면 앞의 것만 남는다. 한 분류 안의 중복은 오류다.

## 작성 규칙

1. **고정 옵션을 앞에 쓴다.** 자리표시 뒤의 고정 글자는 추천할 수 없어 빌드가 거부한다. `logs {pod} --tail=100`이 아니라 `logs --tail=100 {pod}`.
2. **접두어마다 자리는 하나다.** 같은 접두어로 시작하는 항목 중 맨 앞 하나만 보인다. 가장 자주 쓰는 형태를 앞에 둔다.
3. **넓게 갈리는 도구는 이름에서 한 번 멈춘다.** `"{subcommand}"`를 맨 앞에 두면 `ku`에서 `kubectl `까지만 완성된다.
4. **짧은 옵션 변형은 넣지 않는다.** `ls -lh`는 다 쳐야 구분되므로 아끼는 타수가 없다. 토큰이 긴 명령에 항목을 쓴다.
5. **조회 분류에는 읽기만 하는 문자열을 넣는다.** 파이프는 조회 명령에서 등록된 필터로만 잇는다.
6. **변경 분류(`kind: change`)의 항목은 자리표시로 끝나야 하고, 그 인자 없이 실행하면 오류로 끝나야 한다.** 인자가 선택인 명령은 Enter만으로 실행되므로 넣지 않는다. 빌드는 이것을 확인하지 못한다. 넣기 전에 직접 실행해 보고, `build.cjs`의 `changeCommands`에 이름을 올린다.
7. **무조건 제외 명령과 명령 연결·재지정·치환 문자는 어디에도 넣지 않는다.** `rm`, `dd`, `mkfs`, `kill`, `shutdown`, `reboot`, `kubectl delete`, `systemctl restart`, `;`, `&`, `>`, `<`, 백틱, `$(`, 따옴표, 역슬래시.

6번의 변경 분류, 5번의 파이프, `"sudo": true`는 R17 개정 제안 A·B·C이며 소유자 승인 대기다. 거절되면 해당 부분만 지운다.

## 명령

```powershell
node autosuggest/build.cjs --check    # 원본 오류가 있으면 실패
node autosuggest/build.cjs --report   # 항목별로 처음 보이는 입력과 아끼는 타수
node --test tests/terminal-output/autosuggest-dictionary.test.cjs
```

명령 목록은 `commands.json` 한 곳에만 있다. Windows 앱 빌드(`sutty.UI.csproj`)가 `build.cjs --out`을 실행해 페이지용 스크립트를 만들고 패키지에 넣으므로, 원본만 고쳐 커밋하면 된다. 빌드 PC에 Node.js가 있어야 하고, 원본이 규칙을 어기면 앱 빌드가 실패한다.

`--report`의 "never shown"은 어떤 입력에서도 보이지 않는 항목이다. 의도한 경우(`df -g`)가 아니면 순서를 바꾸거나 지운다. 사용 통계를 수집하지 않으므로 이 보고가 순위 검토 자료다.

검사는 리뷰를 대신하지 않는다. 검사가 아는 것은 명령을 잇는 문법과 몇몇 도구의 쓰기 형태뿐이다.
