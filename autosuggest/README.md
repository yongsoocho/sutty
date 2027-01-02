# 인라인 자동완성 내장 사전 / Built-in autosuggestion dictionary

[PRODUCT_SPEC §5 R17](../docs/PRODUCT_SPEC.md#r17--standard-100-터미널-인라인-자동완성)(TERM-011)의 사전 원본이다. 사용자가 편집하는 파일이 아니며 앱과 함께 교체된다. 개인 명령, 서버 이름, 경로, 자격증명은 넣지 않는다.

This is the reviewed source of the R17 dictionary. It ships inside the app, is never edited by users, and holds no personal commands, host names, paths or credentials.

| 파일 | 역할 |
| --- | --- |
| `commands.json` | 사람이 고치는 원본 |
| `build.cjs` | 검사, 목록 생성, 순위 보고 |
| `../src/sutty.UI/Assets/Terminal/sutty-autosuggest-data.js` | `build.cjs`가 원본에서 만든 Windows 터미널 리소스. 커밋하지만 **두 번째 사전이 아니다. 직접 고치지 않는다** |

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

R17의 승인 정책(A 인자 대기형 변경 명령, B 단계 수 제한 없는 정적 조회 파이프, C 단일 `sudo`)을 따른다. 추천은 문자열을 보여 줄 뿐이고, 수락과 Enter는 사용자가 직접 한다.

1. **일상 운영 명령을 넓게 넣되 조회가 먼저다.** 읽기만 하는 형태는 조회 분류에, 상태를 바꾸는 형태는 변경 분류에 넣는다. 같은 입력을 잇는 조회 항목이 있으면 변경 항목은 보이지 않는다. 자주 쓰는 변경 명령을 가리는 드문 조회 항목은 넣지 않는다.
2. **대상은 사용자가 넣는다.** 대상·이름·경로·값이 필요한 명령은 그 앞에서 끝낸다(`systemctl restart {unit}`, `kubectl delete pod {name}`). 실제 서버 이름, 리소스 이름, 자격증명은 넣지 않는다. 대상 없이 실행되는 통상 작업(`make`, `git pull`, `terraform apply`)은 그대로 넣을 수 있다.
3. **고정 옵션을 앞에 쓴다.** 자리표시 뒤의 고정 글자는 추천할 수 없어 빌드가 거부한다. `logs {pod} --tail=100`이 아니라 `logs --tail=100 {pod}`.
4. **접두어마다 자리는 하나다.** 같은 접두어로 시작하는 항목 중 맨 앞 하나만 보인다. 가장 자주 쓰는 형태를 앞에 둔다. 넓게 갈리는 도구는 `"{subcommand}"`를 맨 앞에 두어 이름에서 한 번 멈춘다.
5. **다 쳐야 구분되는 옵션은 추가하지 않는다.** `ls -lh`처럼 아끼는 타수가 없는 경우다. 짧은 형태와 공백으로 이어지는 긴 형태를 모두 자주 쓰면 짧은 형태를 앞에 둘 수 있다. `git log --oneline`과 `mpstat -P ALL`을 수락하고 공백을 직접 치면 각각 `-20`과 `1 3`이 이어서 보인다. `--report`는 한 번 수락하는 경우만 계산한다.
6. **재앙급 명령과 강제·전체 범위 형태는 넣지 않는다.** 물리·가상·클라우드 서버 자체의 종료·재부팅·정지·할당 해제·재이미징(`openstack server stop`, `virsh shutdown`, `aws ec2 stop-instances`, `az vm deallocate` 등. 대상을 비워 두어도 안 된다), 디스크 초기화·덮어쓰기, `rm -rf`, `kill -9`, `--force`, `-y`, `--all`과 결합한 삭제·중지, `destroy`, `prune`, 네임스페이스·노드 삭제 등. 빌드가 아는 형태는 `build.cjs`의 `never`, `neverPairs`, `neverForms`에 있다.
7. **파이프는 조회 명령에서 등록된 필터로만 잇는다. 개수 제한은 없다**(`ps -eo comm | sort | uniq -c | sort -rn | head -20`). 변경 항목에서 시작하는 파이프는 안 된다. `;`, `&`, `>`, `<`, 백틱, `$(`, 따옴표, 역슬래시는 어디에도 넣지 않는다.
8. **DB 클라이언트는 셸에서 치는 접속 명령과 연결 옵션까지만 넣는다.** 계정은 자리표시로 두고 `root`, `postgres`, SYSDBA 같은 관리자 계정을 채우지 않는다. SQL이나 클라이언트 내부 명령은 넣지 않는다. 예외로 OS 셸에서 한 번 실행하고 끝나는 Redis 조회·진단(`redis-cli ping`, `info`, `dbsize`)은 넣을 수 있고, 쓰기·flush는 넣지 않는다. `pg_dump`, `mysqldump` 같은 별도 셸 도구는 일반 운영 CLI다. 클라이언트 안의 프롬프트에서 추천을 끄는 것은 엔진의 프롬프트 판정이 한다.
9. **이름만 남는 항목은 이름 보존용이다.** `"vi": ["{file}"]`은 보여 줄 것이 없지만, `vi`를 다 친 뒤 `virsh`가 이어 붙는 것을 막는다.

서버 전원을 내리는 기본 이전과 크기 변경은 제외하고, 실행 중 이전은 명시적인 `--live-migration` 형태만 추천한다. 상태 파일을 확인 없이 갱신하는 `terraform refresh` 대신 `terraform apply -refresh-only`를 등록한다. 실제로 입력한 명령은 제한하지 않는다.

구문은 각 도구의 공개 도움말에 맞춰 쓴다. 도구 버전에 따라 다를 수 있으므로 넣기 전에 확인한다.

### 하위 명령 앞 옵션 (#423)

P02와 기존 금지 조합(`neverPairs`, `neverForms`)에서 하위 명령이 동작을 결정하는 다음 도구는 조회·변경 모두 하위 명령부터 쓴다. 앞에 옵션을 넣으면 검사할 단어의 위치가 바뀐다.

- 서버 전원·가상화·클라우드 관리에는 `systemctl`, `virsh`, `openstack`, `aws`, `az`, `gcloud`, `oci`, `vagrant`, `nova`가 해당한다.
- 클러스터·컨테이너 관리에는 `kubeadm`, `kubectl`, `oc`, `docker`, `podman`, `nerdctl`, `buildah`, `crictl`이 해당한다.
- 방화벽·저장소·파일·상태 관리에는 `nft`, `ufw`, `ceph`, `hdfs`, `hadoop`, `git`, `terraform`, `tofu`가 해당한다.

첫 토큰이 옵션이고 그 뒤에 다른 토큰이나 자리표시가 남으면 생성기가 거부한다. `systemctl --no-pager {unit}`도 거부한다. `aws --version`, `oci --version`, `ceph -s`처럼 옵션 하나로 끝나는 행은 기존 금지·분류 검사를 그대로 받는다. 이름 보호용 `kubectl {subcommand}`, 하위 명령 뒤의 옵션과 `df -h` 같은 일반 조회는 유지한다.

하위 명령 **사이**에 옵션이 들어간 형태(`az vm --debug stop` 등)는 이 규칙이 판별하지 못하므로 사전 리뷰에서 따로 확인한다. 옵션의 값을 추측하거나 사용자가 직접 입력한 명령을 검사하지 않는다.

### Unix 파이프 뒤의 필터

줄 전체에 맞는 추천이 없을 때만 마지막 `|` 뒤 공백을 건너뛰고 두 글자부터 Unix 집합의 `pipeFilters` 배열에서 찾는다. 예를 들어 `ps -ef | grep nginx | wc`는 ` -l`을 제안한다. `grep `의 끝 공백은 다음 값을 직접 넣기 위한 자리다. 빌드와 페이지가 옵션까지 승인된 여섯 형태인지 검사한다. 중복이나 `sort -o` 같은 쓰기 옵션을 등록할 수 없다. 이 배열은 일반 명령의 이름·순위 및 보고서에 포함하지 않는다.

## 명령

```powershell
node autosuggest/build.cjs            # 원본을 고친 뒤 생성물 다시 만들기
node autosuggest/build.cjs --check    # 원본 오류, 또는 생성물이 없거나 손으로 고쳐졌거나 오래됐으면 실패
node autosuggest/build.cjs --report   # 항목별로 처음 보이는 입력과 아끼는 타수
node --test tests/terminal-output/autosuggest-dictionary.test.cjs
```

원본을 고치면 `node autosuggest/build.cjs`로 생성물을 다시 만들어 **원본과 함께 커밋한다.** 같은 원본은 항상 같은 바이트를 만든다(시간·경로·호스트가 들어가지 않는다). CI가 임시 파일로 재생성한 결과를 비교하고 테스트를 실행하므로 생성물을 빠뜨리거나 손으로 고치면 실패한다.

Node.js는 사전을 고치고 검사할 때만 쓴다. 앱의 빌드·패키징·실행에는 필요 없다. 생성물은 다른 터미널 리소스와 같은 경로로 패키지에 들어간다. macOS는 포팅 때 같은 `commands.json`을 직접 읽으며 이 생성물과 Node.js에 의존하지 않는다.

`--report`의 "never shown"은 어떤 입력에서도 보이지 않는 항목이다. 의도한 경우(`df -g`)가 아니면 순서를 바꾸거나 지운다. "name guard"는 이름 보존용 항목이다. 사용 통계를 수집하지 않으므로 이 보고가 순위 검토 자료다.

검사는 리뷰를 대신하지 않는다. 검사가 아는 것은 명령을 잇는 문법과 `build.cjs`에 적힌 형태뿐이다.
