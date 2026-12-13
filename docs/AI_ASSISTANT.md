# AI 채팅 / AI Chat

## 터미널 오류 분석

1. 왼쪽 **AI 채팅**이나 SSH 화면의 **AI**를 선택하세요. 홈, 호스트, 명령 등이 사용하던 보조 패널이 채팅으로 전환됩니다. 기존 패널의 너비와 좁은 창의 하단 배치를 따릅니다.
2. 하단 **모델 이름과 추론 강도**를 눌러 모델 하위 메뉴와 추론 단계를 선택합니다. **톱니바퀴**에서 공급자와 키를 설정하고 모델 목록을 조회하거나 ID를 직접 입력할 수 있습니다. 목록 조회는 모델 정보만 요청하며 클라우드는 인증 키를 사용합니다.
3. **＋**는 여러 파일을 고릅니다. **캡처**는 현재 SSH 또는 로컬 터미널에 보이는 부분만 PNG로 추가합니다. 파일과 캡처를 함께 첨부할 수 있습니다. 항목을 눌러 확인하고 옆의 ×로 제거하세요. PDF는 파일명과 크기만 표시되므로 원본을 검토하세요.
4. **Ctrl+Enter** 또는 전송 버튼을 누릅니다. 질문이 비어 있으면 첨부에 맞춰 분석을 요청합니다. 클라우드는 매번 전송 내용을 확인하고 **이번만 전송**을 눌러야 합니다. API 요금이 발생할 수 있으며 제공된 입력·출력 토큰 수를 표시합니다.
5. **＋ 새 대화**로 탭을 만듭니다. 탭의 **×**는 해당 대화와 키를 삭제합니다. 마지막 탭을 삭제하면 빈 대화가 열립니다. 보조 패널을 닫거나 다른 도구로 전환해도 대화는 앱 메모리에 남습니다.

## Sessions and privacy

AI Chat replaces the current tool in the existing supporting pane. A new chat inherits model and effort, with its own empty draft, attachments, history and API key. The tab × cancels its pending work and clears its data. Switching tools or hiding the pane keeps chats alive. Changing provider clears that chat's key, attachments and history while retaining unsent text. Exiting Sutty clears all chats.

Keys are held only in memory and sent in authentication headers. Sutty never persists keys, prompts, replies or files. Use **+** for files or **Capture** for the active terminal viewport. Inspect unredacted attachments before sending. Earlier images and files are never resent. Follow-ups include up to six recent text exchanges within 32,000 UTF-16 units. Capture excludes other panes, desktop windows and hidden scrollback. Answers are plain text and cannot invoke tools or run commands.

Cloud sends require an explicit review each time. Charges can apply independently of subscriptions. Token counts reflect provider response fields when available. Local runtimes may log or forward data. Check their policies. Never share secrets in messages or attachments. Revoke exposed keys immediately. Cancellation cannot undo a completed transfer or charges.

## Models and reasoning / 모델과 추론

The composer opens the model submenu and supported effort choices. Default omits the effort field. The gear opens provider settings and explicit discovery. Cloud presets are examples, not a guarantee of account access. Local servers must already be running. No models are installed or fetched in the background.

| Provider | Discovery and chat | Effort |
| --- | --- | --- |
| [OpenAI](https://developers.openai.com/api/docs/models) | api.openai.com/v1/models and /v1/chat/completions | [reasoning_effort](https://developers.openai.com/api/docs/guides/reasoning) |
| [Claude](https://platform.claude.com/docs/en/about-claude/models/overview) | api.anthropic.com/v1/models and /v1/messages | [output_config.effort](https://platform.claude.com/docs/en/build-with-claude/effort) |
| [Gemini](https://ai.google.dev/api/models) | generativelanguage.googleapis.com/v1beta/models and :generateContent | [thinkingConfig.thinkingLevel](https://ai.google.dev/gemini-api/docs/thinking) |
| [Ollama](https://docs.ollama.com/api/openai-compatibility) | 127.0.0.1:11434/v1/models, /api/show and /v1/chat/completions | Advertised thinking values for the first 32 models |
| [LM Studio](https://lmstudio.ai/docs/developer/rest/list) | 127.0.0.1:1234/api/v1/models and /v1/chat/completions | Explicit effort uses [native chat](https://lmstudio.ai/docs/developer/rest/chat) with store disabled |

로컬은 설치한 서버에 모델 목록과 추론 옵션을 직접 조회합니다. 지원 정보를 확인할 수 없는 모델은 기본값만 표시합니다. 이미지 분석은 이미지 입력을 지원하는 모델을 선택하세요. 지원 여부는 서버 버전 및 모델에 따라 다릅니다.

## Limits and verification

- Up to six attachments, 3 MiB each and 5 MiB total. UTF-8 text, logs and code share a 64 KiB budget. PNG, JPEG and WebP require vision. PDF requires a compatible cloud model and sends the entire file.
- 128 model ID characters, 16,000 question units, 256 KiB per reply. Output caps are 2,048 tokens for local default, 8,192 otherwise and 32,768 for extra high or max. Capture, discovery and chat timeouts are 10, 15 and 90 seconds respectively. Redirects, proxies and cookies are disabled.
- Run Core security and shell-state self-tests. Check tab isolation, deletion during a request, pane switching, preview and confirmation cancellation with synthetic terminal data. Live accounts, SSH and local model servers require separate checks. Never record credentials or private content as evidence.
