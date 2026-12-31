# AI 채팅 / AI Chat

> **기획 우선순위 / Specification precedence (2026-12-29):** [PRODUCT_SPEC.md](PRODUCT_SPEC.md)가 현재 제품/UX/최소 CI·QA 기획의 단일 기준이다. 이 문서의 과거 단계, 세부 구현/검증 기록은 참고용이며, 최신 동작·지원 범위의 근거로 단독 사용하지 않는다. 현재 적용되는 기술적 안전성 및 실제 검증 결과는 유지한다.


## 터미널 오류 분석

아래는 [공통 기획 §9](PRODUCT_SPEC.md#9-ai-채팅--ai-chat)의 Windows 선행 변경 기준입니다. 기존 배포판과 macOS의 적용 시점은 별도입니다.

1. 왼쪽 **AI 채팅**이나 SSH 화면의 **AI**를 선택하세요. 홈, 호스트, 명령 등이 사용하던 보조 패널이 채팅으로 전환됩니다. 기존 패널의 너비와 좁은 창의 하단 배치를 따릅니다.
2. 하단 **모델 이름과 추론 강도**를 눌러 모델 하위 메뉴와 추론 단계를 선택합니다. **톱니바퀴**에서 공급자와 키를 설정하고 모델 목록을 조회하거나 ID를 직접 입력할 수 있습니다. 목록 조회는 모델 정보만 요청하며 클라우드는 인증 키를 사용합니다.
3. **＋**는 여러 파일을 고릅니다. **캡처**는 현재 SSH 또는 로컬 터미널에 보이는 부분만 PNG로 추가합니다. 파일과 캡처를 함께 첨부할 수 있습니다. 항목을 눌러 확인하고 옆의 ×로 제거하세요. PDF는 파일명과 크기만 표시되므로 원본을 검토하세요.
   직접 운영하는 vLLM 서버는 공급자에서 **로컬 · vLLM**을 고르고 서버 주소를 입력합니다. 기본값은 `http://127.0.0.1:8000`이며 끝의 `/`와 `/v1`은 있어도 없어도 됩니다. API 키는 서버가 요구할 때만 입력합니다.
4. 처음에는 로컬 Ollama를 사용합니다. 이후 마지막 공급자·모델과 지원되는 추론 강도를 복원합니다. **Enter** 또는 **전송**을 누르면 선택한 공급자로 메시지가 즉시 전송됩니다. 클라우드 모델 목록을 조회할 때는 확인창이 표시됩니다. 캡처도 첨부에 포함되며 클라우드 사용 시 요금이 발생할 수 있습니다. **Alt+Enter**는 줄바꿈입니다.
5. 질문은 오른쪽에, 답변은 왼쪽에 표시됩니다. 사진은 질문 위에 표시됩니다. 눌러서 열고 휠로 확대·축소한 뒤 Esc 또는 ×로 돌아오세요. 티티가 답변 작성 중인 상태를 표시하고, 실패하면 원인과 다음 행동을 안내합니다. **취소**하거나 요청에 실패하면 입력창에 질문과 첨부가 복원됩니다.
6. 답변 아래 **복사** 아이콘을 누르면 해당 답변의 본문 전체가 원문 그대로 복사됩니다. 아이콘 옆에 모델명과 공급자가 제공한 토큰 수가 표시됩니다. 답변의 제목, 목록, 굵은 글씨, 인라인 코드, 인용과 표는 서식으로 보여 줍니다. 링크는 주소를 함께 표시하며 누를 수 없습니다. 코드 블록 오른쪽 위의 **복사** 아이콘은 해당 코드만 복사합니다. 긴 표와 코드는 가로로 스크롤할 수 있고 분수·근호·첨자가 포함된 간단한 수식은 본문이나 별도 줄에 표시됩니다.
7. **＋ 새 대화**는 이 창에서 작성하던 초안으로 돌아갑니다. 첫 질문을 보낸 뒤에만 왼쪽 목록에 제목이 생깁니다. **설정**에서 ←를 누르면 같은 대화로 돌아옵니다. 패널을 숨겨도 초안과 첨부는 남고 창을 닫으면 미전송 초안은 사라집니다.
8. 목록에서 이전 질문·답변과 전송한 사진을 다시 열 수 있습니다. 중단하거나 실패한 요청도 질문이 기록될 수 있습니다. 목록의 **×**와 확인은 해당 대화와 사진을 삭제합니다. **설정 → 정보 → 로컬 데이터 → AI 대화·사진**에서는 전체 대화 기록을 삭제할 수 있습니다. 두 경우 모두 API 키는 유지됩니다.
9. **메모리에 저장**이 기본입니다. 키를 사용하는 모델은 공급자와 모델 ID 조합마다 키 하나를 등록할 수 있습니다. 모델을 먼저 고른 후 키를 입력하세요. 선택 전 입력한 키는 목록 조회에만 사용합니다. 앱 재시작 후에는 키를 다시 입력하세요. **로컬 저장소에 저장**을 선택하면 현재 Windows 사용자 계정의 DPAPI로 암호화해 SQLite에 저장합니다. 앱을 다시 열거나 모델을 전환하거나 이전 대화를 열면 일치하는 키만 자동으로 채웁니다. 등록한 키가 없으면 입력란은 비워 둡니다. 다시 메모리 방식으로 바꾸면 해당 저장 키가 삭제됩니다. **로컬 데이터 초기화**는 모든 로컬 저장 키도 지웁니다. 자세한 내용은 [보안 안내](../SECURITY.md)를 참고하세요.
10. 대화를 시작한 뒤 공급자 또는 서버를 바꾸려면 새 대화를 여세요. 직접 지정한 서버는 주소와 경로까지 구분합니다. 다른 창에서 교체하거나 지운 로컬 키는 다음 요청부터 반영됩니다. HTTP 주소로 보내는 내용은 암호화되지 않습니다.

## Sessions and privacy

These instructions describe the Windows changes in [§9](PRODUCT_SPEC.md#9-ai-채팅--ai-chat). Older releases and macOS may differ.

AI Chat uses the existing supporting pane. **New chat** returns to one in-memory draft per window. Switching panes preserves its text and attachments. Closing the window drops unsent drafts. A chat enters the list with the first submitted question as its title. An unanswered question may remain after cancellation or failure. Open the list to resume a chat, or select its × and confirm to delete that chat and its images. Start a new chat to change provider or server.

Windows stores submitted questions, replies and sent images in SQLite with current-user DPAPI protection. Original text and PDF files are not archived as attachments. The app remembers the last provider, model and supported effort separately. Select a model before registering its key. Each provider and model ID pair has one key, also scoped to the normalized endpoint and path for custom servers. A key entered before selecting a model is for discovery only. **Keep in memory** is the default and requires re-entry after restart. **Save locally** encrypts the key with Windows DPAPI and stores it in SQLite. Restarting the app, reopening a chat or switching models fills in only the matching key. A missing key leaves the field empty. The next request picks up changes to saved keys from other windows. Switching back removes its saved entry. Deleting chats keeps keys. A full local data reset removes saved keys too. See [Security](../SECURITY.md).

Messages and keys sent to an `http` address are not encrypted; use `https` or an SSH tunnel for a server on another computer. Use **+** for files or **Capture** for the active terminal viewport. Inspect unredacted attachments before sending. Earlier images and files are never resent. Follow-ups include up to six recent text exchanges within 32,000 UTF-16 units. Capture excludes other panes, desktop windows and hidden scrollback. Answers are formatted for display only and cannot invoke tools or run commands.

The first chat defaults to Ollama. **Enter** and **Send** submit messages immediately to the selected provider. Cloud model discovery prompts for confirmation before using the API key. **Alt+Enter** inserts a line break at the cursor. The empty cloud composer warns that API charges may apply independently of subscriptions. Local runtimes may log or forward data. Check their policies. Never share secrets in messages or attachments. Revoke exposed keys immediately. Cancellation cannot undo a completed transfer or charges.

Your question appears on the right. Select an image above your question to preview it. Scroll to zoom and use Esc or × to return. The tt mascot indicates a pending reply or shows an error with a suggested next step. Cancelling a request or encountering an error restores the draft and attachments. The copy icon below a reply copies its text only. The model and any token counts supplied by the provider appear beside it. Headings, lists, bold text, inline code, quotes, tables and common math expressions are formatted. Wide tables and code blocks scroll horizontally. Links show their address and cannot be clicked. Each fenced code block has its own copy icon for that code; copying the reply returns the original text.

Set `SUTTY_AI_LOCAL_ONLY=1` before starting Sutty to hide cloud providers and block cloud chat and discovery in the client. A vLLM address must then be on this computer. A loopback runtime may still forward data. Provider and model compatibility is unverified until tested with an approved account or installed local runtime.

시작 전에 `SUTTY_AI_LOCAL_ONLY=1`을 설정하면 클라우드 선택을 숨기고 채팅과 목록 조회를 차단합니다. vLLM 서버도 이 PC의 주소만 사용할 수 있습니다. 로컬 런타임의 자체 전달 정책은 별도로 확인하세요. 실제 공급자와 모델 호환성은 미검증입니다.

## Models and reasoning / 모델과 추론

The composer opens the model submenu and supported effort choices. Default omits the effort field. The gear opens provider settings and explicit discovery. Cloud presets are examples, not a guarantee of account access. Local servers must already be running. No models are installed or fetched in the background.

| Provider | Discovery and chat | Effort |
| --- | --- | --- |
| [OpenAI](https://developers.openai.com/api/docs/models) | api.openai.com/v1/models and /v1/chat/completions | [reasoning_effort](https://developers.openai.com/api/docs/guides/reasoning) |
| [Claude](https://platform.claude.com/docs/en/about-claude/models/overview) | api.anthropic.com/v1/models and /v1/messages | [output_config.effort](https://platform.claude.com/docs/en/build-with-claude/effort) |
| [Gemini](https://ai.google.dev/api/models) | generativelanguage.googleapis.com/v1beta/models and :generateContent | [thinkingConfig.thinkingLevel](https://ai.google.dev/gemini-api/docs/thinking) |
| [Ollama](https://docs.ollama.com/api/openai-compatibility) | 127.0.0.1:11434/v1/models, /api/show and /v1/chat/completions | Advertised thinking values for the first 32 models |
| [LM Studio](https://lmstudio.ai/docs/developer/rest/list) | 127.0.0.1:1234/api/v1/models and /v1/chat/completions | Explicit effort uses [native chat](https://lmstudio.ai/docs/developer/rest/chat) with store disabled |
| [vLLM](https://docs.vllm.ai/en/latest/serving/openai_compatible_server.html) | Your server address, then /v1/models and /v1/chat/completions | Default only |

로컬은 설치한 서버에 모델 목록과 추론 옵션을 직접 조회합니다. 지원 정보를 확인할 수 없는 모델은 기본값만 표시합니다. 이미지 분석은 이미지 입력을 지원하는 모델을 선택하세요. 지원 여부는 서버 버전 및 모델에 따라 다릅니다.

## Limits and verification

- Up to six attachments, 3 MiB each and 5 MiB total. UTF-8 text, logs and code share a 64 KiB budget. PNG, JPEG and WebP require vision. PDF requires a compatible cloud model and sends the entire file.
- 128 model ID characters, 16,000 question units, 256 KiB per reply. Output caps are 2,048 tokens for local default, 8,192 otherwise and 32,768 for extra high or max. Capture, discovery and chat timeouts are 10, 15 and 90 seconds respectively. Redirects, proxies and cookies are disabled.
- Run Core security and shell-state self-tests. With synthetic data and a mock transport, check Enter sends once locally, declining a cloud prompt makes no request, Alt+Enter inserts a line break, empty input does nothing and cancellation or failure restores the draft and files. Verify the writing indicator disappears and each copy button copies only its own answer. Check draft reuse, deletion during a request, pane switching, image preview, history after restart and key isolation across models, providers and server paths. Live accounts, SSH and local model servers require separate checks. Never record credentials or private content as evidence.
