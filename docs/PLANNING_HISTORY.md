# 기획 결정 및 근거 이력 / Planning history

이력은 [통합 제품 기획](PRODUCT_SPEC.md)의 출처 및 변경 이유를 위한 기록이다. **이 문서나 이슈·PR은 별도의 제품 명세가 아니다.** 원본 본문/댓글/리뷰를 복제하지 않으며 링크에 보존한다. 개인 대화 전체, 비밀번호, 서버 정보 등은 공개 저장소에 기록하지 않는다.

## 버전별 기획·구현 변경 이력 / Versioned decision history

### 2027-01-02 KST · 짧은 명령 수락 후 옵션과 파이프 필터 추천 · [#434](https://github.com/yongsoocho/sutty/pull/434)

소유자 결정. [§5 R17](PRODUCT_SPEC.md) · TERM-011 · Standard 1.0.0 공통, Windows 선행, macOS 후속. #434의 5~7번 보류를 해제한다. 구현 병합, 버전 태그, 실기 QA와 배포는 별도로 확인한다.

- [#426](https://github.com/yongsoocho/sutty/issues/426)에서 두 명령만 긴 형태 우선에서 짧은 형태 우선으로 바꾼다. `git log --oneline`과 `mpstat -P ALL`을 먼저 받고 필요하면 공백을 직접 쳐서 `-20`과 `1 3`을 이어 받는다. [#425](https://github.com/yongsoocho/sutty/issues/425)는 서비스 지정 없이 최근 로그를 보는 `journalctl -n 100`만 기존 조회 목록 끝에 추가한다.
- 사용자가 넣은 검색어 뒤에서도 필터를 이어 쓸 수 있도록 전체 문장만 찾던 범위를 넓힌다. 전체 문장 우선순위를 유지하고 Unix에서 마지막 파이프 뒤 두 글자부터 승인된 조회 필터 여섯 개만 찾는다.
- [#422](https://github.com/yongsoocho/sutty/issues/422) B안에 따라 지연 출력으로 앞선 추천을 잘못 수락하지 않도록 수락한 칸 수도 센다. Tab 직후 다음 직접 입력부터 판단하던 규칙을 바꿔, 칸 수가 불명확한 입력이나 OFF 중 입력이 있으면 다음 빈 프롬프트를 확인한 뒤부터 판단한다.

2027-01-02 KST · [#437](https://github.com/yongsoocho/sutty/pull/437)에서 #422·#425·#426 및 파이프 필터의 Windows 구현과 사전 변경을 [develop에 병합](https://github.com/yongsoocho/sutty/commit/4e1313090037ce42488572337f2a6c088324f7ef)했다. 버전 태그, 배포, 실서버 QA, macOS 구현은 별도다.

### 2027-01-01 KST · 터미널 입력·화면 재설정·사전 작성 규칙 · [#434](https://github.com/yongsoocho/sutty/pull/434) 2~4번

소유자 승인일은 2027-01-01 KST이며 2027-01-02 KST에 [구현 계획과 검증 기준](proposals/2027-01-02-terminal-follow-up.md)을 정리했다. Standard 공통, 목표 버전 미정. Windows에서 먼저 확인하고 macOS는 같은 현상이 있는지 별도 확인한다. 사전 작성 규칙은 공통 원본에 적용한다. 아래 세 건의 구현·병합·실기 QA·출시는 각각 별도다.

| 정책 | 결정과 배경 |
| --- | --- |
| R05 · TERM-003 · [#424](https://github.com/yongsoocho/sutty/issues/424) | 처음 연 탭의 인쇄 문자가 화면 준비 중 유실되어 기존 포커스 규칙을 보완한다. 탭과 셸이 일치할 때만 한 번 전달하고 제어 키 뒤의 글자와 다른 탭의 입력은 이어 붙이지 않는다. |
| R06 · TERM-002·TERM-011 · [#428](https://github.com/yongsoocho/sutty/issues/428) | 이전 셸에서 숨긴 커서와 바뀐 색이 남아 새 셸의 표시와 추천에 영향을 준다. 화면 재설정 때 복원하는 범위를 넓히고 현재 셸의 제어와 끊긴 화면 보존은 유지한다. |
| R17 §5 · TERM-011 · [#423](https://github.com/yongsoocho/sutty/issues/423) | 앞쪽 옵션으로 인해 고정 위치의 금지 조합 검사가 누락되는 문제를 막도록 작성 규칙을 보완한다. 기존 P02와 일반 운영 명령의 직접 입력은 유지한다. |

2027-01-02 KST · [Draft #438](https://github.com/yongsoocho/sutty/pull/438)에 Windows 입력·화면 재설정과 공통 사전 생성 검사를 구현했다. [자동 검사 결과와 남은 실기 확인](proposals/2027-01-02-terminal-follow-up.md#verification)을 기록했다. 병합, Windows 실기와 실제 SSH QA, macOS 확인, 버전 태그와 출시는 별도다.

### 2027-01-01 KST · 첫 사용과 표시 · [#430](https://github.com/yongsoocho/sutty/issues/430) · [#433](https://github.com/yongsoocho/sutty/pull/433)

소유자 결정. Standard 공통, Windows 선행, macOS 후속, 목표 버전 미정. [§6·8·10](PRODUCT_SPEC.md) R05·R06·R13·R14·R27. 첫 연결에서 저장과 재시도를 찾기 쉽도록 1(가져오기 제외)·2~5를 승인했다. 빈 목록 한 줄, 접속 성공 후에만 편집 저장, 취소·실패 시 별도 오류 창을 대체한다. 7·10~16 승인으로 명령 삭제를 되돌릴 수 있고 범례와 삭제 동작이 분리된다. 6의 별도 결과 화면은 폐기하고 활성 셸에 직접 전달한다. 인자를 채운 뒤 Enter 실행을 지원한다. 8·9는 폐기하고 현행 유지. 17은 일괄 한국어 기본값을 OS 표시 언어에 따른 최초 선택으로 변경한다. 기존 언어 선택을 보존한다. 구현 병합, 소유자 실기 QA 및 배포는 별도다.

### 2027-01-01 KST · [#432](https://github.com/yongsoocho/sutty/pull/432) UI 개선 8건 · [#429](https://github.com/yongsoocho/sutty/issues/429)

소유자가 1번 두 화면과 2~8번을 모두 승인했다. Standard 공통, Windows 선행, 목표 버전 TBD. [§6~8·10](PRODUCT_SPEC.md)의 R26·R02·R15·R11·R27을 보완한다. 삭제 ×와 충돌 창의 ‘계속’을 동작이 보이는 메뉴와 선택별 버튼으로 대체한다. 세션 도구의 빈 줄을 없애고 터미널 설정은 다섯 묶음으로 정리한다. P03의 접힌 보안·문제 해결을 바로 표시한다. 확인창의 명령을 먼저 보여주고 연결과 결과를 나누며 로컬 파일도 한 줄로 맞춘다. 취소 기본값, 직접 입력 동의, 배치 범위와 터널 동작은 유지한다. 구현 병합·태그·실기 QA·배포는 별도다.

### 2027-01-01 KST · 모델별 API 키 · [#421](https://github.com/yongsoocho/sutty/pull/421)

소유자 확정. 전 에디션 공통 [§9.4](PRODUCT_SPEC.md#94-모델과-api-키의-수명), 목표 버전 TBD. Windows 선행, macOS 구현과 실기 QA는 후속이다. 아래 #419 후속의 공급자 단위 키 공유를 대체한다. 같은 공급자의 서로 다른 모델에 다른 인증 정보를 쓸 수 있도록 모델 ID별 한 개만 보관한다. 직접 지정한 서버는 주소와 경로도 구분한다. 메모리가 기본이며 선택한 경우만 Windows DPAPI로 보호해 SQLite에 저장한다. 저장 옵션 옆에 작게 안내하고 모델을 복원하면 키도 자동으로 채운다.

[저장 전 검사](https://github.com/yongsoocho/sutty/pull/421#discussion_r5111253989)와 [창 간 변경 처리](https://github.com/yongsoocho/sutty/pull/421#discussion_r5111276802)를 적용한다. 이전 키의 오사용을 막기 위해 요청 직전에 저장값을 확인한다. 키 입력 중 네트워크 검사, 추가 팝업, 실시간 동기화는 제외한다. 기획 확정과 병합·배포·실환경 검증은 별개다.

<a id="after-419"></a>
### #419에서 이어진 보조 패널, 대화와 로컬 데이터

**결정일 2026-12-31 KST · 공통 기획 정리 2027-01-01 KST · 소유자 확정.** 전 에디션의 해당 기능에 적용한다. 티티는 2.0.0 AI·LLM 공통 기획이며 패널·저장·설정 변경은 목표 버전 TBD다. Windows 선행, macOS 후속이다. 현재 기준은 [통합 기획 §9](PRODUCT_SPEC.md#9-ai-채팅--ai-chat)와 [§10.1~10.2](PRODUCT_SPEC.md#settings-local-data)다.

**출발점.** [#407](https://github.com/yongsoocho/sutty/pull/407)의 보조 패널 제안에서 제목과 닫기를 한 줄에 두자는 안을 검토했다. 실제로는 해당 화면의 첫 조작에 바로 닿는 편이 유용했다. [#419](https://github.com/yongsoocho/sutty/pull/419)에서 홈은 새 연결, 호스트·명령은 검색, 파일은 경로, 다중 명령은 동작 전환, AI는 대화 목록과 모델을 첫 줄에 두었다. 설정 제목 정리, 초기화 전 용량 막대, 대화 목록과 첫 질문 제목도 이때 Windows에 들어갔다. **#419는 develop에 병합**됐다. 아래는 그 구현을 사용한 뒤 보완한 이유와 최종 선택이다.

#### 설정과 패널에서 무엇을 덜어냈나

| 관찰한 문제 | 결정과 대체한 동작 |
| --- | --- |
| 정보 메뉴를 눌렀는데 ‘Sutty 정보’가 다시 나오고 다른 탭도 똑같이 한 줄을 썼다. | 정보에서 시작해 일곱 탭 모두 반복 제목과 빈자리를 뺐다. 메뉴, 카드 안 구분과 입력 이름은 남겼다. #419에 포함됐다. |
| 초기화 버튼만 보고는 무엇이 얼마나 지워질지 알기 어려웠다. | #419에서 전체 크기와 기능별 비율을 한 막대에 넣었다. 작은 DB에서 ‘0.008 MB’처럼 보이던 값을 읽기 쉽게 전체와 항목 각각 1 MB 미만이면 KB로 바꿨다. 저장 기술명은 ‘로컬 데이터’로 바꿨다. |
| 기록 하나를 비우려고 호스트와 명령까지 지워야 했다. | 기능별 범례를 삭제 진입점으로 삼고 그룹과 취소를 먼저 확인한다. 시스템과 재사용 공간은 조회만 허용한다. 대화 저장이 생기면서 ‘AI 대화·사진’을 다섯 번째 그룹으로 넣었다. 키까지 지우는 전체 초기화와 환경설정 초기화는 구분했다. |
| 창마다 일반 패널의 첫 폭이 다르고 300 DIP 부근에서는 모델과 긴 내용이 쉽게 잘렸다. | 창 폭 1600에 따른 316/420 기본값을 폐기했다. D2의 기본과 하한을 400, 상한을 800으로 통일했다. 사용자가 정한 폭과 일시적으로 화면에 맞춘 폭을 구분했다. |

#### 대화를 시작하는 순간과 다시 찾는 순간

| 관찰한 문제 | 결정과 대체한 동작 |
| --- | --- |
| 첫 줄이 ‘모델 선택’이라는 안내로 시작해 실제 연결을 알아보기 어려웠다. 설정 톱니를 다시 눌러도 어디로 갈지 보이지 않았다. | 미선택 때는 공급자와 필요한 주소만, 선택 후에는 모델을 맨 위에 둔다. 설정에서는 같은 버튼이 ←로 바뀌며 이전 대화로 돌아간다. 하단 모델 조작은 남긴다. |
| 항상 보이는 탭 줄은 대화 공간을 줄였다. 좁은 패널을 전부 덮는 목록은 읽던 맥락을 가렸다. | 목록 버튼으로 왼쪽에서 열고 첫 질문으로 대화를 구별한다. 처음의 70%·최대 288 DIP 안에서 제목이 더 보이도록 80%·최대 336 DIP로 넓혔다. 옆의 회색 덮개를 없애고 바깥 클릭 닫기는 유지했다. 터미널과 목록 경계의 한 픽셀 어긋남은 두 행의 높이와 아래 선 위치를 함께 맞췄다. |
| 앱을 열거나 +만 눌러도 ‘새 대화 1, 2’가 쌓이고, 다른 도구를 보다가 쓰던 질문을 잃기 쉬웠다. | 창별로 초안 하나를 메모리에 둔다. +는 그 초안으로 돌아간다. 첫 전송에만 목록 항목을 만든다. 답변 성공 여부와 무관하게 첫 질문이 제목으로 남는다. 대화 ×는 확인 뒤 삭제하며 패널 ×는 숨기기다. |
| 앱 종료 뒤에는 지난 질문이나 진단에 쓴 사진을 다시 볼 수 없었다. | 전송한 대화와 사진은 로컬에 보호해 보관한다. 대화 정보·본문·사진을 분리해 목록을 볼 때 사진을 모두 읽지 않는다. 재열람과 공급자 재전송을 구분해 다음 질문에는 한도 내 최근 텍스트만 포함한다. 기존 메모리 전용 대화 정책을 대체한다. |
| 보낸 사진이 상대편 파일명처럼 왼쪽에 놓이고 상세 화면에서는 돌아오거나 작은 글자를 읽기 어려웠다. | 내 말풍선 위 오른쪽에 축소판을 모았다. 누르면 크게 보고 휠로 확대·축소한다. 상세 화면의 ×나 Esc는 대화로 돌아간다. |
| 긴 주소가 표 안에서 글자 단위로 끊기고 수학식의 제어 문자가 그대로 보였다. | R24의 답변·코드 복사를 유지하며 표·코드에 가로 스크롤을 넣었다. 본문과 독립 수식에서 분수·근호·첨자를 지원한다. 화면에 맞게 표시해도 복사 원문은 보존한다. |

#### 티티, 실패에서의 복귀와 인증

| 관찰한 문제 | 결정과 대체한 동작 |
| --- | --- |
| 빈 대화와 빈 목록이 같은 인사를 보여 주면 어디에 질문을 쓸지 헷갈렸다. | 처음에는 중앙에 제품 로고와 인사를 넣었다. 이후 두 t 더듬이에서 이름을 딴 티티(tt)를 AI 전용 캐릭터로 확정했다. 본문에는 대기 모습과 ‘티티와 함께 무엇을 해결해볼까요?’, 목록에는 ‘아직 대화가 없습니다.’만 둔다. |
| 고정 그라데이션과 볼 색이 일부 테마에서 겉돌고 인사말이 가까웠다. | 소유자가 제공한 [네 원본](ui/screens/ai-assistant/README.md#티티--tt--sutty-ai-200)을 보존한다. 몸은 테마 그라데이션, 볼은 밝힌 중간색으로 바꾸고 인사말 위에 8 DIP를 더했다. |
| 답변 대기 중에 제품 로고가 움직이는 방식은 눈에 띄었지만 AI 상태를 더 명확히 구분할 필요가 있었다. | 공통 로딩에서 AI만 분리했다. 작성 중은 조금 키운 36 DIP의 writing과 한·영 상태 문구, 실패는 46 DIP의 error와 원인·조치를 함께 쓴다. 움직임을 줄여도 첫 모습과 글로 상태를 읽을 수 있다. |
| 키 만료, 잘못된 키, 입력 한도와 계정 사용량 초과에 같은 안내를 주면 재시도로 해결되지 않는다. | 만료 신호가 있을 때만 새 키를 안내한다. 인증·문맥·잔액·요청 빈도·통신 문제를 나눠 사용자가 할 일을 보여 준다. 실제 키를 쓰지 않는 오류 예시 화면을 따로 둔다. |
| 새 대화나 모델 변경 때마다 키를 다시 입력해야 했고 재시작하면 모델과 추론 강도도 사라졌다. | 대화별 키 폐기를 공급자별 실행 중 공유로 바꿨다. 사용자가 선택한 경우에만 Windows 사용자 범위로 보호한 키를 로컬 DB에 둔다. 재시작 시 모델과 지원되는 강도는 두 방식 모두 복원한다. 메모리 방식은 키만 다시 입력한다. 직접 지정한 서버 사이에서 키를 공유하지 않는다. |

**검토와 배포 상태.** [#419 후속 PR](https://github.com/yongsoocho/sutty/pulls?q=is%3Apr+head%3Afeat%2Flocal-data-settings+base%3Adevelop)에서 Windows 구현과 공통 문서를 함께 검토한다. 로컬 저장한 API 키의 탈취 가능성과 삭제·백업·다른 창의 잔존 위험은 보안 검토가 남았다. 실제 GUI·공급자 검증, macOS 후속 작업, R23 화면 승인, 후속 PR 병합, 태그와 배포는 이 기록으로 완료 처리하지 않는다.

### 이전 결정 기록

- 2026-12-31 KST · 목표 TBD · Windows 전 에디션 · [설정 S14](ui/screens/settings/README.md) 소유자 확정. 탭 제목 중복을 없애고 초기화 전 SQLite 사용량을 파악하도록 기능별 용량을 표시한다. 당시 삭제 정책은 유지했다. [#419](https://github.com/yongsoocho/sutty/pull/419) Windows 구현 병합. 기능별 삭제는 위 후속 결정에서 추가했다. 화면 QA 및 배포는 별도다.

- 2026-12-31 KST · 목표 버전 TBD · 전 에디션 Windows/macOS 해당 기능 · [공통 로딩 표시](PRODUCT_SPEC.md#공통-로딩-표시) · 소유자 확정. 첫 접속 중심의 로고와 AI 점 표시를 공통 방향 애니메이션으로 통합한다. 빠른 작업의 깜빡임과 강제 대기를 피하도록 앱 300ms, SFTP 500ms를 적용하고 터미널과 AI는 즉시 표시한다. 이후 S08의 답변 대기 그림은 티티로 변경했다. Windows 로컬 구현, macOS 적용 및 실환경 QA 대기. 이슈·PR 미지정, 병합·태그·배포 미진행.

- **2026-12-31 KST · Standard Windows x64 · v1.0.0-pre.1** — 소유자 요청으로 [#410](https://github.com/yongsoocho/sutty/pull/410)까지 병합된 기능을 단일 EXE ZIP으로 시험 배포한다. [§2](PRODUCT_SPEC.md#2-플랫폼패키징--platform-and-packaging)의 통합 정식 배포 정책과 기존 Latest, macOS 버전은 유지한다. R17은 [내장 사전과 접두어 검색](https://github.com/yongsoocho/sutty/pull/397)까지 포함하며 터미널 추천 표시와 수락은 후속 작업이다. 실제 공개와 검증 결과는 해당 시험판의 릴리스 기록에서 구분한다.
- **2026-12-31 KST · Standard · Windows/macOS 공통 · 버전 미정 · [§10 R27](PRODUCT_SPEC.md#10-디자인설정배포-ux--appearance-and-settings)** — 소유자가 [#407](https://github.com/yongsoocho/sutty/pull/407)의 6·10·11번을 [#410](https://github.com/yongsoocho/sutty/pull/410) 구현안으로 확정했다. P01은 빈 행을 없애 목록 공간을 확보한다. P02는 1280×800에서 마지막 행이 잘리지 않도록 최소 높이를 210에서 200 DIP로 줄인다. P03은 자동 저장과 상시 수동 저장 버튼이 함께 보여 생기는 혼란을 줄인다. 최초 도안의 버튼 완전 삭제 대신 파일 잠금 해제 후 설정을 바꾸지 않고 다시 저장할 수 있게 한다. Windows 선행, macOS 후속이며 [Windows 검증 기록](ui/reviews/2026-12-31-windows/README.md)과 소유자 실기 QA·기준 이미지 승인·출시는 별개다.
- **2026-12-31 KST · Standard Windows · 다음 공개판부터(정식 목표 v0.8.3) · [§2](PRODUCT_SPEC.md#2-플랫폼패키징--platform-and-packaging)** · [#395](https://github.com/yongsoocho/sutty/issues/395)에서 보류했던 SDK 약관 3.b.ii 안내 방식을 소유자가 확정했다. 다운로드 전 안내와 오프라인 원문을 함께 제공해 앱 시작 시 별도 동의 절차를 추가하지 않는다. 기존 공개판은 보존한다. [SDK 갱신](https://github.com/yongsoocho/sutty/pull/396)과 [원문 동봉](https://github.com/yongsoocho/sutty/pull/392)은 병합됐다. [정식판 안내](https://github.com/yongsoocho/sutty/pull/394)와 시험판 안내의 실제 공개는 별도 확인 대상이다. 이번 결정은 법적 충족 여부에 대한 판단이나 출시 승인을 포함하지 않는다.

- **2026-12-31 KST · 전 에디션 · Windows/macOS · [§1 제품 방향](PRODUCT_SPEC.md#1-제품-정의와-우선순위--product-direction)** · 소유자 결정으로 모든 기능의 기획·구현·리뷰에서 범용 환경과 일상 작업에 집중한다. 기존 경량·단순성 원칙을 구체화해 드문 구성에 맞춘 전용 설정과 예외가 쌓이는 것을 막는다. 기존 지원과 필수 보호는 유지한다. 특정 배포 버전에 한정하지 않는다.
- **2026-12-31 KST · Standard 1.0.0 이후(버전 미정) · Windows/macOS · [R17](PRODUCT_SPEC.md#r17--standard-100-터미널-인라인-자동완성) · TERM-011** · 소유자가 [#401](https://github.com/yongsoocho/sutty/pull/401)을 부분 채택해 [#388](https://github.com/yongsoocho/sutty/issues/388)의 미정 범위를 확정했다. 시간·분기 표시를 추가하고 짧은 셸 이름은 검증 뒤 선별한다. 반복 관찰로는 일반 프로그램을 구별하기 어렵고 전체 문자열을 등록하면 경로가 바뀔 때마다 다시 지정해야 하므로 두 방식 모두 제외한다. [#389](https://github.com/yongsoocho/sutty/issues/389)의 1.0.0 범위는 유지한다. 후속 구현·실기 QA·배포는 미완료다.

- **2026-12-31 KST · Standard v0.8.3 · Windows/macOS · PRODUCT_SPEC §2, §13 (소유자 승인):** 0.8.2 두 Release가 불변이고 서로 다른 source SHA이므로 신규 0.8.3으로 전환한다. 동일 main SHA의 독립 Windows/macOS 정식 CI 성공 후 두 ZIP+공통 SHA256SUMS.txt를 단일 `v0.8.3` Latest stable Release로 공개하고 공개 후 재다운로드 검증한다. macOS 0.8.3에 한해 Developer ID·공증 없는 ad hoc 배포 예외 승인, Gatekeeper/키체인 재입력 고지. 이후 버전 서명 정책은 변경하지 않는다. 기존 태그/Release 보존, 실제 공개 및 검증 결과는 별도 기록한다. 관련 준비 PR 참조. 준비 시점 공개·CI·실환경 QA는 NOT TESTED.

- **2026-12-31 KST · Standard v0.8.2 실제 정식 배포 결과 (#382/#383, #385/#384/#386):** Windows x64 [v0.8.2](https://github.com/yongsoocho/sutty/releases/tag/v0.8.2) Latest (2026-12-30 23:57 KST), 소스 `e77bbf8f95b7f306b5041a2a1b6d307b480b8eca`, [Platform CI](https://github.com/yongsoocho/sutty/actions/runs/52772556148) 및 [Publish CI](https://github.com/yongsoocho/sutty/actions/runs/52775262425) 성공. `Sutty-v0.8.2-single-win-x64.zip` SHA256 `285738085db2b2ae2f958b03cd1bebf5b96a462286195c7cb04233fdf06ba922`. macOS arm64 [macos-v0.8.2](https://github.com/yongsoocho/sutty/releases/tag/macos-v0.8.2) 별도 정식 (2026-12-31 02:47 KST), 소스 `ce4340fbf2e33d6ce00e00c0a2860c95b3e325c5`, [Native CI](https://github.com/yongsoocho/sutty/actions/runs/52781556071) 재실행 성공(254개 테스트 통과, UI 11개 통과/한글 IME 2개 SKIPPED), [Publish CI](https://github.com/yongsoocho/sutty/actions/runs/52805893896) 성공. `sutty-macos-v0.8.2-macos-arm64.zip` SHA256 `d1eec4aa8b2cb61d2ca2aaca5c8c8b4ae641ab718b249b3d0f1be76010585233`. 양 플랫폼 실제 공개 후 ZIP 재다운로드 SHA256 검사 성공, stable·non-draft 확인. 기존 Windows v0.8.1 Release는 API 404로 철회 상태 확인, 태그 `27569e94e4a14a4a102d356dc98d19ca1072b093` 보존 확인(삭제 실행 경로는 별도 미확인). 이번 macOS만 Developer ID 서명·공증 예외, Gatekeeper/키체인 재입력 가능성 안내. 한글 IME, 실제 소유자 기기, 외부 실서버 및 실제 vLLM QA는 NOT TESTED. Windows 시작 직후 강제 종료 시 셸 잔존 가능성은 해소되지 않았다. README/홈페이지 안내 정리는 #387.

- 2026-12-30 KST · Standard v0.8.2 · Windows/macOS · PRODUCT_SPEC §2, §13 배포 결정 · 소유자가 [#382](https://github.com/yongsoocho/sutty/issues/382), [#383](https://github.com/yongsoocho/sutty/issues/383)에서 플랫폼별 독립 배포를 요청했다. 한글 입력 UI 테스트로 실패한 macOS CI가 성공한 Windows CI의 배포까지 막았기 때문이다. 아래 통합 공개 방식을 Windows `v0.8.2` / macOS `macos-v0.8.2` 별도 태그로 대체한다. 공통 버전, 미서명 예외 및 양 플랫폼 공개 뒤 v0.8.1 철회 조건은 유지한다. 실제 공개와 실환경 QA는 이 시점에 미실행이다.
- 2026-12-30 KST · Standard v0.8.2 · Windows/macOS · PRODUCT_SPEC §2, §11 R08/R10 및 M01. 소유자가 최신 main 양 플랫폼 정식 출시, 이번 macOS 미서명·미공증 ZIP 예외 승인 및 v0.8.2 성공 뒤 Windows v0.8.1 공개 배포 철회를 확정했다. 기존 버전 태그와 소스 이력 유지, Windows 단일 EXE x64 및 Mac Apple Silicon arm64만 배포. CI·태그·실제 공개·실환경 QA는 준비 시점에서 미검증이며 결과는 별도 기록한다.

- 2026-12-30 KST · 목표 버전 TBD · 전 에디션 Windows/macOS · [§6](PRODUCT_SPEC.md#6-sshtelnet호스트터널--connections) · 사용자 요청으로 SSH 키를 바로 찾도록 Windows의 바탕 화면 시작과 macOS의 무조건적인 `~/.ssh` 지정을 대체한다. 두 플랫폼 모두 `~/.ssh` 폴더가 없으면 홈에서 시작한다. 이슈/PR 미지정, 병합·태그·실기 QA 대기.

**기준: 2026-12-29 KST**, [v0.8.0-pre.1 기준 커밋](https://github.com/yongsoocho/sutty/commit/5c4e3d0952e566fb3d66a31440321714f5db6014). 아래는 처음 제품 방향부터 현재까지의 역추적 결과다. 날짜는 한국시간(KST), 태그 행의 날짜는 **태그가 가리키는 커밋의 날짜**이며 실제 공개 시각이 아니다. 기획 일자가 직접 확인되지 않는 과거 건은 이슈 등록·PR 병합/릴리스 노트 시점으로 표시한다. 버전은 목표(기획)와 코드가 들어간 태그(확인 가능 시)를 구분한다. 태그 존재나 PR 병합은 배포 자산 다운로드·실기 QA 통과와 별개다. 새 기획은 [PRODUCT_SPEC.md](PRODUCT_SPEC.md)만 기준이며 이력은 그 기준을 대체하지 않는다.

### 1. 구축기 — v0.1.0 Alpha 1~5

| 버전 / 기준일 / 소스 | 당시 추가·변경된 기획 및 기능 | 근거·상태 |
| --- | --- | --- |
| [v0.1.0-alpha.1](https://github.com/yongsoocho/sutty/tree/v0.1.0-alpha.1) · 2026-08-16 · [`5cfa66c`](https://github.com/yongsoocho/sutty/commit/5cfa66c065fa4185cefc0d690505203cd53c56c4) | Windows local-first SSH/SFTP 운영 작업공간의 최초 공개 Alpha. 로컬 셸·SSH PTY·저장 호스트·명령·SFTP·최대 16세션 다중 작업. 비밀번호/키/Agent/OTP, Direct·Proxy·Jump, 3종 터널, host key 검증, 명시적 대상 선택. 전송 원본 보존/재개·검증, 설정·테마·한영·상태 복원. | [릴리스 기록](releases/v0.1.0-alpha.1.md) · [#1](https://github.com/yongsoocho/sutty/pull/1) · [#2](https://github.com/yongsoocho/sutty/pull/2) · [#3](https://github.com/yongsoocho/sutty/pull/3). 당시 x64/ARM64 미서명 ZIP; 전체 실환경 검증 미완. |
| [v0.1.0-alpha.2](https://github.com/yongsoocho/sutty/tree/v0.1.0-alpha.2) · 2026-08-18 · [`d92c6c6`](https://github.com/yongsoocho/sutty/commit/d92c6c6d8cb7fd53eaa307f31dd1d044dade14bc) | 제품 범위를 개인·소규모팀 local-first로 명확히 제한. Local/Terminal/REPL/Files/Multi + Saved Hosts/Commands 구조, 자격증명 없는 공유 Pack은 계획 단계. 저장 경로 오류 구분, 잘못된 Proxy/Jump 경로에서 임의 Direct 연결 금지. | [릴리스 기록](releases/v0.1.0-alpha.2.md). 기존 경로 설정 migration 및 다운로드 식별 보존. |
| [v0.1.0-alpha.3](https://github.com/yongsoocho/sutty/tree/v0.1.0-alpha.3) · 2026-08-19 · [`112fbd8`](https://github.com/yongsoocho/sutty/commit/112fbd8a5c7bb79348e1f18efaee7f0d7b23367a) | 읽기 전용 SSH 협상 정보·진단과 장애 자원 정리, 접속 직후 임의 명령 실행 제거. 배포 파일·버전·해시 불변 정책 확립. | [릴리스 기록](releases/v0.1.0-alpha.3.md). |
| [v0.1.0-alpha.4](https://github.com/yongsoocho/sutty/tree/v0.1.0-alpha.4) · 2026-09-22 · [`5ebf0a7`](https://github.com/yongsoocho/sutty/commit/5ebf0a70fdc60bc537cdef73706bdf276a881a0f) | 8~9월 작업 공간 개편: PowerShell/CMD, 활성 셸 기준 Files, 반응형 패널, 파일 전송/명령/설정/접속 UX, 실제 작업과 자원 수명 분리. 후보 배포·실서버 인수 증거의 구분. | [#4](https://github.com/yongsoocho/sutty/pull/4) · [#5](https://github.com/yongsoocho/sutty/pull/5) · [#6](https://github.com/yongsoocho/sutty/pull/6) · [#7](https://github.com/yongsoocho/sutty/pull/7) · [#8](https://github.com/yongsoocho/sutty/pull/8) · [#24](https://github.com/yongsoocho/sutty/pull/24) · [#25](https://github.com/yongsoocho/sutty/pull/25) · [#26](https://github.com/yongsoocho/sutty/pull/26) · [#9](https://github.com/yongsoocho/sutty/issues/9) · [#10](https://github.com/yongsoocho/sutty/issues/10) · [#11](https://github.com/yongsoocho/sutty/issues/11) · [#12](https://github.com/yongsoocho/sutty/issues/12) · [#13](https://github.com/yongsoocho/sutty/issues/13) · [#14](https://github.com/yongsoocho/sutty/issues/14) · [#15](https://github.com/yongsoocho/sutty/issues/15) · [#16](https://github.com/yongsoocho/sutty/issues/16) · [#17](https://github.com/yongsoocho/sutty/issues/17) · [#18](https://github.com/yongsoocho/sutty/issues/18) · [#19](https://github.com/yongsoocho/sutty/issues/19) · [#20](https://github.com/yongsoocho/sutty/issues/20) · [#21](https://github.com/yongsoocho/sutty/issues/21) · [#22](https://github.com/yongsoocho/sutty/issues/22) · [#23](https://github.com/yongsoocho/sutty/issues/23) · [Alpha 4 기록](releases/v0.1.0-alpha.4.md). **태그만 존재, 당시 공개 Release 없음**(#32); 이후 PR은 Alpha 4 후보 이력이지 태그 포함을 뜻하지 않음. |
| v0.1.0-alpha.5 · 2026-10-06 (준비 PR 병합) | 9~10월: 중앙 3×3 Multi, 대상 명시 선택/기록, 즐겨찾기·한 줄 연결, 로그아웃/실패 동작, 출력 복사, 반응형 파일·설정 UI, 초안 보존. 기존 Alpha 4 태그 재사용 금지. | [#27](https://github.com/yongsoocho/sutty/pull/27) · [#28](https://github.com/yongsoocho/sutty/pull/28) · [#29](https://github.com/yongsoocho/sutty/pull/29) · [#30](https://github.com/yongsoocho/sutty/pull/30) · [#31](https://github.com/yongsoocho/sutty/pull/31) · [#32](https://github.com/yongsoocho/sutty/pull/32) · [Alpha 5 후보](releases/v0.1.0-alpha.5.md). 기준일에 해당 태그를 확인하지 못함; 준비 기록만. |

### 2. 일상 작업 흐름 완성 — v0.2.0 ~ v0.4.0

| 버전 / 기준일 / 소스 | 당시 추가·변경된 기획 및 기능 | 근거·상태 |
| --- | --- | --- |
| [v0.2.0](https://github.com/yongsoocho/sutty/tree/v0.2.0) · 2026-12-12 · [`06926c6`](https://github.com/yongsoocho/sutty/commit/06926c6cf8760f457a1800b4f4259bb95305dc09) | 10~12월: Bastion/Direct 경로·저장 게이트웨이와 SFTP 양방향 탐색/다중 파일 전송 큐·파일 비교; 개인/소규모 팀을 위한 자격증명 없는 JSON 공유/그룹·태그; 원격 편집·전송 시 권한과 수정 시각 보존. Vim/tmux 입력 보호; Multi 3×3 2페이지(16세션), 병렬 전송 기본 1/최대 4, Command Pack 및 카탈로그 도입. 당시 선택형 재접속·로컬 기록 관련 논의는 있었으나 #52/#55 미병합 및 후속 정책을 별도 구분. | [#33](https://github.com/yongsoocho/sutty/pull/33) · [#34](https://github.com/yongsoocho/sutty/pull/34) · [#35](https://github.com/yongsoocho/sutty/pull/35) · [#36](https://github.com/yongsoocho/sutty/pull/36) · [#37](https://github.com/yongsoocho/sutty/pull/37) · [#38](https://github.com/yongsoocho/sutty/pull/38) · [#41](https://github.com/yongsoocho/sutty/pull/41) · [#42](https://github.com/yongsoocho/sutty/pull/42) · [#43](https://github.com/yongsoocho/sutty/pull/43) · [#44](https://github.com/yongsoocho/sutty/pull/44) · [#51](https://github.com/yongsoocho/sutty/pull/51) · [#53](https://github.com/yongsoocho/sutty/pull/53) · [#54](https://github.com/yongsoocho/sutty/pull/54) · [#56](https://github.com/yongsoocho/sutty/pull/56) · [#57](https://github.com/yongsoocho/sutty/pull/57) · [#58](https://github.com/yongsoocho/sutty/pull/58) · [#59](https://github.com/yongsoocho/sutty/pull/59) · [#39](https://github.com/yongsoocho/sutty/issues/39) · [#40](https://github.com/yongsoocho/sutty/issues/40) · [#45](https://github.com/yongsoocho/sutty/issues/45) · [#46](https://github.com/yongsoocho/sutty/issues/46) · [#47](https://github.com/yongsoocho/sutty/issues/47) · [#48](https://github.com/yongsoocho/sutty/issues/48) · [#49](https://github.com/yongsoocho/sutty/issues/49) · [#50](https://github.com/yongsoocho/sutty/issues/50) · [릴리스 기록](releases/v0.2.0.md). 당시 x64/ARM64 ZIP, 운영 서명과 장시간 QA 미완. |
| [v0.3.0](https://github.com/yongsoocho/sutty/tree/v0.3.0) · 2026-12-16 · [`a54f301`](https://github.com/yongsoocho/sutty/commit/a54f3010df5fb3dcff935f166a22ea8d809442ba) | 12-12~16: AI Chat 추가, 기존 로컬/외부 AI 공급자 선택, 모델/추론 강도·파일·현재 터미널 캡처 첨부. 명시 제출 시 전송, 수동 SSH 재연결(명령 자동 재실행 금지). 터미널 IME·TUI 마우스 및 저장 안정성 개선. 공식 실행 이름 sutty.exe, 외부 SSH 실행 인자 및 명령 파일 검토·실행 호환; 실험용 x64 단일 EXE. | [#61](https://github.com/yongsoocho/sutty/pull/61) · [#62](https://github.com/yongsoocho/sutty/pull/62) · [#63](https://github.com/yongsoocho/sutty/pull/63) · [#64](https://github.com/yongsoocho/sutty/pull/64) · [#65](https://github.com/yongsoocho/sutty/pull/65) · [#66](https://github.com/yongsoocho/sutty/pull/66) · [#69](https://github.com/yongsoocho/sutty/pull/69) · [#70](https://github.com/yongsoocho/sutty/pull/70) · [#73](https://github.com/yongsoocho/sutty/pull/73) · [#74](https://github.com/yongsoocho/sutty/pull/74) · [#60](https://github.com/yongsoocho/sutty/issues/60) · [#67](https://github.com/yongsoocho/sutty/issues/67) · [#68](https://github.com/yongsoocho/sutty/issues/68) · [#71](https://github.com/yongsoocho/sutty/issues/71) · [#72](https://github.com/yongsoocho/sutty/issues/72) · [릴리스 기록](releases/v0.3.0.md). |
| [v0.4.0](https://github.com/yongsoocho/sutty/tree/v0.4.0) · 2026-12-21 · [`dd8c771`](https://github.com/yongsoocho/sutty/commit/dd8c771c75fc112537e3f0e35e55342c1fd89705) | 12-19~21: 외부 SSH/SFTP 전용 호출 및 위치 인자·포트/저장 이름 처리, 구체 오류 안내. Telnet 전송 계층 및 CLI 탭(평문 경고 유지). Windows x64 테스트 빌드. | [#76](https://github.com/yongsoocho/sutty/pull/76) · [#77](https://github.com/yongsoocho/sutty/pull/77) · [#78](https://github.com/yongsoocho/sutty/pull/78) · [#81](https://github.com/yongsoocho/sutty/pull/81) · [#82](https://github.com/yongsoocho/sutty/pull/82) · [#83](https://github.com/yongsoocho/sutty/pull/83) · [#75](https://github.com/yongsoocho/sutty/issues/75) · [#79](https://github.com/yongsoocho/sutty/issues/79) · [#80](https://github.com/yongsoocho/sutty/issues/80) · [릴리스 기록](releases/v0.4.0.md). |

### 3. Windows QA와 사용자 동작 확정 — v0.4.1 ~ v0.7.1

| 버전 / 기준일 / 소스 | 당시 추가·변경된 기획 및 기능 | 근거·상태 |
| --- | --- | --- |
| [v0.4.1](https://github.com/yongsoocho/sutty/tree/v0.4.1) · 2026-12-22 · [`3bb3533`](https://github.com/yongsoocho/sutty/commit/3bb3533f48557b5ce87d7a48ab80147bac89cac6) | 12-21~22 QA 18건: 외부 호출은 단일 창 새 탭, SFTP URL·더블클릭·목록→전송 큐 드래그, Telnet xterm-256color, Backspace Ctrl+H 선택(기본 OFF)·Home/End ESC 변형 옵션(OFF), 기존 패널 열림/종류 저장, Ctrl+1~8 탭/Ctrl+9 마지막 탭, 경로 버튼, 탭 이름 간소화. x64 단일 EXE ZIP 우선 및 용량 축소. | [#84](https://github.com/yongsoocho/sutty/issues/84) · [#86](https://github.com/yongsoocho/sutty/issues/86) · [#85](https://github.com/yongsoocho/sutty/pull/85) · [#87](https://github.com/yongsoocho/sutty/pull/87) · [#91](https://github.com/yongsoocho/sutty/pull/91). 이후 탭 이름/경로 정책은 0.5.1에서 정정; 실제 운영 환경 QA 별도. |
| [v0.5.0](https://github.com/yongsoocho/sutty/tree/v0.5.0) · 2026-12-23 · [`bda3019`](https://github.com/yongsoocho/sutty/commit/bda30190be6b6abdcda587f980c32df793526597) | 12-22~23: 왼쪽 Alt+1~7 순서·토글, Alt+8 터미널/Alt+9 Files, 첫 접속 로고 로딩, 드래그 선택 복사·우클릭 붙여넣기 및 Insert 계열 단축키, 탭 간격, 작업 경로 분리, 색상 테마 및 파일 트리 개선. ANSI 16/256/24-bit 색 기능 점검. | [#88](https://github.com/yongsoocho/sutty/issues/88) · [#93](https://github.com/yongsoocho/sutty/issues/93) · [#97](https://github.com/yongsoocho/sutty/issues/97) · [#106](https://github.com/yongsoocho/sutty/issues/106) · [#89](https://github.com/yongsoocho/sutty/pull/89) · [#92](https://github.com/yongsoocho/sutty/pull/92) · [#94](https://github.com/yongsoocho/sutty/pull/94) · [#98](https://github.com/yongsoocho/sutty/pull/98) · [#100](https://github.com/yongsoocho/sutty/pull/100) · [#101](https://github.com/yongsoocho/sutty/pull/101) · [#107](https://github.com/yongsoocho/sutty/pull/107) · [#108](https://github.com/yongsoocho/sutty/pull/108) · [#109](https://github.com/yongsoocho/sutty/pull/109). 빈 출력 복사 대체 정책은 0.6.0에서 폐기. |
| [v0.5.1](https://github.com/yongsoocho/sutty/tree/v0.5.1) · 2026-12-23 · [`1ed9842`](https://github.com/yongsoocho/sutty/commit/1ed9842c5007eb91a874361a1a3448b2d58495e0) | 12-23: 원격 탭 저장 이름/호스트명 + 실제 주소, 같은 줄의 접속 주소 오른쪽 경로, 고정폭 개발용 글꼴만. | [#110](https://github.com/yongsoocho/sutty/issues/110) · [#111](https://github.com/yongsoocho/sutty/issues/111) · [#112](https://github.com/yongsoocho/sutty/pull/112) · [#113](https://github.com/yongsoocho/sutty/pull/113) · [#114](https://github.com/yongsoocho/sutty/pull/114) · [#116](https://github.com/yongsoocho/sutty/pull/116). |
| [v0.5.2](https://github.com/yongsoocho/sutty/tree/v0.5.2) · 2026-12-24 · [`74979f3`](https://github.com/yongsoocho/sutty/commit/74979f3b453eb3d2e5f3095baa6f5b4f3f260218) | 12-23~24: 기존 AI 탭·캡처 유지, 코드·오류·입력창·설정 화면 디자인 개선. 현재 터미널 전체 화면 1클릭 캡처 첨부. | [#115](https://github.com/yongsoocho/sutty/issues/115) · [#117](https://github.com/yongsoocho/sutty/pull/117) · [#118](https://github.com/yongsoocho/sutty/pull/118). |
| [v0.6.0](https://github.com/yongsoocho/sutty/tree/v0.6.0) · 2026-12-24 · [`a41f60d`](https://github.com/yongsoocho/sutty/commit/a41f60d8c5f55b09428bdcff5e2331d8caf45cb1) | 12-24: 터미널 복사 버튼은 현재 viewport 평문만, 빈 화면이면 기존 clipboard 유지(0.5.0의 대체 동작 폐기). 긴 붙여넣기 확인 기본 ON, 10줄 또는 1,000자 기준으로 사용자가 조절 가능, 줄/문자 수 표시. | [#119](https://github.com/yongsoocho/sutty/pull/119) · [#120](https://github.com/yongsoocho/sutty/pull/120). 디코딩/숨은 문자 및 지연 응답의 실제 QA와 구분. |
| [v0.7.0](https://github.com/yongsoocho/sutty/tree/v0.7.0) · 2026-12-26 · [`d976e59`](https://github.com/yongsoocho/sutty/commit/d976e59f9338fc00cfcdbd0c423d5cd9e3c4a7cf) | 12-24~26: 창 좌우/상하 분할, 탭 드래그 이동 시 연결 유지, 나중 분할부터 합치기. 4열×2행 최대 8영역, 좌우 Alt+\\ / 상하 Alt+Shift+\\ / 합치기 Ctrl+Shift+\\; 포커스 Ctrl+Alt+방향키 하나로 확정. 더블클릭 단어 선택 즉시 복사, 툴팁·Alt 비프음 제거, 로컬 Files, 다중 SFTP 메뉴 상단, 다른 서버 입력 방지, 동일 이름 대상 식별, AI 잘린 응답 표시, TUI/IME/단축키 회귀 보완. CI 중복 제거 및 최소화 시작. | [#121](https://github.com/yongsoocho/sutty/issues/121) · [#123](https://github.com/yongsoocho/sutty/issues/123) · [#124](https://github.com/yongsoocho/sutty/issues/124) · [#131](https://github.com/yongsoocho/sutty/issues/131) · [#132](https://github.com/yongsoocho/sutty/issues/132) · [#135](https://github.com/yongsoocho/sutty/issues/135) · [#139](https://github.com/yongsoocho/sutty/issues/139) · [#142](https://github.com/yongsoocho/sutty/issues/142) · [#143](https://github.com/yongsoocho/sutty/issues/143) · [#144](https://github.com/yongsoocho/sutty/issues/144) · [#145](https://github.com/yongsoocho/sutty/issues/145) · [#151](https://github.com/yongsoocho/sutty/issues/151) · [#152](https://github.com/yongsoocho/sutty/issues/152) · [#153](https://github.com/yongsoocho/sutty/issues/153) · [#156](https://github.com/yongsoocho/sutty/issues/156) · [#122](https://github.com/yongsoocho/sutty/pull/122) · [#125](https://github.com/yongsoocho/sutty/pull/125) · [#126](https://github.com/yongsoocho/sutty/pull/126) · [#127](https://github.com/yongsoocho/sutty/pull/127) · [#128](https://github.com/yongsoocho/sutty/pull/128) · [#129](https://github.com/yongsoocho/sutty/pull/129) · [#130](https://github.com/yongsoocho/sutty/pull/130) · [#133](https://github.com/yongsoocho/sutty/pull/133) · [#136](https://github.com/yongsoocho/sutty/pull/136) · [#137](https://github.com/yongsoocho/sutty/pull/137) · [#138](https://github.com/yongsoocho/sutty/pull/138) · [#140](https://github.com/yongsoocho/sutty/pull/140) · [#141](https://github.com/yongsoocho/sutty/pull/141) · [#146](https://github.com/yongsoocho/sutty/pull/146) · [#147](https://github.com/yongsoocho/sutty/pull/147) · [#150](https://github.com/yongsoocho/sutty/pull/150) · [#154](https://github.com/yongsoocho/sutty/pull/154) · [#155](https://github.com/yongsoocho/sutty/pull/155) · [#157](https://github.com/yongsoocho/sutty/pull/157) · [#158](https://github.com/yongsoocho/sutty/pull/158). |
| [v0.7.1](https://github.com/yongsoocho/sutty/tree/v0.7.1) · 2026-12-27 · [`536d9f3`](https://github.com/yongsoocho/sutty/commit/536d9f32afacb9d4bc8b904b342269e958fc818e) | 12-26 KST 결정과 12-27 00:57 태그 기준: 기존 테마 명칭 및 필수 고지 정리. Windows 0.7.1은 macOS 네이티브 포팅의 기준으로 확정. | [#159](https://github.com/yongsoocho/sutty/pull/159) · [#160](https://github.com/yongsoocho/sutty/pull/160) · [#148](https://github.com/yongsoocho/sutty/issues/148) · [#164](https://github.com/yongsoocho/sutty/issues/164). |
| [macos-v0.7.1](https://github.com/yongsoocho/sutty/tree/macos-v0.7.1) · 2026-12-27 · [`a879a64`](https://github.com/yongsoocho/sutty/commit/a879a64cf875f04f004c9199ce4606afccf91533) | 12-26~27: Swift 기반 네이티브 포팅, SSH/Telnet·로컬 셸·분할·Windows 기준 기능 이식. OS 고유 Cmd/Option 및 Finder/Dock/Keychain. 한 레포·공통 기획, 코드/빌드/테스트/패키지 완전 독립. 당시 arm64 시험판. | [#162](https://github.com/yongsoocho/sutty/pull/162) · [#163](https://github.com/yongsoocho/sutty/pull/163) · [#165](https://github.com/yongsoocho/sutty/pull/165) · [#166](https://github.com/yongsoocho/sutty/pull/166) · [#168](https://github.com/yongsoocho/sutty/pull/168) · [기능 대응표](../macOS/FEATURE_PARITY.md). 12-29 Apple Silicon 전용·macOS 14+ 정책으로 지원 범위 명문화; Intel 목표 영구 폐기. |

### 4. 공통 제품 기획과 양 플랫폼 QA — v0.7.2 개발 → v0.8.0 시험판

| 버전 / 시기 | 추가·변경된 기획과 구현 근거 | 상태 |
| --- | --- | --- |
| v0.7.2 · 12-27~29 개발 (Windows #255 / macOS #268) | 마지막 탭 닫아도 Home 유지(자동 종료 옵션 기본 OFF), 작업표시줄/창 제목 sutty 고정, 4K 다중 해상도 아이콘·작은 로고 흰 글자(Windows), macOS 은은한 그림자·공통 로고 테두리 제거, 오른쪽 패널 유지, 키체인 비밀번호 삭제 선택(기본 OFF), 설정/저장 호스트/자격증명 보존, 96개 테마·vLLM 유지, 최소 CI(필수 검사 유지, macOS hosted 자동 PR 빌드 제외). [#188](https://github.com/yongsoocho/sutty/pull/188) · [#189](https://github.com/yongsoocho/sutty/pull/189) · [#190](https://github.com/yongsoocho/sutty/pull/190) · [#191](https://github.com/yongsoocho/sutty/pull/191) · [#192](https://github.com/yongsoocho/sutty/pull/192) · [#193](https://github.com/yongsoocho/sutty/pull/193) · [#195](https://github.com/yongsoocho/sutty/pull/195) · [#197](https://github.com/yongsoocho/sutty/pull/197) · [#200](https://github.com/yongsoocho/sutty/pull/200) · [#201](https://github.com/yongsoocho/sutty/pull/201) · [#203](https://github.com/yongsoocho/sutty/pull/203) · [#204](https://github.com/yongsoocho/sutty/pull/204) · [#205](https://github.com/yongsoocho/sutty/pull/205) · [#209](https://github.com/yongsoocho/sutty/pull/209) · [#214](https://github.com/yongsoocho/sutty/pull/214) · [#215](https://github.com/yongsoocho/sutty/pull/215) · [#224](https://github.com/yongsoocho/sutty/pull/224) · [#225](https://github.com/yongsoocho/sutty/pull/225) · [#226](https://github.com/yongsoocho/sutty/pull/226) · [#227](https://github.com/yongsoocho/sutty/pull/227) · [#228](https://github.com/yongsoocho/sutty/pull/228) · [#229](https://github.com/yongsoocho/sutty/pull/229) · [#230](https://github.com/yongsoocho/sutty/pull/230) · [#231](https://github.com/yongsoocho/sutty/pull/231) · [#233](https://github.com/yongsoocho/sutty/pull/233) · [#234](https://github.com/yongsoocho/sutty/pull/234) · [#235](https://github.com/yongsoocho/sutty/pull/235) · [#236](https://github.com/yongsoocho/sutty/pull/236) · [#237](https://github.com/yongsoocho/sutty/pull/237) · [#238](https://github.com/yongsoocho/sutty/pull/238) · [#239](https://github.com/yongsoocho/sutty/pull/239) · [#240](https://github.com/yongsoocho/sutty/pull/240) · [#241](https://github.com/yongsoocho/sutty/pull/241) · [#253](https://github.com/yongsoocho/sutty/pull/253) · [#254](https://github.com/yongsoocho/sutty/pull/254) · [#255](https://github.com/yongsoocho/sutty/pull/255) · [#257](https://github.com/yongsoocho/sutty/pull/257) · [#268](https://github.com/yongsoocho/sutty/pull/268) · [#269](https://github.com/yongsoocho/sutty/pull/269) · [#270](https://github.com/yongsoocho/sutty/pull/270) · [#273](https://github.com/yongsoocho/sutty/pull/273) · [#275](https://github.com/yongsoocho/sutty/pull/275) · [#276](https://github.com/yongsoocho/sutty/pull/276) · [#277](https://github.com/yongsoocho/sutty/pull/277). | 버전 변경 PR 병합, **v0.7.2 태그 미확인/중간 개발 단계**. 이후 0.8.0 준비로 이어짐. #286 Windows 구현 백로그 닫힘, #287 macOS 열림 (12-29 조회 기준). |
| 12-29 · **v0.8.0 대상 R01~R16, M01~M02** | 0.7.2 리뷰에서 새로 확정하거나 정정한 공통 정책: R01 셸 자식 프로그램 OS 수명, R02 동일 이름 충돌만/일괄 적용 OFF, R03 수동 안전 재개, R04 단일 창 권장·설정 보존, R05 활성 세션 포커스/패널 유지, R06 끊김 출력 보존·수동 재연결, R07 기존 테마/AI/Command Pack 유지·확장 보류, R08 최소 CI, R09 실제 미사용 코드만 정리, R10 단일 기획 문서·플랫폼 독립, R11 다중 명령 무조건 60초 중단 금지·PROD 확인, R12 독립 앱 활성 큐 분리, R13 미승인 중복 버튼 제거, R14 SSH/Telnet 기존 양식 및 안전한 저장 호스트 편집, R15 Alt+3 UX 상세 설계 향후로 보류, R16 UTF-8 기본·세션별 인코딩 실시간 전환(과거 출력 복구 제외). M01 키체인 보존·정식 서명 신원, M02 macOS 14+/Apple Silicon 전용. 각각의 결정 이유·기본값은 아래 12-29 결정표 및 명세 본문 참조. [#288](https://github.com/yongsoocho/sutty/pull/288) · [#289](https://github.com/yongsoocho/sutty/pull/289) · [#291](https://github.com/yongsoocho/sutty/pull/291) · [#297](https://github.com/yongsoocho/sutty/pull/297) · [#298](https://github.com/yongsoocho/sutty/pull/298) · [#313](https://github.com/yongsoocho/sutty/pull/313) · [#286](https://github.com/yongsoocho/sutty/issues/286) · [#287](https://github.com/yongsoocho/sutty/issues/287) · [#312](https://github.com/yongsoocho/sutty/issues/312). | **확정 범위/제외 범위**. R15 향후 구현 제외. R07 추가 확장 미승인. R16 배포 대상. |
| [v0.8.0-pre.1](https://github.com/yongsoocho/sutty/tree/v0.8.0-pre.1) · 2026-12-29 · [`5c4e3d0`](https://github.com/yongsoocho/sutty/commit/5c4e3d0952e566fb3d66a31440321714f5db6014) | Windows/macOS 0.8.0 QA 시험판 준비와 양 플랫폼 전용 패키지 계획. Windows R01/R02/R06/R09/R11/R12/R13/R14 구현 및 팝업·출력·포커스 결함 보완; macOS 키체인 접근·파일 전송·명령 대상·한글 입력/Tab 상태 등 보완. 인코딩 R16 양 플랫폼 구현 및 macOS EUC-KR Backspace 수정. [#290](https://github.com/yongsoocho/sutty/pull/290) · [#292](https://github.com/yongsoocho/sutty/pull/292) · [#293](https://github.com/yongsoocho/sutty/pull/293) · [#294](https://github.com/yongsoocho/sutty/pull/294) · [#295](https://github.com/yongsoocho/sutty/pull/295) · [#296](https://github.com/yongsoocho/sutty/pull/296) · [#302](https://github.com/yongsoocho/sutty/pull/302) · [#303](https://github.com/yongsoocho/sutty/pull/303) · [#304](https://github.com/yongsoocho/sutty/pull/304) · [#305](https://github.com/yongsoocho/sutty/pull/305) · [#306](https://github.com/yongsoocho/sutty/pull/306) · [#307](https://github.com/yongsoocho/sutty/pull/307) · [#308](https://github.com/yongsoocho/sutty/pull/308) · [#309](https://github.com/yongsoocho/sutty/pull/309) · [#310](https://github.com/yongsoocho/sutty/pull/310) · [#311](https://github.com/yongsoocho/sutty/pull/311) · [#314](https://github.com/yongsoocho/sutty/pull/314) · [#315](https://github.com/yongsoocho/sutty/pull/315) · [#316](https://github.com/yongsoocho/sutty/pull/316) · [#317](https://github.com/yongsoocho/sutty/pull/317) · [#318](https://github.com/yongsoocho/sutty/pull/318) · [#319](https://github.com/yongsoocho/sutty/pull/319) · [#320](https://github.com/yongsoocho/sutty/pull/320). | 시험판 태그 기준 확인. 정식 v0.8.0 태그 미확인. Windows x64 Single ZIP/macOS arm64 ZIP/해시는 PR #320 배포 계획; 이번 기록에서 자산 다운로드나 사용자 실기 QA는 실행하지 않음. 정식 출시 승인 전 0.8.0 완료로 표기하지 않는다. |

### 5. 확정된 미래 출시 목표 — Standard v1.0.0 / Pro v2.0.0

| 결정일 / 목표 버전 | 확정 사항 | 남은 결정·상태 |
| --- | --- | --- |
| 2026-12-29 · Standard v1.0.0 · R17 (12-31 개정으로 대체) | 일반 대화형 터미널 입력에 흐린 접미사(ghost text), Tab으로 입력만 완성, 별도 Enter로 실행. OFF / Level 1 **기본 ON**(운영 명령 사전 로컬 DB) / Level 2 **선택 ON**(실제 성공 이력 추가). 비LLM·폐쇄망/경량 유지, 기존 Commands 기능과 키 동작 보존. | [#300](https://github.com/yongsoocho/sutty/issues/300). 0.8.0 정식 출시 뒤 승인 후 착수. 지원 셸, Tab 충돌, 정확한 명령 성공 판정, 비밀정보 제외, 학습 이력 삭제/상한/보존 설정과 SQLite 관리 화면은 세부 검토 항목. 용량 수치·구체 UX는 **미확정**. |
| 2026-12-29 · Pro v2.0.0 · R18 | Standard 현행 기능·경량성/기존 AI 연동 유지. Pro는 소형 LLM/추론 런타임 자체 내장으로 완전 폐쇄망 AI, 별도 아티팩트 및 1GB 초과 허용. Level 3 LLM 인라인 자동완성 + 활성 터미널 Output 분석 목표. 자동 실행 금지. | [#299](https://github.com/yongsoocho/sutty/issues/299). 2027년 6월 말 이후 재논의(착수/출시일 아님). 모델·엔진·라이선스·자원/성능·지원 환경·세부 UX 및 배포 정책 미확정. 유료화 결정 없음. Standard에 모델 번들/의존성 강제 금지. |
| 향후 · 버전 미정 | R15: Alt+3 파일 전송 화면·탐색 및 오른쪽 패널 확대 UX. R07: 선택 기능 Extension 확장. Store/패키지 관리자 배포는 검토 문의 단계이고 정식 서명은 별도 승인 사항. | 상세 기획·구현·날짜 확정 전 보류. 현재 0.8.0/1.0.0 범위에 임의 편입하지 않음. |

### 유지·변경·폐기된 핵심 기획

| 기획 주제 | 최초 기록 → 변경 시점 | 현재 준수 기준 |
| --- | --- | --- |
| Windows 중심 플랫폼 | Alpha 1~v0.7.1 → 12-26 macOS 포팅 → 12-29 지원 범위 결정 | 공통 제품·독립 네이티브, Windows x64/macOS Apple Silicon arm64(M1+, macOS 14+); Intel/Universal 영구 제외. |
| 배포 | Alpha x64/ARM64 multi-file ZIP → v0.3.0 단일 EXE 실험 → v0.4.1 x64 Single ZIP → v0.8.0-pre.1 양 플랫폼 시험판 | Windows x64 단일 EXE ZIP, macOS arm64 app ZIP; 서명/자산/QA 단계 구분. |
| Terminal & UI | v0.4.1 이름·키 QA → v0.5.0 패널/클립보드 → v0.5.1 이름+주소/경로 → v0.6.0 현재 화면 복사 → v0.7.0 분할·입력 → 0.8.0 R05/R06/R13/R16 | 최신 명세 §§3~5. 기존 화면/연결을 보존하고 다른 서버 입력 금지. |
| SSH reconnect / 탭 수명 | v0.2.0 당시 노트의 선택 자동 재접속 → v0.3.0 수동 새 연결 → v0.7.2 Home → 0.8.0 R01/R06 | 수동 재연결, 끊긴 탭/출력 보존, 정상 exit 선택 자동 닫기; last tab 기본 Home. 독립 프로그램 수명은 OS. |
| SFTP 안전성 | Alpha 1 큐/복원·검증 → v0.2.0 탐색/1~4 동시 파일 → v0.4.1 클릭/드래그 → R02/R03/R12, R15 | 명시적 수동 재개, 실제 충돌만, 현재 배치 일괄 OFF, 독립 실행 큐 분리, 보호 최소 유지; UI 개선 별도. |
| AI 및 향후 제품 | v0.3.0 외부 AI 채팅 → v0.5.2 디자인 → v0.7.2 vLLM · R07 → v1.0.0 R17 및 v2.0.0 R18(12-29 결정) | Standard 내장 LLM 없음, Pro 별도 폐쇄망 내장 LLM. 새 기능은 해당 목표 버전에만 착수. |
| CI/품질 | Alpha 4 엄격한 증거 게이트 → 12-24 중복 검사 제거 → 12-28 플랫폼별 최소 CI, 12-29 R08/R09/R10 | 보호 규칙 유지, 실기 QA는 소유자, 문서 전용 앱 빌드 생략. |

## 2026-12-29 통합 기준 및 결정

| 시기 | 확정 또는 확인된 결정 | 근거 |
| --- | --- | --- |
| 12-22 | Windows x64 Single ZIP만 일반 배포, 단일 EXE·용량 최적화. 왼쪽 메뉴 순서 Alt+1~7/토글, Alt+8/9 이동, 선택 복사·붙여넣기 기본 복원. | [#86](https://github.com/yongsoocho/sutty/issues/86), [#93](https://github.com/yongsoocho/sutty/issues/93), [PR #87](https://github.com/yongsoocho/sutty/pull/87), [PR #98](https://github.com/yongsoocho/sutty/pull/98), [PR #101](https://github.com/yongsoocho/sutty/pull/101) |
| 12-23 | 저장 이름/호스트명+주소 탭 제목, 세션 헤더 같은 줄 경로, 대표 고정폭 폰트. AI 탭 구조/1클릭 활성 화면 캡처 보존, UI만 개선. README/홈페이지 간결한 분리. | [#110](https://github.com/yongsoocho/sutty/issues/110), [#111](https://github.com/yongsoocho/sutty/issues/111), [#115](https://github.com/yongsoocho/sutty/issues/115), [PR #113](https://github.com/yongsoocho/sutty/pull/113), [PR #117](https://github.com/yongsoocho/sutty/pull/117) |
| 12-24 | **현재 화면 텍스트 복사**·빈 화면 시 기존 클립보드 유지(이전 대체값 폐기), 긴 붙여넣기 10줄 OR 1,000자 기본 ON·설정 변경 가능, 처음에는 줄 수/글자 수. 분할은 세션 유지, 탭 드래그, LIFO 합치기. 더블클릭 선택 자동 복사. | 소유자 12-23~24 대화, [PR #119](https://github.com/yongsoocho/sutty/pull/119), [#121](https://github.com/yongsoocho/sutty/issues/121), [#124](https://github.com/yongsoocho/sutty/issues/124), [PR #125](https://github.com/yongsoocho/sutty/pull/125), [PR #126](https://github.com/yongsoocho/sutty/pull/126) |
| 12-25 | 4열×2행=최대 8영역. 좌우 Alt+Backslash/상하 Alt+Shift+Backslash/합치기 Ctrl+Shift+Backslash. 포커스 Ctrl+Alt+방향키 단일 조합, 다른 서버 입력 경합 방지. | [#131](https://github.com/yongsoocho/sutty/issues/131), [#132](https://github.com/yongsoocho/sutty/issues/132), [PR #133](https://github.com/yongsoocho/sutty/pull/133), [PR #136](https://github.com/yongsoocho/sutty/pull/136), [PR #141](https://github.com/yongsoocho/sutty/pull/141) |
| 12-26 | Alt+6 다중 SFTP 위쪽 배치, Alt 단축키 불필요 비프음 제거, P1 입력 오입력 즉시·AI/다중 세션 구별 최소 변경. macOS는 Windows v0.7.1 네이티브 포팅 및 완전 독립. | [#142](https://github.com/yongsoocho/sutty/issues/142), [#143](https://github.com/yongsoocho/sutty/issues/143), [#144](https://github.com/yongsoocho/sutty/issues/144), [#148](https://github.com/yongsoocho/sutty/issues/148), [#151](https://github.com/yongsoocho/sutty/issues/151), [#152](https://github.com/yongsoocho/sutty/issues/152), [#164](https://github.com/yongsoocho/sutty/issues/164), [PR #146](https://github.com/yongsoocho/sutty/pull/146) |
| 12-27 | Swift 기반 포팅, macOS 기본 단축키/OS 차이는 기능 대응표에 기록. 포팅으로 Windows 변경 금지, 플랫폼별 독립 CI. 실제 구현/검증과 계획을 구분. | [PR #162](https://github.com/yongsoocho/sutty/pull/162), [PR #165](https://github.com/yongsoocho/sutty/pull/165), [PR #166](https://github.com/yongsoocho/sutty/pull/166), [기능 대응표](../macOS/FEATURE_PARITY.md) |
| 12-28 | 마지막 탭 기본 Home 유지/종료 옵션 OFF. OS 창 제목 sutty 고정, Windows 아이콘 흰 글자·테두리 제거, Mac 은은한 그림자. 소유자 실제 QA·최소 CI. 키체인 삭제 선택 체크박스 기본 OFF. | [#199](https://github.com/yongsoocho/sutty/issues/199), [#202](https://github.com/yongsoocho/sutty/issues/202), [#252](https://github.com/yongsoocho/sutty/issues/252), [#256](https://github.com/yongsoocho/sutty/issues/256), [PR #201](https://github.com/yongsoocho/sutty/pull/201), [PR #203](https://github.com/yongsoocho/sutty/pull/203), [PR #225](https://github.com/yongsoocho/sutty/pull/225), [PR #226](https://github.com/yongsoocho/sutty/pull/226), [PR #229](https://github.com/yongsoocho/sutty/pull/229), [PR #257](https://github.com/yongsoocho/sutty/pull/257), [PR #269](https://github.com/yongsoocho/sutty/pull/269) |
| 12-28~29 | 오른쪽 패널 탭 전환에도 유지, Alt+3 탐색·전송 UX 개선 및 확대는 향후 과제/STOP. 96 테마 및 vLLM은 병합 상태를 기록하고 확대 여부는 검토. 12/24~28 과잉 코드/QA 검토 백로그 통합, 기존 이슈는 편입 처리(해결 아님). 특정 비표준 SFTP 연동 사례는 표준 호환성을 우선해 보류. | [#271](https://github.com/yongsoocho/sutty/issues/271), [#272](https://github.com/yongsoocho/sutty/issues/272), [#284](https://github.com/yongsoocho/sutty/issues/284), [#285](https://github.com/yongsoocho/sutty/issues/285), [#286](https://github.com/yongsoocho/sutty/issues/286), [#287](https://github.com/yongsoocho/sutty/issues/287), [PR #214](https://github.com/yongsoocho/sutty/pull/214), [PR #254](https://github.com/yongsoocho/sutty/pull/254), [PR #275](https://github.com/yongsoocho/sutty/pull/275), 소유자 대화 |
| **12-29 최신 결정** | **macOS Intel 지원 목표 폐기, Apple Silicon arm64만. Windows/macOS 단일 기획; docs가 확정 정책 기준.** 플랫폼별 백로그·검증은 독립. 과잉 안정성·복잡성 검토 후 한 항목씩 승인. | 소유자 2026-12-29 현재 대화; 과거 [#148](https://github.com/yongsoocho/sutty/issues/148) 및 [PR #166](https://github.com/yongsoocho/sutty/pull/166)과 대조, [통합 기획](PRODUCT_SPEC.md) |
| **12-29 R01** | **구현 최대 단순화, 필요한 안정성 유지.** Windows/macOS 로컬 셸에서 실행한 독립 GUI/백그라운드 프로그램은 OS·셸 기본 수명에 맡기고 Sutty가 개별 프로세스를 관리하지 않는다. Sutty 자체 소유 세션/리소스는 정상 정리. #239의 선별 프로세스 수명 관리 단순화 대상; 구현 승인과 QA는 별도. | 소유자 확정 · [#286](https://github.com/yongsoocho/sutty/issues/286) · [#287](https://github.com/yongsoocho/sutty/issues/287) · [PR #239](https://github.com/yongsoocho/sutty/pull/239) |
| **12-29 R02** | **실제 SFTP 이름 충돌만 확인; 나머지 충돌 일괄 적용은 사용자가 직접 체크(기본 OFF) 후 선택할 때만, 현재 전송 배치 한정.** 덮어쓰기·건너뛰기·새 이름, 폴더는 최상위 이름 한 번 지정. 기존 데이터 보호 유지. 재개/저장 상태는 별도 검토. | 소유자 확정 · [#266](https://github.com/yongsoocho/sutty/issues/266) · [#278](https://github.com/yongsoocho/sutty/issues/278) · [#286](https://github.com/yongsoocho/sutty/issues/286) · [#287](https://github.com/yongsoocho/sutty/issues/287) |
| **12-29 R03** | 중단 전송/임시 파일은 보존하고 사용자가 선택할 때만 안전하게 이어받기. 같은 원본 버전·대상·재개 위치 확인, 안전 여부가 불명확하면 재개를 취소하고 처음부터 전송하도록 안내. 필요한 기록과 기존 대상·원본 보호 유지, 자동 복구 엔진·과한 검증/잠금은 확대하지 않는다. | 소유자 확정 · [#286](https://github.com/yongsoocho/sutty/issues/286) · [#287](https://github.com/yongsoocho/sutty/issues/287) · [SFTP 전환·호환성 검토 자료](MIGRATION.md#sftp-workflow-comparison--전환호환성-검토) |
| **12-29 R04** | 단일 창/다중 탭 UX 유도, 명시적 독립 실행 허용. 동일 프로필 설정 공유, 정상 작동하는 기존 동기화·병합/보존 로직 유지; 실시간 동기화 확대·불필요한 재작성 금지. **버전업 시 기존 설정·사용자 데이터 보존**. | 소유자 확정 · [PR #195](https://github.com/yongsoocho/sutty/pull/195) · [PR #205](https://github.com/yongsoocho/sutty/pull/205) · [#286](https://github.com/yongsoocho/sutty/issues/286) · [#287](https://github.com/yongsoocho/sutty/issues/287) |
| **12-29 R05** | 활성 탭/분할 터미널에만 입력·포커스, 패널 열기/닫기 시 자연스러운 포커스 이동, 새 탭에서도 패널 종류·열림·크기 유지. 공통 UI 상태 관리, 세션 데이터 분리, 비동기 접속 완료 시 포커스 탈취 금지. 기존 오입력 방어 유지, 불필요 복제만 최소화. | 소유자 확정 · [PR #141](https://github.com/yongsoocho/sutty/pull/141) · [PR #146](https://github.com/yongsoocho/sutty/pull/146) · [PR #190](https://github.com/yongsoocho/sutty/pull/190) · [PR #275](https://github.com/yongsoocho/sutty/pull/275) · [#286](https://github.com/yongsoocho/sutty/issues/286) · [#287](https://github.com/yongsoocho/sutty/issues/287) |
| **12-29 R06** | 정상 exit은 설정에 따라 자동 닫기, 네트워크 장애·TMOUT 등 비정상 끊김은 탭·출력 유지 및 Disconnected 표시, 수동 재연결. 초기 무출력 실패 탭은 성공 시 정리. 사용자 탭 종료 시 과도한 확인 금지, 진행 중 파일 전송만 필요한 확인 유지(직접 관리 미저장 데이터 보호 유지), vi/vim/nano/tmux 등의 종료 감지/경고 로직 제외. 마지막 탭 기본 Home. | 소유자 확정 · [#251](https://github.com/yongsoocho/sutty/issues/251) · [#285](https://github.com/yongsoocho/sutty/issues/285) · [#286](https://github.com/yongsoocho/sutty/issues/286) · [#287](https://github.com/yongsoocho/sutty/issues/287) |
| **12-29 R07** | 기존 96개 테마·AI 공급자(vLLM 포함)·Command Pack 정상 기능 유지, 불필요 내장 기능 확대 중단. 미검증 공급자는 검증 상태 공개. 향후 오픈소스 성장·기여 개발자 증가에 맞춰 Extension 확장 방향 검토, 현재 추가 구조 개발 없음. 현재 출시 범위 확정; 실제 릴리즈/QA 별도. | 소유자 확정 · [PR #214](https://github.com/yongsoocho/sutty/pull/214) · [PR #254](https://github.com/yongsoocho/sutty/pull/254) · [#286](https://github.com/yongsoocho/sutty/issues/286) · [#287](https://github.com/yongsoocho/sutty/issues/287) |
| **12-29 R08** | 변경 플랫폼의 최소 빌드/핵심 테스트, 문서 전용 앱 빌드 생략, 일반 PR 전체 회귀 반복 금지. 사용자 직접 GUI/실환경 QA, 정식 출시 플랫폼별 빌드·패키징·기본 실행 확인. 보호 규칙/필수 검사는 유지, macOS 현재 수동 빌드 정책은 별도 승인 전 확대하지 않음. | 소유자 확정 · [#286](https://github.com/yongsoocho/sutty/issues/286) · [#287](https://github.com/yongsoocho/sutty/issues/287) · [PR #225](https://github.com/yongsoocho/sutty/pull/225) · [PR #226](https://github.com/yongsoocho/sutty/pull/226) |
| **12-29 R09** | 실제 미사용 코드·리소스만 사용처 검증 후 삭제, 테스트 전용은 필요한 검증 유지하며 이동 검토. 정상 기능·설정/데이터 보존, 코드 줄 수/큰 파일만을 이유로 대규모 리팩토링 금지. 성능·실제 버그·유지보수에 명확한 효용이 있는 최소 변경만. | 소유자 확정 · [#284](https://github.com/yongsoocho/sutty/issues/284) · [#285](https://github.com/yongsoocho/sutty/issues/285) · [#286](https://github.com/yongsoocho/sutty/issues/286) · [#287](https://github.com/yongsoocho/sutty/issues/287) |
| **12-29 R10** | 제품/UX 기획은 PRODUCT_SPEC 단일 기준, 결정 이력은 PLANNING_HISTORY, 이슈는 구현/QA, PR은 R번호·명세 절·영향 플랫폼을 참조. Windows/macOS 코드는 네이티브 독립 유지하고 플랫폼 구현 PR·CI·배포 분리. 문서 중복 정리, 필수 고지·기존 이력 보존. | 소유자 확정 · [#286](https://github.com/yongsoocho/sutty/issues/286) · [#287](https://github.com/yongsoocho/sutty/issues/287) · [공통 기획](PRODUCT_SPEC.md) |
| **12-29 R11** | Multi Command 임의 60초 중단 금지, 실제 연결/실행 정상 중 사용자가 선택한 장시간 작업 계속 실행, 명시 취소/실제 종료·실패·끊김 구분. 기본 대상 0개, 선택된 대상에만 실행, PROD 환경/태그 포함 시 대상과 명령 추가 확인. 비운영 대상 불필요 확인 확대 금지. | 소유자 확정 · [#282](https://github.com/yongsoocho/sutty/issues/282) · [#285](https://github.com/yongsoocho/sutty/issues/285) · [#286](https://github.com/yongsoocho/sutty/issues/286) · [#287](https://github.com/yongsoocho/sutty/issues/287) |
| **12-29 R12** | 동일 앱 내 전송 큐 공유, 별도 앱의 활성 큐는 독립; 설정/중단 전송 기록 보존, 명시적 수동 재개는 R03. 동일 작업 중복 실행·기록/파일 손상만 최소한의 소유권/잠금으로 방지. 실시간 프로세스 간 큐 동기화·분산 잠금 확대 금지, 독립 실행 허용. | 소유자 확정 · [#281](https://github.com/yongsoocho/sutty/issues/281) · [#286](https://github.com/yongsoocho/sutty/issues/286) · [#287](https://github.com/yongsoocho/sutty/issues/287) |
| **12-29 R13** | 사용자 별도 기획 없이 생긴 SSH 세션 상단 4개 버튼(터미널·파일·명령·터널) 및 반복 빈 공간 제거. 기존 패널/Alt+3/4/8/9 접근, 포트 포워딩 세션 메뉴·기능, 주소·경로/연결 상태 유지. SFTP 상태는 해당 패널, 상세 연결 정보는 필요 시 메뉴, 연결 시간은 기본 제외. macOS #270 병합, Windows 잔여 확인. | 소유자 확정 · [#259](https://github.com/yongsoocho/sutty/issues/259) · [#274](https://github.com/yongsoocho/sutty/issues/274) · [PR #270](https://github.com/yongsoocho/sutty/pull/270) · [#286](https://github.com/yongsoocho/sutty/issues/286) · [#287](https://github.com/yongsoocho/sutty/issues/287) |
| **12-29 R14** | 신규 연결 기본 SSH, SSH/Telnet 선택 및 기본 포트 22/23. 기존 양식으로 저장 호스트 명시적 편집/갱신, 다른 호스트 자동 덮어쓰기·자격증명 무단 재사용 방지, 기존 비밀번호 보존. Telnet 직접 연결·저장·기록·수동 재연결, 평문 경고 유지, 별도 화면/관리 체계 금지. 새 공개 기획·이슈·PR에는 회사·상호·타 솔루션/시스템 이름 및 조직별 식별 정보 대신 기능과 동작을 기재. | 소유자 확정 · [#283](https://github.com/yongsoocho/sutty/issues/283) · [#285](https://github.com/yongsoocho/sutty/issues/285) · [#286](https://github.com/yongsoocho/sutty/issues/286) · [#287](https://github.com/yongsoocho/sutty/issues/287) |
| **12-29 R15** | Alt+3 SFTP 화면 개선은 향후 과제로 확정. 현행 UX·기능·단축키·전송 큐 유지, 핵심 기능 안정화 우선. 별도 승인 전 패널 확대·축소 및 탐색/경로/선택 편의·상태 표시 고도화 상세 설계/구현 보류. 불필요한 버튼 추가·전송 엔진 재설계 금지. | 소유자 확정 · [#272](https://github.com/yongsoocho/sutty/issues/272) · [#286](https://github.com/yongsoocho/sutty/issues/286) · [#287](https://github.com/yongsoocho/sutty/issues/287) |
| **12-29 macOS 지원 범위 재확정** | Apple Silicon M 시리즈(M1 및 이후 arm64)만 지원. Intel 기반 Mac의 현재·향후 지원 및 Universal/x86_64 구현·빌드·테스트·배포 계획은 영구 제외. 기존 macOS 전용 네이티브 구현과 Windows 독립 원칙 유지. | 소유자 확정 · [통합 기획 §2](PRODUCT_SPEC.md#2-플랫폼패키징--platform-and-packaging) · [#287](https://github.com/yongsoocho/sutty/issues/287) |
| **12-29 M01** | macOS 기존 키체인 유지. 정식 배포/업데이트는 안정된 동일 서명 신원 유지, 접근 실패 안내와 사용자 재입력/명시적 저장, 기존 비밀번호 임의 삭제·평문 저장 금지. 개발용 시험 빌드 서명 제한을 정식 업데이트와 구분. 초기화 비밀번호 삭제 옵션 기본 OFF 유지, 별도 자격증명 시스템·복잡한 마이그레이션 금지. 정식 서명/공증은 별도 배포 승인. | 소유자 확정 · [#262](https://github.com/yongsoocho/sutty/issues/262) · [#287](https://github.com/yongsoocho/sutty/issues/287) · [통합 기획](PRODUCT_SPEC.md) |
| **12-29 M02** | macOS 최소 지원 버전 14 확정, 13 이하 제외. M 시리즈 arm64 전용 유지, 칩 세대별 구현·불필요한 OS 분기/호환 계층 금지. 실제 호환성 결함만 최소 대응, 전 OS/칩 세대 CI 반복 금지(R08), 실제 검증 범위 별도 표시. | 소유자 확정 · [#287](https://github.com/yongsoocho/sutty/issues/287) · [통합 기획](PRODUCT_SPEC.md) |
| **12-29 R16** | **v0.8.0 원격 인코딩 확정:** 공통 UTF-8 기본값, 새 세션 상속, 세션 헤더 선택 즉시 해당 세션의 이후 디코딩·입력 반영, 이전 화면/스크롤백 유지 및 복구 안 함. 실제 EUC-KR 한글 깨짐과 변환 후 정상 출력에 근거. 호스트별 저장/자동 감지/원본 저장 제외. | 소유자 확정 · [#312](https://github.com/yongsoocho/sutty/issues/312) · [#286](https://github.com/yongsoocho/sutty/issues/286) · [#287](https://github.com/yongsoocho/sutty/issues/287) · [PRODUCT_SPEC §5](PRODUCT_SPEC.md#5-터미널클립보드--terminal) |
| **12-29 R17 · v1.0.0 Standard (12-31 개정으로 대체)** | 흐린 접미사 표시, Tab 수락(입력만)·Enter 별도 실행, OFF/Level 1 기본 ON/Level 2 선택 ON; 성공 명령만 로컬 학습. SQLite 관리·보유량·지원 셸 등은 미확정. 0.8.0 출시 후 별도 승인. | 소유자 확정 · [#300](https://github.com/yongsoocho/sutty/issues/300) · [기존 문서 초안 PR #301](https://github.com/yongsoocho/sutty/pull/301) · [PRODUCT_SPEC §5](PRODUCT_SPEC.md) |
| **12-29 R18 · v2.0.0 Pro** | Standard 경량·기존 AI 유지, Pro 내장 소형 LLM으로 폐쇄망 자체 추론 및 별도 배포/1GB 초과 허용. Level 3 및 Output 분석 목표; 2027년 6월 말 이후 재논의. 세부 기술·일정 미정. | 소유자 확정 · [#299](https://github.com/yongsoocho/sutty/issues/299) · [기존 문서 초안 PR #301](https://github.com/yongsoocho/sutty/pull/301) · [PRODUCT_SPEC §1](PRODUCT_SPEC.md) |
| 12-29 · 번호 충돌 해결 | #301 초안의 Pro R16은 후속 인코딩 R16(#313)과 충돌한다. 이미 확정·구현된 인코딩 R16은 그대로 두고 Standard는 R17 유지, Pro는 R18 새 번호로 기록. 정책 변경 없음. | [#301](https://github.com/yongsoocho/sutty/pull/301) · [#313](https://github.com/yongsoocho/sutty/pull/313) · [#315](https://github.com/yongsoocho/sutty/pull/315) · [#316](https://github.com/yongsoocho/sutty/pull/316) |
| 12-29 · v0.8.0 시험판 | 양 플랫폼 버전/수동 QA 배포 준비 #320 병합, pre.1 태그 기준 확인. 정식 태그 및 실기 QA 완료와 구분. | [#320](https://github.com/yongsoocho/sutty/pull/320) · [v0.8.0-pre.1](https://github.com/yongsoocho/sutty/tree/v0.8.0-pre.1) |
| **12-29 P01 / R06 구체화** | 정상 종료 미확인(원인 불명 Telnet EOF 및 SSH 종료 상태 미확인, TMOUT과 정상 종료 구별 불가 포함)은 탭과 출력 보존. 확실한 정상 종료는 기존 설정, 사용자 X는 기존 닫기 정책. 복잡한 셸/출력 판별 금지. | 소유자 확정 · [#287](https://github.com/yongsoocho/sutty/issues/287) · [#286](https://github.com/yongsoocho/sutty/issues/286) |
| **12-29 R06 B안 재확정 (Standard, Windows/macOS)** | 최근 Enter/Ctrl+D나 SSH 종료 상태 0은 서버의 정상 로그아웃 증거로 충분하지 않다. 정상 여부 불명확 시 탭·출력·복사·수동 재연결 유지(실제 정상 exit도 미확인 시 보존). 외부 호출자 완료와 GUI 수명을 분리하고 기존 설정·명시적 닫기 유지. 최근 입력 시간 기반 추정으로 자동 닫는 동작은 대체 대상; 새 설정/셸·입출력 추적 없음. 대상 버전 TBD, 기존 R06 목적 유지. | 소유자 2026-12-29 KST 확정 · Windows [#338](https://github.com/yongsoocho/sutty/issues/338) · macOS [#329](https://github.com/yongsoocho/sutty/pull/329) · 구현·실기 QA·태그/배포 미완료 |
| **12-29 P02 / R11 구체화** | 저장 호스트 PROD 환경/태그 및 직접 연결의 정확한 기존 호스트 매칭만 사용. Windows/macOS 동작 일치, 불명확한 대상 임의 판단 및 IP 기반 탐지/별도 관리 금지. | 소유자 확정 · [#293](https://github.com/yongsoocho/sutty/pull/293) · [#287](https://github.com/yongsoocho/sutty/issues/287) |
| **12-29 P03·P04 / R16 구체화** | 동일 세션 수동 재연결의 인코딩 상속 및 Commands/Multi Command의 대상별 인코딩 적용. 신규 독립 연결은 전역 기본값. #315/#316의 재연결 기본값·별도 exec UTF-8 제한을 대체; 추가 설정/호스트별 영속화 없음. | 소유자 확정 · [#315](https://github.com/yongsoocho/sutty/pull/315) · [#316](https://github.com/yongsoocho/sutty/pull/316) · [#287](https://github.com/yongsoocho/sutty/issues/287) |
| **12-29 P05 / R19** | 신규 파일은 서버 기본 권한 허용; 권한 변경/조회 불가만으로 차단하지 않음. 비공개 권한 보호 불가/미확인은 업로드 전 주의와 사용자 명시 선택. 기존 대상 보호 유지. #231의 신규 파일 일률 차단 대체. | 소유자 확정 · [#231](https://github.com/yongsoocho/sutty/pull/231) · [#42](https://github.com/yongsoocho/sutty/pull/42) · [#287 N12](https://github.com/yongsoocho/sutty/issues/287) |
| **12-29 P06 / R20** | 손상된 전송 기록은 보존·안내하고 정상 기록과 신규 전송을 보호; 불확실한 중단 작업 자동 복구 금지. | 소유자 확정 · [#287 N10](https://github.com/yongsoocho/sutty/issues/287) |
| **12-29 P07 / R21** | 기존 폴더 전송 링크 제외 동작 유지; 결과에 제외 개수 표시. 링크 전송 엔진 확대 금지. | 소유자 확정 · [#287 N11](https://github.com/yongsoocho/sutty/issues/287) |
| **12-29 P08 / R22** | 외부 편집기 저장 동작은 사용자 선택에 맡기고 별도 경고/형식별 열기 차단 없음. 기존 명시적 서버 반영 및 원본 보호 유지, 실제 Sutty 자체 내용 변형만 수정. #295 차단 정책 대체. | 소유자 결정 · [#295](https://github.com/yongsoocho/sutty/pull/295) · [#287 N4](https://github.com/yongsoocho/sutty/issues/287) |
| **12-29 R23 · 공통 UI 기준** | Windows/macOS 화면 간 일관성을 위해 공통 레이아웃·메뉴/버튼·명칭·동작을 표준 화면과 짧은 명세로 관리. 네이티브 디자인 차이는 허용, 픽셀 일치/새 CI/코드 공통화 없음. R10의 문서 관리 원칙을 보완하며 기존 기능 및 R05/R13/R15 유지. 목표: v0.8.0 QA에서 첫 기준 선정, 이후 UI 개발에 적용. | 소유자 확정 · Standard Windows/macOS · [PRODUCT_SPEC §10](PRODUCT_SPEC.md) · [UI 표준](ui/README.md) · [PR #334](https://github.com/yongsoocho/sutty/pull/334). 문서 뼈대만, 스크린샷 승인/구현/실기 QA/정식 배포 미완. |
| **12-29 R24 · AI 답변 표시** | Standard Windows/macOS 공통, v0.8.1 목표. 읽기 쉬운 서식과 코드 블록별 복사, 원문/보안·전송 유지. 기존 §9 단순 표시를 보완; 스트리밍 제외. | 소유자 명시 승인 · [#327](https://github.com/yongsoocho/sutty/pull/327) · PRODUCT_SPEC §9. Windows 후보·macOS 미반영, QA/태그/출시 별도. |
| **12-29 R25 · 복사/붙여넣기 안내** | Standard Windows/macOS 공통, v0.8.1 목표. 화면/선택 복사 문구 구분, 말풍선 통일·크기/시간 규칙. 기존 §5 안내 표현 보완, 복사 범위/붙여넣기 한도 불변. | 소유자 명시 승인 · [#328](https://github.com/yongsoocho/sutty/pull/328) · PRODUCT_SPEC §5. 구현/실기 QA/출시 별도. |
| **12-29 R26 · Hosts 보기** | Standard Windows/macOS 공통, v0.8.1 목표. 기존 블록형 기본 유지, 목록형 전환 및 선택 저장·Home 인증 정렬. 기존 §6 카드 표현을 보완, 연결·저장 호스트 데이터 정책 불변. | 소유자 명시 승인 · [#331](https://github.com/yongsoocho/sutty/pull/331) · PRODUCT_SPEC §6. Windows 후보·macOS 미반영, QA/태그/출시 별도. |
| **12-30 R15 A안 · Alt+3 파일 화면** | 보류하던 R15 중 기존 기능의 재배치만 승인. 두 목록 동시 표시 유지, 도구 한 줄, 열 제목 정렬, 받을 위치 표시, 접히는 전송 큐, 나머지 동작은 `⋯` 메뉴. 탭 전환 배치(B안)는 채택하지 않음. 전송 엔진·정책·단축키 불변. | 소유자 승인 · Windows 먼저 · [#272](https://github.com/yongsoocho/sutty/issues/272) · PRODUCT_SPEC §7. 실기 QA·macOS·출시 별도. |
| **12-30 R25 · 말풍선 디자인 갱신** | 기존 -2(기본 13→11) 규칙을 -4, 최솟값 6(기본 13→9), 일반 굵기(Regular)로 대체. 앱 테마 연결 버튼과 동일한 GradientStart→GradientEnd 및 AccentForeground 적용. Windows/macOS 공통 명세; 기존 복사/붙여넣기 동작과 시간 규칙 유지. | 소유자 명시 승인 · [#348](https://github.com/yongsoocho/sutty/pull/348) · [#352](https://github.com/yongsoocho/sutty/pull/352) · PRODUCT_SPEC §5. macOS 별도 구현, 실기 QA 및 출시 별도. |
| **12-30 R27 · Windows 먼저, macOS 후속** | 두 플랫폼을 동시에 개발하면서 화면이 자꾸 어긋나, Windows를 먼저 만들고 macOS가 같은 화면을 따르기로 했다. 화면 기준을 Figma와 docs/ui에 함께 둔다. R23의 "별도 디자인 도구 도입 안 함"만 대체하고 나머지 R23은 유지. 목표 버전 TBD. | 소유자 결정 · Standard Windows/macOS · [PRODUCT_SPEC §10](PRODUCT_SPEC.md) · [작업 지침](ui/figma.md) · [Figma](https://www.figma.com/design/80KLJ1uwVcVCp5m2UfyNOR). 기준 후보 캡처 등록, 화면별 승인·macOS 구현·실기 QA 미완. |
| **12-30 R27 · 유효 작업 영역 및 D1~D5 확정** | OS 배율 적용 후 약 1920×1080 이상에 최적화, 작은 창은 핵심 접근과 결함 방지 우선. D1 최소 4행 강제 없음·필요 최소 스크롤, D2 넓은 창 기본 패널 420(폭 1600 이상, 사용자 지정 우선), D3 기존 독립 분기점 1100/960 유지, D4 위아래 배치 서버 위/로컬 아래, D5 최초 1920×1080 논리 단위·작업 영역 제한·이후 사용자 크기 보존. | 소유자 명시 승인 · [PRODUCT_SPEC §10](PRODUCT_SPEC.md) · [작업 지침](ui/figma.md) · README/홈페이지 안내 [#354](https://github.com/yongsoocho/sutty/issues/354). 정책만 확정, 구현/실기 QA/도면·기준 이미지 갱신/출시 별도. |
| **12-30 R07 · vLLM의 macOS 포함** | Windows에 구현되어 출시된 기능은 macOS도 같은 동작으로 포함한다. Windows v0.8.1에 들어 있는 직접 운영 vLLM 서버 연결(주소 입력, 모델 조회·대화, 선택적 키, 주소별 키·대화 분리, 로컬 전용 제한)을 macOS v0.8.1 범위에 넣는다. macOS의 ATS가 막던 `http://도메인` 주소도 Windows와 같이 허용한다. 앱 전체의 ATS http 차단이 해제되지만, 사용자가 입력하는 이 서버 주소 외의 요청은 고정된 https나 이 컴퓨터 주소다. 12-29 R07의 'macOS에 미구현인 vLLM을 이 정책만으로 구현하지 않는다'와 §9의 '자동 구현하지 않는다'를 대체. 새 내장 공급자 확대 중단, 키·대화 메모리 전용, 미검증 표시는 유지. | 소유자 결정 · Standard Windows/macOS · v0.8.1 목표 · PRODUCT_SPEC §9, §10 R07 · Windows [#254](https://github.com/yongsoocho/sutty/pull/254), macOS [#370](https://github.com/yongsoocho/sutty/pull/370). 병합·실제 vLLM 서버 검증·실기 QA·출시 별도. |
| **12-30 R13 · 세션 상태 문구** | 헤더 상태 알약을 로컬·SSH·Telnet 모두 STARTING/RUNNING/DISCONNECTED/FAILED 영어로 고정한다. S02의 CONNECTING/CONNECTED/연결 끊김을 대체하며 기존 macOS 문구를 공통 기준으로 삼는다. 상태 문구는 번역할 필요가 없다는 판단. | 소유자 결정 · Standard Windows/macOS · 목표 버전 TBD · PRODUCT_SPEC §3 R13 · [S02](ui/screens/main-terminal/README.md) · macOS [#370](https://github.com/yongsoocho/sutty/pull/370). Windows 구현·Figma와 기준 캡처 갱신·실기 QA 별도. |

| **12-30 R11 갱신 · #372 P01~P06** | PROD 전용 추가 확인창·시스템 생성 배지/강조/접두사·경고 전용 운영 여부 판별/조회/동기화/매칭 및 해당 미사용 문구·테스트 제거. 기존 환경/태그·사용자 이름·가져오기/내보내기 보존. 모든 대상에 같은 일반 확인(기본 취소), 정확한 대상 고정·기존 터미널 입력 동의·중복 방지·장시간 실행/취소/끊김 정책 유지. 12-29 R11 및 후속 P02의 PROD 전용 정책만 대체. 중복 확인과 유지보수 복잡성 제거 목적. | 소유자 명시 승인 · Standard Windows/macOS · 목표 버전 TBD · [#372](https://github.com/yongsoocho/sutty/issues/372) · [PRODUCT_SPEC §8](PRODUCT_SPEC.md). 구현/병합·포함 태그·Figma/실기 QA/출시 별도. |
| **12-31 · 정보 화면 제작자·라이선스 카드** | 설정 > 정보에서 제작자와 라이선스를 바로 확인할 수 있게 카드를 추가한다. 기존 MIT 정책과 다른 카드는 불변. | 소유자 승인 · Standard · Windows 먼저, macOS 미반영 · 목표 버전 TBD · 이슈/PR 미정 · [PRODUCT_SPEC §10](PRODUCT_SPEC.md) · 실기 QA/출시 별도 |

후속 P01~P08은 Standard Windows/macOS 공통 v0.8.0 후속 QA 후보로 기록한다. 정책 확정이며 구현·병합·실기 QA·정식 배포 승인이나 출시 버전 확정은 아니다.

## 최근 GitHub 근거 인덱스 (2026-12-22~29 UTC 생성 기준)

GitHub 생성일 기준 이 기간의 조회 결과: **93 이슈(2 open), 109 PR(105 merged / 4 closed without merge)**. 기준 main은 dcb78b0. 소유자 대화와 최근 이슈/PR 본문 및 기존 문서를 비교했다. 제목은 일부 고유 제품명·표 구분자를 중립적인 표현으로 정리한 목록이며 원문은 링크에서 확인한다. GitHub 닫힘/병합은 코드 반영이나 이관 기록이며 실제 QA/기획 승인으로 해석하지 않는다. PR 중 미병합은 96, 161, 196, 216; 대체/후속 PR을 확인해야 한다. 이 인덱스는 당시 스냅샷으로, 이후 실시간 상태 복제는 하지 않는다.

### 2026-12-22 ~ 2026-12-23

| 유형 | 제목 / 근거 | 기록 당시 상태 |
| --- | --- | --- |
| Issue | [#86](https://github.com/yongsoocho/sutty/issues/86) [P1][Release] Windows x64 배포 용량 분석 및 최적화 | Closed |
| PR | [#87](https://github.com/yongsoocho/sutty/pull/87) [Release] Windows x64 배포 용량 축소: 미사용 Windows App SDK 구성요소 제외와 single 내부 압축 | Merged |
| Issue | [#88](https://github.com/yongsoocho/sutty/issues/88) [Terminal] SSH·Telnet에서 ANSI 16색·256색·True Color 출력 지원 및 검증 | Closed |
| PR | [#89](https://github.com/yongsoocho/sutty/pull/89) 터미널 SGR 16색·256색·RGB 색상 회귀 테스트 추가 | Merged |
| Issue | [#90](https://github.com/yongsoocho/sutty/issues/90) [AI] 로컬 vLLM 서버 연동 및 OpenAI 호환 API 설정 지원 | Closed |
| PR | [#91](https://github.com/yongsoocho/sutty/pull/91) Release Sutty v0.4.1 for Windows x64 | Merged |
| PR | [#92](https://github.com/yongsoocho/sutty/pull/92) 테마 66개 색상 점검: 고정된 상태색과 탁한 그라데이션 수정, 색상 역할 일원화 | Merged |
| Issue | [#93](https://github.com/yongsoocho/sutty/issues/93) [QA] 첫 접속 흰 화면 제거 및 SVG 로고 로딩 표시 · Alt+1~7 사이드바 순서와 열기/닫기 통일 | Closed |
| PR | [#94](https://github.com/yongsoocho/sutty/pull/94) 터미널 첫 접속 흰 화면 제거와 Sutty 로고 로딩 표시 (#93 QA1) | Merged |
| Issue | [#95](https://github.com/yongsoocho/sutty/issues/95) [P0][SSH QA] 인터넷·AWS EC2 직접 접속 및 기존 SSH 클라이언트 교체 시 키 인증부터 셸 종료까지 검증 | Closed |
| PR | [#96](https://github.com/yongsoocho/sutty/pull/96) [SSH QA] Direct SSH 키 인증과 기존 SSH 클라이언트로 바꾼 단일 EXE의 셸 접속 검증 (#95) | Closed, 미병합 |
| Issue | [#97](https://github.com/yongsoocho/sutty/issues/97) fix: 원격 폴더 트리를 펼쳐도 하위 폴더가 보이지 않음 | Closed |
| PR | [#98](https://github.com/yongsoocho/sutty/pull/98) Alt+1~7을 사이드바 순서에 맞추고 같은 단축키로 패널 열기/닫기 (#93 QA2·3) | Merged |
| PR | [#99](https://github.com/yongsoocho/sutty/pull/99) 터미널 선택 복사·붙여넣기 복구, 복사 말풍선, 빈 출력 복사 기본값 (#93 QA4·7·8) | Merged |
| PR | [#100](https://github.com/yongsoocho/sutty/pull/100) 탭 간격 2 DIP 확대, 작업 경로를 탭에서 상태 줄 왼쪽으로 이동 (#93 QA5·6) | Merged |
| PR | [#101](https://github.com/yongsoocho/sutty/pull/101) 터미널 출력 기본값·드래그 복사·우클릭·Insert 단축키와 복사 말풍선 보완 (#99 대체) | Merged |
| PR | [#102](https://github.com/yongsoocho/sutty/pull/102) docs: v0.4.1 시작 가이드 갱신 및 Sutty 전용 GitHub Pages 홈페이지 추가 | Merged |
| Issue | [#103](https://github.com/yongsoocho/sutty/issues/103) [Website] Sutty 홈페이지 디자인 및 정보 구성 개편 | Closed |
| PR | [#104](https://github.com/yongsoocho/sutty/pull/104) docs: Add an English overview of Sutty’s key features | Merged |
| PR | [#105](https://github.com/yongsoocho/sutty/pull/105) 홈페이지 디자인 개편 및 사용 가이드 페이지 분리 (#103) | Merged |
| Issue | [#106](https://github.com/yongsoocho/sutty/issues/106) [P1][터미널 QA] 기존 SSH 클라이언트 일반 드래그·Alt 사각형 선택 및 Ctrl+Insert 복사 정확성 검증 | Closed |
| PR | [#107](https://github.com/yongsoocho/sutty/pull/107) Alt 선택 시 셸로 방향키가 전송되는 문제 수정 및 드래그 복사 회귀 테스트 추가 (#106) | Merged |
| PR | [#108](https://github.com/yongsoocho/sutty/pull/108) 폴더 트리를 펼쳐도 하위 폴더가 보이지 않는 문제 수정 (#97) | Merged |
| PR | [#109](https://github.com/yongsoocho/sutty/pull/109) Release Sutty v0.5.0 for Windows x64 | Merged |
| Issue | [#110](https://github.com/yongsoocho/sutty/issues/110) [P2][설정] 터미널 글꼴 목록을 대표적인 개발용 고정폭 폰트로 제한 | Closed |
| Issue | [#111](https://github.com/yongsoocho/sutty/issues/111) [P1][회귀] v0.4.1처럼 탭에 저장 이름 또는 호스트명과 IP 자동 표시 · 접속 주소 오른쪽에 작업 경로 배치 | Closed |
| PR | [#112](https://github.com/yongsoocho/sutty/pull/112) 터미널 글꼴 목록을 대표적인 개발용 고정폭 폰트로 제한 (#110) | Merged |
| PR | [#113](https://github.com/yongsoocho/sutty/pull/113) 원격 탭에 저장 이름·호스트명과 주소 자동 표시 복원, 작업 경로를 접속 주소 오른쪽에 배치 (#111) | Merged |
| PR | [#114](https://github.com/yongsoocho/sutty/pull/114) docs: clarify v0.5.x shortcuts and terminal selection in the website guide | Merged |
| Issue | [#115](https://github.com/yongsoocho/sutty/issues/115) [P2][AI][UI/UX] Codex·Claude Code 참고 AI 탭 디자인 개선 (기능 변경 없음) | Closed |
| PR | [#116](https://github.com/yongsoocho/sutty/pull/116) Release Sutty v0.5.1 for Windows x64 | Merged |
| PR | [#117](https://github.com/yongsoocho/sutty/pull/117) AI 탭 디자인 개선: 코드 표시, 오류 상태, 입력창과 설정창 정리 (#115) | Merged |
| PR | [#118](https://github.com/yongsoocho/sutty/pull/118) Release Sutty v0.5.2 for Windows x64 | Merged |

### 2026-12-24 ~ 2026-12-25

| 유형 | 제목 / 근거 | 기록 당시 상태 |
| --- | --- | --- |
| PR | [#119](https://github.com/yongsoocho/sutty/pull/119) 터미널 복사 버튼을 현재 화면 텍스트 복사로 변경, 긴 붙여넣기 확인 추가 | Merged |
| PR | [#120](https://github.com/yongsoocho/sutty/pull/120) Release Sutty v0.6.0 for Windows x64 | Merged |
| Issue | [#121](https://github.com/yongsoocho/sutty/issues/121) [Terminal] Ctrl+₩ 화면 분할 · 탭 드래그 이동 · Ctrl+Shift+₩로 마지막 분할부터 합치기 | Closed |
| PR | [#122](https://github.com/yongsoocho/sutty/pull/122) CI: 필수 검사 유지 및 Windows CI 중복 실행 제거 | Merged |
| Issue | [#123](https://github.com/yongsoocho/sutty/issues/123) [Bug] 터미널 작업 중 화면 중앙에 `Alt+1` 문구가 간헐적으로 표시됨 | Closed |
| Issue | [#124](https://github.com/yongsoocho/sutty/issues/124) [Terminal] 더블클릭으로 단어 선택 시 드래그 없이 즉시 클립보드에 복사 | Closed |
| PR | [#125](https://github.com/yongsoocho/sutty/pull/125) 터미널 화면 분할, 탭 드래그 이동, 마지막 분할부터 합치기 추가 (#121) | Merged |
| PR | [#126](https://github.com/yongsoocho/sutty/pull/126) 터미널에서 더블클릭한 단어를 드래그 없이 즉시 복사 (#124) | Merged |
| PR | [#127](https://github.com/yongsoocho/sutty/pull/127) 터미널 중앙에 Alt+1 자동 툴팁이 표시되는 문제 수정 (#123) | Merged |
| PR | [#128](https://github.com/yongsoocho/sutty/pull/128) 로컬 탭에서 Alt+9가 Files를 열지 않는 문제 수정 | Merged |
| PR | [#129](https://github.com/yongsoocho/sutty/pull/129) 열린 전송 메뉴를 다시 클릭하면 파일 영역이 비는 문제 수정 | Merged |
| PR | [#130](https://github.com/yongsoocho/sutty/pull/130) 설정에서 Dark/Light 모드에 맞는 앱 테마만 표시 | Merged |
| Issue | [#131](https://github.com/yongsoocho/sutty/issues/131) [Terminal] Alt+\ 좌우 분할 · Alt+Shift+\ 상하 분할 · LIFO 분할 해제 단축키 정리 | Closed |
| Issue | [#132](https://github.com/yongsoocho/sutty/issues/132) [Terminal] 화면 분할 방향별 제한: 가로 최대 4열 · 세로 최대 2행 (최대 8영역) | Closed |
| PR | [#133](https://github.com/yongsoocho/sutty/pull/133) 터미널 화면 분할을 최대 4열 × 2행(8영역)으로 확장 (#132) | Merged |
| Issue | [#134](https://github.com/yongsoocho/sutty/issues/134) [Multi/SSH] 16세션 동시 연결 시 일부 점프 경유 세션이 SSH 식별 문자열 수신 전에 종료됨 | Closed |
| Issue | [#135](https://github.com/yongsoocho/sutty/issues/135) [QA][v0.6.0] 12월 24~25일 Windows GUI 검증 결과와 개선 과제 · 복사·포커스·분할 등 결함 6건 | Closed |
| PR | [#136](https://github.com/yongsoocho/sutty/pull/136) 터미널 좌우·상하 분할 단축키 추가 및 기존 매핑 보존 (#131) | Merged |
| PR | [#137](https://github.com/yongsoocho/sutty/pull/137) 16세션 SSH 루프백의 인증 대기 한도 설정 및 연결 실패 진단 개선 (#134) | Merged |
| PR | [#138](https://github.com/yongsoocho/sutty/pull/138) 터미널 복사·붙여넣기와 Hosts 포커스, 좁은 분할 및 AI 캡처 안정성 개선 (#135) | Merged |
| Issue | [#139](https://github.com/yongsoocho/sutty/issues/139) [UI] 상단 탭 바의 화면 분할 아이콘이 새 탭(+) 버튼보다 위로 치우쳐 보임 | Closed |
| PR | [#140](https://github.com/yongsoocho/sutty/pull/140) 탭 바의 화면 분할 아이콘을 새 탭(+)과 같은 높이로 정렬 (#139) | Merged |
| PR | [#141](https://github.com/yongsoocho/sutty/pull/141) 분할 화면에서 Ctrl+Alt+방향키로 인접 영역에 포커스 이동 | Merged |

### 2026-12-26 ~ 2026-12-27

| 유형 | 제목 / 근거 | 기록 당시 상태 |
| --- | --- | --- |
| Issue | [#142](https://github.com/yongsoocho/sutty/issues/142) [P1][분할] Ctrl+Alt+방향키 직후의 첫 글자가 이전 세션에 전달되는 경합 | Closed |
| Issue | [#143](https://github.com/yongsoocho/sutty/issues/143) [AI][GPT] 대화 불가 모델을 목록에서 구분하고 중간에 잘린 응답을 표시하기 | Closed |
| Issue | [#144](https://github.com/yongsoocho/sutty/issues/144) [개선][Multi Command] 같은 이름의 여러 세션을 카드와 실행 확인창에서 구분하기 | Closed |
| Issue | [#145](https://github.com/yongsoocho/sutty/issues/145) [Windows][TUI] 로컬 tmux 분리 후 세션 수명 안내와 단축키 회귀 검사 추가 | Closed |
| PR | [#146](https://github.com/yongsoocho/sutty/pull/146) fix: stabilize pane input routing, multi-command identification and GPT responses | Merged |
| PR | [#147](https://github.com/yongsoocho/sutty/pull/147) docs: Windows 로컬 MSYS2 tmux 세션 유지 한계와 재접속 방법 안내 | Merged |
| Issue | [#148](https://github.com/yongsoocho/sutty/issues/148) [Feature] macOS용 Sutty 개발 — Apple Silicon 및 Intel Mac 지원 | Closed, 통합/중복 |
| Issue | [#149](https://github.com/yongsoocho/sutty/issues/149) [P1][분할] Ctrl+Alt+방향키 직후 한글 IME 확정 문자가 이전 세션으로 전달될 수 있음 | Closed |
| PR | [#150](https://github.com/yongsoocho/sutty/pull/150) fix: 분할 전환 직후 한·영 혼합 입력이 이전 터미널에 남는 문제 수정 | Merged |
| Issue | [#151](https://github.com/yongsoocho/sutty/issues/151) [UI] Alt+6 패널 맨 위로 ‘다중 SFTP 전송’ 섹션 이동 | Closed |
| Issue | [#152](https://github.com/yongsoocho/sutty/issues/152) [Bug][Windows] Alt+1~6 패널 단축키 사용 시 비프음 발생 제보 | Closed |
| Issue | [#153](https://github.com/yongsoocho/sutty/issues/153) [QA][v0.7.0] 배포 전 검토 — 보류 권장: 키보드로 이동할 때 조합 중이던 한글이 사라짐 | Closed |
| PR | [#154](https://github.com/yongsoocho/sutty/pull/154) fix: 0.7.0 배포 전 한글 유실·AI 잘린 응답·화면 문제 수정 | Merged |
| PR | [#155](https://github.com/yongsoocho/sutty/pull/155) fix: Alt 단축키 비프음과 설정에서 돌아온 뒤 키 입력 유실 수정 (#152) | Merged |
| Issue | [#156](https://github.com/yongsoocho/sutty/issues/156) [QA][Windows] Alt 단축키 회귀 확인과 앱 전반의 불필요한 경고음 점검 | Closed |
| PR | [#157](https://github.com/yongsoocho/sutty/pull/157) fix: 탭·새 탭 메뉴·설정 단축키를 길게 눌러도 한 번만 실행 (#156) | Merged |
| PR | [#158](https://github.com/yongsoocho/sutty/pull/158) fix: 개인 키 인증의 숨은 비밀번호 폴백과 시간 초과의 취소 오분류 수정 (#95) | Merged |
| PR | [#159](https://github.com/yongsoocho/sutty/pull/159) docs: 2026-12-25 GUI 리뷰 기록과 화면 추가 | Merged |
| PR | [#160](https://github.com/yongsoocho/sutty/pull/160) fix: 상표를 쓴 테마 4개 이름 변경과 서드파티 고지 추가 (0.7.1) | Merged |
| PR | [#161](https://github.com/yongsoocho/sutty/pull/161) feat: macOS 앱 독립 프로젝트와 기술 검증 PoC (#148) | Closed, 미병합 |
| PR | [#162](https://github.com/yongsoocho/sutty/pull/162) feat: Swift 네이티브 macOS 앱 기반과 로컬 터미널 PoC (#148) | Merged |
| PR | [#163](https://github.com/yongsoocho/sutty/pull/163) feat: macOS 앱의 SSH, Telnet, 탭과 분할 (#148) | Merged |
| Issue | [#164](https://github.com/yongsoocho/sutty/issues/164) [CI/Architecture] Windows/macOS 완전 독립 및 플랫폼별 최소 CI 운영 | Closed |
| PR | [#165](https://github.com/yongsoocho/sutty/pull/165) ci: Windows와 macOS PR 검사 분리 및 필수 검사 유지 (#164) | Merged |
| PR | [#166](https://github.com/yongsoocho/sutty/pull/166) feat: Windows v0.7.1의 화면과 기능을 macOS 앱으로 포팅 (#148) | Merged |
| Issue | [#167](https://github.com/yongsoocho/sutty/issues/167) [Bug][macOS] 한글 자판에서 Ctrl 조합이 전송되지 않음 · 조합 순서와 SSH 연결 대기 문제 | Closed |
| PR | [#168](https://github.com/yongsoocho/sutty/pull/168) fix(macOS): SFTP 초기 폴더 확인 대기 방지 및 두벌식 단축키 회귀 검사 확대 (#167) | Merged |
| PR | [#169](https://github.com/yongsoocho/sutty/pull/169) fix(macOS): 분할 화면의 포커스 테두리를 탭 바 아래에만 표시 | Merged |
| PR | [#170](https://github.com/yongsoocho/sutty/pull/170) feat: 홈페이지 OS별 다운로드와 macOS 첫 실행 안내, 단축키 정리 | Merged |
| Issue | [#171](https://github.com/yongsoocho/sutty/issues/171) [Windows][SFTP] 두 프로세스가 동시에 저장하면 다른 전송의 재개 기록까지 사라집니다 | Closed |
| Issue | [#172](https://github.com/yongsoocho/sutty/issues/172) [Windows][터미널] Ctrl+숫자로 탭을 전환한 직후 첫 글자가 누락됩니다 | Closed |
| Issue | [#173](https://github.com/yongsoocho/sutty/issues/173) [Windows][AI 채팅] Alt+5로 채팅을 열어도 질문 대신 활성 터미널에 입력됩니다 | Closed |
| Issue | [#174](https://github.com/yongsoocho/sutty/issues/174) [Windows][AI 채팅] 하단 패널에서 새 대화의 모델 선택과 전송 버튼이 창 밖으로 밀립니다 | Closed |
| Issue | [#175](https://github.com/yongsoocho/sutty/issues/175) [Windows][테스트] headless SSH 루프백 검사가 실제 사용자 프로필의 SFTP 재개 파일을 씁니다 | Closed |
| Issue | [#176](https://github.com/yongsoocho/sutty/issues/176) [Windows][다중 명령] 2페이지에 1페이지 카드가 남아 실제 선택 대상과 체크 표시가 다릅니다 | Closed |
| Issue | [#177](https://github.com/yongsoocho/sutty/issues/177) [P1][Bug][macOS] 확인창에 첫 항목만 표시됨 — 덮어쓰기·폴더 삭제·권한·터널·검색을 쓸 수 없음 | Closed |
| Issue | [#178](https://github.com/yongsoocho/sutty/issues/178) [P1][Bug][macOS] 다중 명령: 대상 선택과 실행 결과가 카드에 표시되지 않음 | Closed |
| Issue | [#179](https://github.com/yongsoocho/sutty/issues/179) [P1][Bug][macOS] 다중 명령 화면에서 입력한 글자가 가려진 터미널에서 실행됨 | Closed |
| Issue | [#180](https://github.com/yongsoocho/sutty/issues/180) [P2][Bug][macOS] SFTP로 내려받은 한글 파일명의 자모가 분리됨 (NFC → NFD) | Closed |
| Issue | [#181](https://github.com/yongsoocho/sutty/issues/181) [P2][Bug][macOS] 탭을 오른쪽으로 끌면 한 칸 덜 이동함 | Closed |
| Issue | [#182](https://github.com/yongsoocho/sutty/issues/182) [P2][Bug][macOS] 작은 창에서 전송 화면의 파일 목록이 보이지 않음 | Closed |
| Issue | [#183](https://github.com/yongsoocho/sutty/issues/183) [P3][macOS] 전반 테스트에서 확인한 작은 문제 8건 — 안내 문구, 새 셸 표시, 기본 명령 등 | Closed |
| Issue | [#184](https://github.com/yongsoocho/sutty/issues/184) [Windows][터미널] 창을 최소화했다가 복원하면 터미널을 클릭할 때까지 키보드 입력이 들어가지 않습니다 | Closed |
| Issue | [#185](https://github.com/yongsoocho/sutty/issues/185) [Windows][설정] 창을 두 개 열면 한쪽에서 바꾼 설정을 다른 창이 이전 값으로 덮어씁니다 | Closed |
| Issue | [#186](https://github.com/yongsoocho/sutty/issues/186) [Windows][설정] 시작할 때 settings.json을 읽지 못하면 이후 저장에서 모든 설정이 기본값으로 바뀝니다 | Closed |
| Issue | [#187](https://github.com/yongsoocho/sutty/issues/187) [Windows][접근성] 세션 탭과 설정 입력란 17개에 접근성 이름이 없습니다 | Closed |
| PR | [#188](https://github.com/yongsoocho/sutty/pull/188) fix: 창을 최소화했다가 복원해도 터미널에 바로 입력 (#184) | Merged |
| PR | [#189](https://github.com/yongsoocho/sutty/pull/189) fix: 페이지 이동과 탭 추가·닫기 후 다중 명령 카드를 실제 대상과 일치 (#176) | Merged |
| PR | [#190](https://github.com/yongsoocho/sutty/pull/190) fix: 탭 전환과 패널을 닫은 직후의 첫 글자를 터미널에 전달 (#172) | Merged |
| PR | [#191](https://github.com/yongsoocho/sutty/pull/191) fix: Alt+5와 새 대화에서 질문 입력칸에 바로 입력 (#173) | Merged |
| PR | [#192](https://github.com/yongsoocho/sutty/pull/192) fix: 하단 AI 채팅의 빈 대화에서도 모델 선택과 전송 버튼 표시 (#174) | Merged |
| PR | [#193](https://github.com/yongsoocho/sutty/pull/193) fix: 여러 프로세스와 잠긴 파일에서도 다른 전송의 재개 기록 유지 (#171) | Merged |
| PR | [#194](https://github.com/yongsoocho/sutty/pull/194) test: SSH 루프백 검사의 재개 기록을 테스트 폴더에만 저장 (#175) | Merged |
| PR | [#195](https://github.com/yongsoocho/sutty/pull/195) fix: 여러 창에서 바꾼 설정을 서로 덮어쓰지 않도록 병합 (#185) | Merged |
| PR | [#196](https://github.com/yongsoocho/sutty/pull/196) fix: 시작할 때 읽지 못한 settings.json을 기본값으로 덮어쓰지 않음 (#186) | Closed, 미병합 |
| PR | [#197](https://github.com/yongsoocho/sutty/pull/197) fix: 세션 탭과 설정 입력란에 접근성 이름 추가 (#187) | Merged |
| Issue | [#198](https://github.com/yongsoocho/sutty/issues/198) [Windows][설정] Alt+7로 설정을 여는 동안 입력한 글자가 가려지는 터미널로 전달됩니다 | Closed |

### 2026-12-28 ~ 2026-12-29

| 유형 | 제목 / 근거 | 기록 당시 상태 |
| --- | --- | --- |
| Issue | [#199](https://github.com/yongsoocho/sutty/issues/199) Keep Sutty open after closing the last session; add optional auto-exit setting | Closed |
| PR | [#200](https://github.com/yongsoocho/sutty/pull/200) fix: 설정과 다중 명령을 여는 동안의 입력이 셸로 가지 않게 함 (#198) | Merged |
| PR | [#201](https://github.com/yongsoocho/sutty/pull/201) feat: 마지막 세션을 닫으면 Sutty를 종료하는 선택 설정 추가 (#199) | Merged |
| Issue | [#202](https://github.com/yongsoocho/sutty/issues/202) [Windows][Bug] Alt+Tab 및 작업표시줄에 표시되는 메인 창 제목을 sutty로 고정 | Closed |
| PR | [#203](https://github.com/yongsoocho/sutty/pull/203) fix: Alt+Tab과 작업표시줄의 창 제목을 sutty로 고정하고 회귀 검사 추가 (#202) | Merged |
| PR | [#204](https://github.com/yongsoocho/sutty/pull/204) fix: #196 리뷰 반영 — 설정 파일을 직접 읽어 없음과 읽기 실패를 구분 (#186) | Merged |
| PR | [#205](https://github.com/yongsoocho/sutty/pull/205) fix: #195 리뷰 반영 — 분할 단축키 충돌은 나중에 저장한 창 우선, #196 통합 (#185) | Merged |
| PR | [#206](https://github.com/yongsoocho/sutty/pull/206) fix: #191 리뷰 반영 — 지난 포커스 요청이 새 요청을 취소하지 않게 함 (#173) | Merged |
| Issue | [#207](https://github.com/yongsoocho/sutty/issues/207) [Windows][Bug] 4K/HiDPI 작업표시줄·Alt+Tab 아이콘 흐림 개선 및 다중 해상도 ICO 적용 | Closed |
| PR | [#208](https://github.com/yongsoocho/sutty/pull/208) fix: #193 리뷰 반영 — 끝난 전송의 재개 기록 정리 실패가 결과를 바꾸지 않음 (#171) | Merged |
| PR | [#209](https://github.com/yongsoocho/sutty/pull/209) fix: Windows 아이콘을 크기별 다중 프레임 ICO로 교체 (#207) | Merged |
| PR | [#210](https://github.com/yongsoocho/sutty/pull/210) fix: #193 리뷰 반영 — 끝난 전송은 자신의 재개 기록만 정리, 잠금 대기 중 취소 처리 (#171) | Merged |
| PR | [#211](https://github.com/yongsoocho/sutty/pull/211) chore: #196 브랜치에 최신 main 병합 (#186) | Merged |
| PR | [#212](https://github.com/yongsoocho/sutty/pull/212) chore: #195 브랜치에 최신 main과 #196 병합 (#185) | Merged |
| PR | [#213](https://github.com/yongsoocho/sutty/pull/213) chore: #191 브랜치에 최신 main 병합 (#173) | Merged |
| PR | [#214](https://github.com/yongsoocho/sutty/pull/214) feat: 테마 60개를 Sutty 고유 이름으로 바꾸고 직접 디자인한 테마 30개 추가 | Merged |
| PR | [#215](https://github.com/yongsoocho/sutty/pull/215) fix(macOS): 확인창에 첫 항목만 나오는 문제와 다중 명령의 선택·결과·키보드 입력 수정 (#177, #178, #179) | Merged |
| PR | [#216](https://github.com/yongsoocho/sutty/pull/216) Reduce PR CI to platform builds and essential checks | Closed, 미병합 |
| Issue | [#217](https://github.com/yongsoocho/sutty/issues/217) [P2][Bug][macOS] Windows에서 오늘 고친 문제 중 macOS에도 있는 4건 — 마지막 탭, 설정 덮어쓰기, 재개 기록, 확인창 뒤 포커스 | Closed |
| Issue | [#218](https://github.com/yongsoocho/sutty/issues/218) [P2][Bug][macOS] SFTP로 새로 전송한 파일이 원본 권한을 잃음 (0600 → 0644, 실행 권한 소실) | Closed |
| Issue | [#219](https://github.com/yongsoocho/sutty/issues/219) [P2][macOS] 터널 다중 연결 시 파일 디스크립터 고갈, 끊긴 네트워크 감지 지연 — 실행 확인 필요 | Closed |
| Issue | [#220](https://github.com/yongsoocho/sutty/issues/220) [P3][Bug][macOS] 셸이 끝나 탭이 자동으로 닫힐 때 진행 중인 전송이 확인 없이 끊김 | Closed |
| Issue | [#221](https://github.com/yongsoocho/sutty/issues/221) [P3][macOS] 실패한 전송을 큐에서 지울 수 없어 연결할 때마다 다시 나타남 | Closed |
| Issue | [#222](https://github.com/yongsoocho/sutty/issues/222) [P3][macOS] 호스트가 사라진 뒤에도 키체인에 비밀번호가 남고 지울 방법이 없음 | Closed |
| Issue | [#223](https://github.com/yongsoocho/sutty/issues/223) [P3][Bug][macOS] 대소문자만 다른 이름의 파일을 폴더로 내려받으면 한쪽이 덮어써짐 | Closed |
| PR | [#224](https://github.com/yongsoocho/sutty/pull/224) fix(macOS): 마지막 탭, 설정 덮어쓰기, 재개 기록, 확인창 뒤 포커스 — Windows에서 고친 문제 반영 (#217) | Merged |
| PR | [#225](https://github.com/yongsoocho/sutty/pull/225) Reduce PR CI to platform builds and essential checks | Merged |
| PR | [#226](https://github.com/yongsoocho/sutty/pull/226) Move hosted macOS builds out of automatic PR CI | Merged |
| PR | [#227](https://github.com/yongsoocho/sutty/pull/227) feat: Windows에 새 SSH 연결·탭 닫기·재연결 단축키 추가 | Merged |
| PR | [#228](https://github.com/yongsoocho/sutty/pull/228) fix(macOS): 터미널·탭·명령의 입력 유실과 멈춤 수정 (#178, #181, #183, #220) | Merged |
| PR | [#229](https://github.com/yongsoocho/sutty/pull/229) fix(macOS): 저장 호스트 덮어쓰기, 연결 끊김과 멈춤 수정 (#183, #219, #222) | Merged |
| PR | [#230](https://github.com/yongsoocho/sutty/pull/230) refactor(macOS): 쓰지 않는 코드 제거 | Merged |
| PR | [#231](https://github.com/yongsoocho/sutty/pull/231) fix(macOS): SFTP 전송과 파일 목록의 데이터 유실·실패·멈춤 수정 (#180, #182, #218, #221, #223) | Merged |
| Issue | [#232](https://github.com/yongsoocho/sutty/issues/232) [Release][macOS] 0.7.2 출시 전 Mac에서 손으로 확인할 항목 | Closed, 통합/중복 |
| PR | [#233](https://github.com/yongsoocho/sutty/pull/233) fix: 연결 실패 안내가 겹치면 앱이 종료되고 연결 중인 탭을 닫아도 취소되지 않는 문제 수정 | Merged |
| PR | [#234](https://github.com/yongsoocho/sutty/pull/234) fix: SFTP 링크 삭제·권한 변경·폴더 전송에서 파일이 손상되거나 중복되는 문제 수정 | Merged |
| PR | [#235](https://github.com/yongsoocho/sutty/pull/235) fix: 창을 두 개 열면 저장된 비밀번호가 사라지는 문제와 저장 호스트·가져오기 오류 수정 | Merged |
| PR | [#236](https://github.com/yongsoocho/sutty/pull/236) fix: OTP 15초 제한과 끊긴 뒤에도 연결됨으로 남는 탭 등 SSH 연결 문제 수정 | Merged |
| PR | [#237](https://github.com/yongsoocho/sutty/pull/237) fix: 그래픽 프로세스가 재시작되면 모든 터미널이 멈추는 문제 등 터미널 안정성 수정 | Merged |
| PR | [#238](https://github.com/yongsoocho/sutty/pull/238) fix: 탭 전환 뒤 비는 파일 영역과 복원 중 탭 변경 등 화면 상태 문제 수정 | Merged |
| PR | [#239](https://github.com/yongsoocho/sutty/pull/239) feat: 로컬 탭을 닫아도 그 탭에서 연 프로그램은 계속 실행 (설정으로 변경 가능) | Merged |
| PR | [#240](https://github.com/yongsoocho/sutty/pull/240) fix(macOS): 긴 AI 질문, API 키 공백, 설정 위 확인창의 Esc 처리 | Merged |
| PR | [#241](https://github.com/yongsoocho/sutty/pull/241) fix: 이미 열린 연결 안내도 탭·창과 함께 닫고 연결 감시 토큰 해제 (#233, #236 후속) | Merged |
| Issue | [#242](https://github.com/yongsoocho/sutty/issues/242) [P1][Bug][Windows] Hosts 카드에 다른 호스트의 이름이 표시되어 엉뚱한 서버에 접속하거나 삭제할 수 있음 | Closed |
| Issue | [#243](https://github.com/yongsoocho/sutty/issues/243) [P1][Bug][Windows] 비밀번호·호스트 키 안내창이 열린 상태에서 창을 닫으면 앱이 비정상 종료됨 | Closed |
| Issue | [#244](https://github.com/yongsoocho/sutty/issues/244) [P2][Bug][Windows] 새 SSH 연결을 열어도 주소 칸에 포커스가 가지 않아 입력한 글자가 셸로 가거나 사라짐 | Closed |
| Issue | [#245](https://github.com/yongsoocho/sutty/issues/245) [P3][Windows][접근성] 파일 목록 행이 클래스 이름으로 읽히고 이름 없는 입력칸이 남아 있음 | Closed, 통합/중복 |
| Issue | [#246](https://github.com/yongsoocho/sutty/issues/246) [P3][Windows] Hosts에서 저장 호스트를 열면 연결된 뒤에도 키보드가 검색창에 남음 | Closed, 통합/중복 |
| Issue | [#247](https://github.com/yongsoocho/sutty/issues/247) [P3][Windows] 단축키로 패널을 바꾸면 포커스가 홈 아이콘으로 가서 Enter가 Home을 엶 | Closed, 통합/중복 |
| Issue | [#248](https://github.com/yongsoocho/sutty/issues/248) [P3][Windows] 화면을 분할해 탭 줄이 좁아지면 선택한 탭이 보이지 않음 | Closed, 통합/중복 |
| Issue | [#249](https://github.com/yongsoocho/sutty/issues/249) [P3][Windows] 0.7.2 GUI 테스트에서 확인한 작은 화면 문제 7건 | Closed, 통합/중복 |
| Issue | [#250](https://github.com/yongsoocho/sutty/issues/250) [P3][Windows] 자동 입력 도구가 터미널에 첫 입력을 보내면 모든 글자가 첫 글자로 바뀜 | Closed, 통합/중복 |
| Issue | [#251](https://github.com/yongsoocho/sutty/issues/251) [제안][Windows] 재연결에 성공하면 연결하지 못했던 이전 탭 정리 | Closed, 통합/중복 |
| Issue | [#252](https://github.com/yongsoocho/sutty/issues/252) [macOS][UI/UX] 앱 아이콘 그림자 및 네이티브 입체감 개선 | Closed |
| PR | [#253](https://github.com/yongsoocho/sutty/pull/253) fix: Hosts 카드가 다른 호스트로 접속되는 문제와 안내창이 열린 채 닫을 때의 비정상 종료 수정 (#242, #243, #244) | Merged |
| PR | [#254](https://github.com/yongsoocho/sutty/pull/254) feat: AI 채팅에서 직접 운영하는 vLLM 서버 사용 (#90) | Merged |
| PR | [#255](https://github.com/yongsoocho/sutty/pull/255) chore: Windows 버전을 0.7.2로 변경 | Merged |
| Issue | [#256](https://github.com/yongsoocho/sutty/issues/256) [Windows][UI/UX] 작업표시줄·Alt+Tab·Win+Tab 아이콘의 sutty 글자를 흰색으로 변경 | Closed |
| PR | [#257](https://github.com/yongsoocho/sutty/pull/257) feat: macOS 앱 아이콘에 은은한 그림자와 입체감 추가 (#252) | Merged |
| PR | [#258](https://github.com/yongsoocho/sutty/pull/258) feat: Windows 아이콘 글자를 흰색으로 바꾸고 아이콘·앱·홈페이지 로고에 테두리 추가 (#256) | Merged |
| Issue | [#259](https://github.com/yongsoocho/sutty/issues/259) [기획][Windows/macOS] SSH 세션 우측 상단 버튼 4개 제거 및 기존 패널 활용 | Closed, 통합/중복 |
| Issue | [#260](https://github.com/yongsoocho/sutty/issues/260) [P3][macOS] 0.7.2 GUI 테스트에서 확인한 작은 화면 문제 4건 | Closed, 통합/중복 |
| Issue | [#261](https://github.com/yongsoocho/sutty/issues/261) [P3][Bug][macOS] 패널이 열린 채 시작하면 첫 셸의 첫 줄에 %가 남음 (#183 남은 부분) | Closed, 통합/중복 |
| Issue | [#262](https://github.com/yongsoocho/sutty/issues/262) [P1][Release][macOS] 업데이트하면 이전 버전이 키체인에 저장한 비밀번호를 읽거나 지우지 못함 — ad hoc 서명 | Closed, 통합/중복 |
| Issue | [#263](https://github.com/yongsoocho/sutty/issues/263) [P3][Bug] 다시 연결한 뒤 이어받을 전송이 0%로 표시됨 | Closed, 통합/중복 |
| Issue | [#264](https://github.com/yongsoocho/sutty/issues/264) [P3][UI] 파일 전송 안내 문구가 성공이어도 빨간색으로 표시됨 | Closed, 통합/중복 |
| Issue | [#265](https://github.com/yongsoocho/sutty/issues/265) [P3][Bug][macOS] 이미 저장한 서버에 다시 연결하면 저장을 또 물어 호스트가 중복됨 | Closed, 통합/중복 |
| Issue | [#266](https://github.com/yongsoocho/sutty/issues/266) [제안] 여러 파일 전송: 같은 이름 처리 방법을 한 번만 묻기 | Closed, 통합/중복 |
| PR | [#267](https://github.com/yongsoocho/sutty/pull/267) fix(macOS): macOS 기본 메뉴도 앱에서 고른 언어로 표시 (#183) | Merged |
| PR | [#268](https://github.com/yongsoocho/sutty/pull/268) chore(macOS): 버전을 0.7.2로 변경 | Merged |
| PR | [#269](https://github.com/yongsoocho/sutty/pull/269) fix: 그림자가 없는 로고와 아이콘의 테두리 제거 (#256) | Merged |
| PR | [#270](https://github.com/yongsoocho/sutty/pull/270) fix(macOS): SSH 세션 오른쪽 위의 전환 버튼 제거 (#259) | Merged |
| Issue | [#271](https://github.com/yongsoocho/sutty/issues/271) [macOS][Bug] 새 탭 생성 시 열린 오른쪽 패널이 자동으로 닫히는 문제 | Closed |
| Issue | [#272](https://github.com/yongsoocho/sutty/issues/272) [Windows][UX] Alt+3 SFTP 화면 UI/UX 고도화 — 파일 탐색 및 전송 작업 효율 개선 | Closed, 통합/중복 |
| PR | [#273](https://github.com/yongsoocho/sutty/pull/273) fix(macOS): 인자로 연 창이 닫히지 않고 멈추는 문제 수정 | Merged |
| Issue | [#274](https://github.com/yongsoocho/sutty/issues/274) [제안][macOS] SSH 탭의 연결 시간·SFTP 상태·연결 정보·작업 기록을 어디에 표시할지 결정 | Closed, 통합/중복 |
| PR | [#275](https://github.com/yongsoocho/sutty/pull/275) fix(macOS): 새 탭을 열어도 오른쪽 패널 유지, SSH 탭의 정보 줄을 로컬 탭과 통일 (#271) | Merged |
| PR | [#276](https://github.com/yongsoocho/sutty/pull/276) fix(macOS): 새 터미널이 늦게 놓여도 키보드를 받게 수정 | Merged |
| PR | [#277](https://github.com/yongsoocho/sutty/pull/277) fix(macOS): Xcode 26.6에서 앱과 테스트가 빌드되게 수정 | Merged |
| Issue | [#278](https://github.com/yongsoocho/sutty/issues/278) [P3][macOS] SFTP '새 이름으로 저장' 작업의 강제 종료 후 재개 시 중복 복사 방지 | Closed, 통합/중복 |
| Issue | [#279](https://github.com/yongsoocho/sutty/issues/279) [P2][macOS] 다중 명령 화면에서 새 터미널 탭을 생성하면 활성 탭이 보이지 않음 | Closed, 통합/중복 |
| Issue | [#280](https://github.com/yongsoocho/sutty/issues/280) [P3][Test][macOS] 단위 테스트 강제 중단 시 테스트용 sshd와 임시 키 폴더 정리 | Closed, 통합/중복 |
| Issue | [#281](https://github.com/yongsoocho/sutty/issues/281) [P2][macOS] 여러 Sutty 프로세스가 동일 SFTP 전송 큐를 덮어쓰거나 중복 실행할 수 있음 | Closed, 통합/중복 |
| Issue | [#282](https://github.com/yongsoocho/sutty/issues/282) [P2][macOS] 다중 명령이 60초가 지나면 실행 중인 작업을 끊음 | Closed, 통합/중복 |
| Issue | [#283](https://github.com/yongsoocho/sutty/issues/283) [제안][macOS] 저장 호스트의 연결 정보 편집, 화면에서 Telnet 열기 | Closed, 통합/중복 |
| Issue | [#284](https://github.com/yongsoocho/sutty/issues/284) [정리] 12월 24~28일 PR 점검 — 과한 구현, 남은 코드, 코드와 다른 문서 | Closed, 통합/중복 |
| Issue | [#285](https://github.com/yongsoocho/sutty/issues/285) [QA][v0.7.2] Windows 릴리즈 전 전수검사 — 보류 권장: 저장 호스트 덮어쓰기 회귀, 출력이 많을 때 터미널 초기화, 끊기면 사라지는 탭 | Closed, 통합/중복 |
| Issue | [#286](https://github.com/yongsoocho/sutty/issues/286) [Windows][통합] 단순화·핵심 버그·UX 재기획 — 단일 백로그 (구현 보류) | Open |
| Issue | [#287](https://github.com/yongsoocho/sutty/issues/287) [macOS][통합] 단순화·핵심 버그·UX 재기획 — 단일 백로그 (구현 보류) | Open |

## 앞으로 추가할 기록

사용자가 기획을 확정한 날에 [통합 제품 기획](PRODUCT_SPEC.md)의 정책과 위 결정 이력을 함께 갱신한다. **기록 필수 항목:** 결정 날짜(KST), 목표 버전(미정 가능), Standard/Pro 및 영향 플랫폼, 정책 ID/명세 절, 추가·변경·폐기 및 이유, 기본값/제외 범위, 원본 이슈/PR 링크, 상태(확정/제안/보류/대체). 기획과 구현 병합일, 포함 태그(커밋 및 날짜), 실제 배포/QA 상태는 별개로 기록한다. 출시에 맞춰 버전별 표를 갱신한다. 이전 행이나 ID는 삭제·재사용하지 않고 후속 기록에서 무엇이 대체됐는지 연결한다. 미승인 안건은 백로그에 남기고 날짜·목표 버전이 불명확하면 미확정으로 표기한다. 코드 병합 및 실기 검증 상태는 GitHub 원본으로 확인하며 인덱스를 매 PR마다 다시 생성하지 않는다. 새 공개 기록에 타 솔루션·회사명 및 민감 정보를 추가하지 않는다.

### 2026-12-31 KST · Standard 1.0.0 · R17 개정 (Windows 우선, macOS arm64 후속)

셸 경로 완성과 키 충돌을 줄이고 개인 명령을 보관하지 않기 위해 12-29의 Tab·DB 사전·성공 이력 안을 대체한다. 내장 JSON과 화면 프롬프트 패턴, Ctrl+; 수락으로 전환한다. [현행 결정 및 미결 사항](PRODUCT_SPEC.md#r17--standard-100-터미널-인라인-자동완성) · [이전 기획 #367](https://github.com/yongsoocho/sutty/issues/367) · [시험 구현 #369](https://github.com/yongsoocho/sutty/pull/369) · [신규 작업 #389](https://github.com/yongsoocho/sutty/issues/389) · [지원 확대 #388](https://github.com/yongsoocho/sutty/issues/388). 문서 결정이며 구현·실기 검증·배포 기록과 구분한다.

#### R17 사용 흐름까지 공통 명세 보강 · #390 / #389

- 2026-12-31 KST, 소유자가 확인한 UI·사용 순서·판정 예시·사전 구조를 [PRODUCT_SPEC §5 R17](PRODUCT_SPEC.md#r17--standard-100-터미널-인라인-자동완성)에 순서대로 정리한다. 접속 → 최초 프롬프트의 고정/가변 부분 구분 → 현재 화면의 직접 입력 2글자 → 통합 사전 접두어 후보 1개 → 유효한 실제 표시 → Ctrl+; 접미사 1회 수락 → 직접 Enter 실행 → 기존 정상 프롬프트와 새 입력 복귀. 수락하지 않은 입력과 완료 후 재추천 중지, 에코 대조 제외, 미인식 생략, 세션 이동/스크롤/인증·비셸 입력 예외도 같은 절의 표로 추적한다.
- 키 수락 방식 변경은 기존 셸의 Tab/Shift+Tab/Esc/방향키/일반 세미콜론과 구분한다. 후보 없는 전용 조합의 무동작/기존 전달 정책, 키 재지정 UI, macOS 대응 키는 미결로 유지한다. 추천 후보가 보이지 않거나 유효하지 않으면 접미사를 삽입하지 않는 조건은 확정이다.
- 사전 구조·배포 내장·정적 순위, Level 2/SQLite 학습 제외, 기존 Commands 및 사용자 데이터 보존, Windows 성공 후 macOS 포팅·독립 QA, 미인식 후속 [#388](https://github.com/yongsoocho/sutty/issues/388)를 한 명세에서 확인할 수 있도록 한다. 과거 정책과 대화 이력을 바꾸거나 신규 기능을 확정하는 작업은 아니며 실제 구현·실기·배포 검증은 모두 별도다.
- 2026-12-31 KST · 추적 보강: #369 고정 커밋의 실제 Level 1 JavaScript 배열과 Level 2 SQLite 성공 이력을 구분하고, 사용자의 사전/배포/업데이트 질의와 R17 개정 이유를 AS-IS/TO-BE 표로 보존한다. 같은 세션의 경로 이동·Tab·수락·DB 콘솔 진입/복귀·스크롤·미인식 흐름 및 데이터 수명 예시를 추가했다. [TERM-011](REQUIREMENTS.md#terminal--터미널)은 Planned, S01/S02/S14는 미래 동작 참조만 추가하고 기존 화면 후보의 승인 상태는 변경하지 않았다. R17 미결 사항·기능/QA/출시 상태는 그대로다.
- 2026-12-31 KST · R17 수락 키 정책 소유자 추가 확정: 실제 표시된 유효 후보가 있는 때에만 Ctrl+; 또는 사용자 지정 수락 키를 소비한다. 후보가 없거나 수락 불가 상태일 때 기존 입력 경로 유지. 사용자 수락 키 변경 가능(기본값 권장), 기존 단축키 설정 UX 사용. 직전의 후보 없음 무동작 권고 및 재지정 여부 미결을 대체한다. macOS는 손 이동과 충돌 최소를 위해 동일한 Control+; 권고안을 기록하되 소유자 승인 대기. [PRODUCT_SPEC §5 R17](PRODUCT_SPEC.md#r17--standard-100-터미널-인라인-자동완성), #390, #389, TERM-011. 문서 결정만 반영, 실제 구현·QA·출시 미검증.
- 2026-12-31 KST · R17 최종 공통기획 확정: 소유자가 macOS 기본 수락 키도 Control+; (⌃;)로 확정. 이전 승인 대기 권고를 대체한다. 두 플랫폼의 유효한 실제 표시 후보에서만 키 소비, 후보 없음/무효/OFF 기존 경로, 수락 조합 변경 가능(기본값 권장). 나머지 사전 세부 구성·화면·프롬프트 호환·키 충돌·성능은 확정된 R17에 따라 구현/QA에서 확인하며 새 기능 결정이 아니다. [PRODUCT_SPEC §5 R17](PRODUCT_SPEC.md#r17--standard-100-터미널-인라인-자동완성) · #390 · #389 · TERM-011. 기획 종료, 구현·QA 및 소유자의 출시 승인은 별도. 미인식 프롬프트는 #388로 후속 추적.
- 2026-12-31 KST · R17 사전 범위 소유자 확정 ([#397](https://github.com/yongsoocho/sutty/pull/397)): A(필수 인자 대기형 변경 명령), B(단일 조회 파이프), C(일반 Unix 셸 단일 sudo 접두어) 모두 승인. 종전 조회 전용 제한과 일상 운영 명령의 이름 단위 일괄 금지를 대체하고 조회 우선은 유지한다. 일반 서버 엔지니어에게 필요한 운영 명령을 폭넓게 포함하되 시스템 전원 종료·재부팅, 디스크 초기화/파괴, 광범위한 강제·일괄 파괴처럼 재앙급 명령/옵션은 사전 추천에서 제외한다. 사용자 직접 입력은 차단하지 않으며 수락/Enter 분리, 기존 프롬프트·키·데이터 보존, 플랫폼별 독립 구현·통합 정식 릴리즈 계약은 그대로다. 결정 반영이며 실제 코드·QA·병합·배포 승인과 별개.
- 2026-12-31 KST · R17 소유자 재확인: 인라인 자동완성은 후보의 반투명 표시만으로 실제 입력을 추가하지 않는다. 사람이 수락 키를 직접 누른 경우에만 접미사를 삽입하며 Enter는 항상 사용자 몫이다. 자동 수락·자동 명령어 입력·자동 실행 금지. 사전은 Linux/Unix·AIX·Windows 로컬, Kubernetes·OpenStack·AWS CLI 등 클라우드, Ansible·Terraform/OpenTofu IaC, Podman/Docker 등 컨테이너, make/Git 등 개발·빌드·CI, 네트워크·스토리지·성능·데이터/ML 인프라까지 실무 CLI 커버리지를 확장한다. 실제 CLI를 호출하거나 SDK·LLM을 내장하지 않는다. 일상 운영 작업은 변경이 발생할 수 있다는 이유만으로 제외하지 않되 재앙급 명령 추천 제외 및 직접 입력 보존은 유지한다. PRODUCT_SPEC §5 R17 커버리지 표, TERM-011, #389 및 #397 참조. 기획 반영이며 구현/QA/병합/출시 완료가 아니다.
- 2026-12-31 KST · [#397 재리뷰 후 소유자 확정](https://github.com/yongsoocho/sutty/pull/397): 클라우드 VM/인스턴스 자체의 종료·재부팅(물리/가상 서버 전체, stop/shutdown/restart/reboot/deallocate 등)은 재앙급이므로 사전에서 제외하며 일반 서비스 재시작·운영 명령 및 사용자 직접 입력은 기존과 동일하다. B의 단일 파이프 제한을 폐지, 정적 사전의 조회 파이프 단계 수 무제한(비허용 실행 연결/리다이렉션/치환 및 위험 명령 제외 유지). Redis는 일반 셸의 `redis-cli ping/info/dbsize` 등 조회/진단용 단발 CLI까지 예외 허용; DB/Redis/REPL 내부 프롬프트 추천은 여전히 제외. 그 외 R17의 Ghost Text·사용자 직접 수락/Enter·데이터·키·플랫폼/통합 릴리즈 계약 유지. Node.js의 Windows 빌드 전용 의존성 여부는 별도 소유자 확인 및 패키지 검증 대상이며 이번 세 정책 변경의 승인 사항이 아니다. 정책 갱신이며 구현/QA/출시 완료와 별개.
- 2026-12-31 KST · R17 사전 패키징/Node.js 의존성 소유자 최종 확정 ([#389](https://github.com/yongsoocho/sutty/issues/389), [#397](https://github.com/yongsoocho/sutty/pull/397)): 직전 Node.js 빌드 전용 의존성 미결을 대체. Standard v1.0.0의 경량·무설치·폐쇄망/플랫폼 독립 방향을 유지하기 위해 `autosuggest/commands.json` 단일 관리 원본에서 기존 생성기로 Windows 정적 JS를 결정론적으로 생성·커밋하고, 기존 터미널 자산 경로로 내장한다. 파생 파일 직접 수정 금지, 원본 검증 및 재생성 일치 확인은 기존 관련 CI 단계에서 수행하고 불일치 시 실패한다. Node.js는 사전 개발/생성/관련 테스트·CI에만 허용하며 일반 빌드·publish·패키징·실행의 필수 조건이 아니다. macOS는 동일 JSON을 기존 앱 번들에서 직접 소비하며 Windows 생성물·도구에 의존하지 않는다. 기존 생성기 재사용, 새 빌드 프로젝트·런타임·프로세스·DB·복잡한 파서 불필요. [PRODUCT_SPEC §5 R17](PRODUCT_SPEC.md#r17--standard-100-터미널-인라인-자동완성) · TERM-011. 기존 승인된 A·B·C, VM 제외, Redis 예외, 수락/Enter 분리와 양 플랫폼 통합 stable 출시 정책 유지. 문서 확정이며 코드/패키지·실기 QA·출시 승인 및 출시와 별개.
- 2026-12-31 KST · Standard 1.0.0 · R17 최종 선행 기획 종료, Windows/macOS 공통 ([#389](https://github.com/yongsoocho/sutty/issues/389), [#397](https://github.com/yongsoocho/sutty/pull/397), [#399](https://github.com/yongsoocho/sutty/pull/399)): 소유자가 §1 최상위 제품 기획을 **중소규모 서버팀을 위한 쉽고 가볍고 편한 SSH·SFTP·Telnet 종합 앱**으로 확정하고, 기존 동작 보존·오버엔지니어링/과도한 안전 추구 배제 원칙을 재확인했다. P01 승인: 정확히 완성된 등록 명령 이름을 다른 이름/기존 후보보다 우선 보존, 같은 명령 안 조회 우선·정적 순위 적용, 자체 유효 후보가 없으면 미표시. P02 승인: 물리·가상·클라우드 서버/VM 자체의 종료·재부팅·삭제/terminate·pause/suspend·강제 리셋·파괴적 재이미징 등의 동작 중단·파괴를 추천에서 제외; 일상 서비스/Pod/컨테이너/대상 지정형 일반 운영 및 사용자 직접 입력 유지. 추가 안전 UI/실행 차단/위험도 엔진 없이 사전 작성·검증만 적용. 이전 A·B·C·Node.js 일반 빌드 의존성 제거·Redis 예외·Ghost Text/직접 수락/직접 Enter·플랫폼 독립 및 통합 stable 출시 정책 유지. 임의 파이프 동적 검색·서버 탐지·개인 학습·DB·LLM 새 범위 없음. [PRODUCT_SPEC §1 및 §5 R17](PRODUCT_SPEC.md) · TERM-011. 실제 느린 SSH 수락 순서/오래된 후보, 공통 사전 후보 일치 및 패키지 검증은 구현 QA이며 제품 정책 추가나 출시 승인이 아니다. 선행 기획 종료, 코드·실기 QA·배포 미완료는 별도 추적.
