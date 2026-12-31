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
  { "group": "operations", "kind": "change", "commands": [
    { "cmd": "systemctl", "tails": ["restart {unit}", "daemon-reload"] },
    { "cmd": "make", "tails": ["", "clean"] }
  ]}
]}
```

- `""`: 명령 이름만으로 끝나는 항목(`lsblk`).
- `{name}`: 사용자가 직접 넣는 값. 추천 문자열은 첫 자리표시 앞에서 끝난다. `"-f {file}"`은 `tail -f `가 된다. 이름은 소문자·숫자·`-`만 쓴다. 실제 화면이나 전송에는 나오지 않는다.
- `"{subcommand}"`: 이름 뒤 공백에서 멈춘다. 하위 명령이 여러 갈래인 도구(`kubectl `, `aws `)에 쓴다.
- 하위 명령은 계층을 늘리지 않고 꼬리에 쓴다: `"get pods -o wide"`.
- 같은 문자열이 뒤 분류에 또 나오면 앞의 것만 남는다. 한 분류 안의 중복은 오류다.

Unix 집합의 분류 순서는 Linux 공통(`linux-common`과 도메인 분류 `kubernetes`, `containers`, `virtualization`, `cloud`, `iac`, `dev`, `data`) → `rhel` → `ubuntu` → `aix`, 마지막에 변경 분류 `operations`다. 검색은 조회 분류를 모두 본 뒤에만 변경 분류를 본다.

## 작성 규칙

R17의 승인 정책(A 인자 대기형 변경 명령, B 단일 조회 파이프, C 단일 `sudo`)을 따른다. 추천은 문자열을 보여 줄 뿐이고, 수락과 Enter는 사용자가 직접 한다.

1. **일상 운영 명령을 넓게 넣되 조회가 먼저다.** 읽기만 하는 형태는 조회 분류에, 상태를 바꾸는 형태는 변경 분류에 넣는다. 같은 입력을 잇는 조회 항목이 있으면 변경 항목은 보이지 않는다. 자주 쓰는 변경 명령을 가리는 드문 조회 항목은 넣지 않는다.
2. **대상은 사용자가 넣는다.** 대상·이름·경로·값이 필요한 명령은 그 앞에서 끝낸다(`systemctl restart {unit}`, `kubectl delete pod {name}`). 실제 서버 이름, 리소스 이름, 자격증명은 넣지 않는다. 대상 없이 실행되는 통상 작업(`make`, `git pull`, `terraform apply`)은 그대로 넣을 수 있다.
3. **고정 옵션을 앞에 쓴다.** 자리표시 뒤의 고정 글자는 추천할 수 없어 빌드가 거부한다. `logs {pod} --tail=100`이 아니라 `logs --tail=100 {pod}`.
4. **접두어마다 자리는 하나다.** 같은 접두어로 시작하는 항목 중 맨 앞 하나만 보인다. 가장 자주 쓰는 형태를 앞에 둔다. 넓게 갈리는 도구는 `"{subcommand}"`를 맨 앞에 두어 이름에서 한 번 멈춘다.
5. **짧은 옵션 변형은 넣지 않는다.** `ls -lh`는 다 쳐야 구분되므로 아끼는 타수가 없다.
6. **재앙급 명령과 강제·전체 범위 형태는 넣지 않는다.** 전원 종료·재부팅, 디스크 초기화·덮어쓰기, `rm -rf`, `kill -9`, `--force`, `-y`, `--all`과 결합한 삭제·중지, `destroy`, `prune`, 네임스페이스·노드 삭제 등. 빌드가 아는 형태는 `build.cjs`의 `never`, `neverPairs`, `neverForms`에 있다.
7. **파이프는 조회 명령에서 등록된 필터로만 잇는다.** `;`, `&`, `>`, `<`, 백틱, `$(`, 따옴표, 역슬래시는 어디에도 넣지 않는다.
8. **DB 클라이언트는 셸에서 치는 접속 명령과 일반 옵션까지만 넣는다.** SQL이나 클라이언트 내부 명령은 넣지 않는다.
9. **이름만 남는 항목은 이름 보존용이다.** `"vi": ["{file}"]`은 보여 줄 것이 없지만, `vi`를 다 친 뒤 `virsh`가 이어 붙는 것을 막는다.

구문은 각 도구의 공개 도움말에 맞춰 쓴다. 도구 버전에 따라 다를 수 있으므로 넣기 전에 확인한다.

## 명령

```powershell
node autosuggest/build.cjs --check    # 원본 오류가 있으면 실패
node autosuggest/build.cjs --report   # 항목별로 처음 보이는 입력과 아끼는 타수
node --test tests/terminal-output/autosuggest-dictionary.test.cjs
```

명령 목록은 `commands.json` 한 곳에만 있다. Windows 앱 빌드(`sutty.UI.csproj`)가 `build.cjs --out`을 실행해 페이지용 스크립트를 만들고 패키지에 넣으므로, 원본만 고쳐 커밋하면 된다. 빌드 PC에 Node.js가 있어야 하고, 원본이 규칙을 어기면 앱 빌드가 실패한다.

`--report`의 "never shown"은 어떤 입력에서도 보이지 않는 항목이다. 의도한 경우(`df -g`)가 아니면 순서를 바꾸거나 지운다. 사용 통계를 수집하지 않으므로 이 보고가 순위 검토 자료다.

검사는 리뷰를 대신하지 않는다. 검사가 아는 것은 명령을 잇는 문법과 몇몇 도구의 쓰기 형태뿐이다.
