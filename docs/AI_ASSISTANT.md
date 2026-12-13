# AI 채팅 / AI Chat

## 터미널 오류 분석

1. 왼쪽 **AI 채팅** 또는 SSH 탭의 **AI**를 누릅니다. 맨 오른쪽에 열린 패널의 왼쪽 경계를 끌어 너비를 조절하세요.
2. 하단 모델 이름 또는 톱니바퀴를 눌러 공급자를 고르고 클라우드라면 API 키를 입력하세요. 모델을 선택하거나 ID를 직접 입력합니다. 추론 강도는 기본, 낮음, 중간, 높음 중에서 고릅니다. 모델이 지원하는지 모르면 기본으로 두세요.
3. 입력창 왼쪽 **＋**를 누르면 선택한 SSH 또는 로컬 탭에서 현재 보이는 터미널이 PNG 한 장으로 첨부됩니다. 미리보기를 눌러 내용을 확인하고 민감한 정보가 보이면 ×로 삭제하세요. 다시 캡처하면 기존 첨부를 교체합니다. 캡처만으로는 전송되지 않습니다.
4. 질문을 입력하거나 첨부만으로 오류 분석을 요청합니다. **Ctrl+Enter** 또는 전송 버튼을 사용하세요. 클라우드는 매번 모델, 최근 대화, 질문, 첨부를 검토하고 **이번만 전송**을 눌러야 합니다. API 사용료가 발생할 수 있습니다. 응답에 포함된 입력·출력 토큰 수를 답변 아래 표시합니다.
5. 후속 질문에는 최근 대화 텍스트만 포함됩니다. 탭을 바꿔도 대화와 전송 전 첨부가 유지됩니다. 다른 작업으로 넘어가면 **새 대화**로 초기화하세요. 새 대화는 키와 모델 선택을 유지하고, 공급자 전환과 패널 닫기는 키도 지웁니다.

## Workflow and boundaries

Open **AI Chat** from the rail or **AI** in an SSH session. Resize the right dock by dragging its left edge. Click the model name or settings gear. Choose a provider, enter a cloud API key if needed, and pick a model or type its exact ID. Default omits the effort parameter. Low, medium and high require a compatible model and runtime.

**+** in the composer attaches the active WebView2 viewport in memory. It excludes the desktop, other panes, hidden scrollback and other tabs. Multi and Settings have no capture target. Click the thumbnail to inspect it, remove it with × or replace it with another capture. No automatic masking is applied. Switching tabs keeps the draft and conversation. **New chat** clears them while retaining the key and model. Provider changes and closing the panel clear the key and chat.

Press **Ctrl+Enter** or the send button. An attachment alone supplies an error analysis question. Cloud requests require review of the outgoing conversation and image and explicit approval each time. API fees may apply independently of subscriptions. Counts below answers come from provider usage fields when available. They are not billing estimates. Responses are plain text. Review commands and targets manually. Chat cannot run commands or invoke tools.

| Provider | Fixed endpoint | Effort field |
| --- | --- | --- |
| [Ollama](https://docs.ollama.com/api/openai-compatibility) | http://127.0.0.1:11434/v1/chat/completions | reasoning_effort if supported |
| [LM Studio](https://lmstudio.ai/docs/developer/openai-compat) | http://127.0.0.1:1234/v1/chat/completions | reasoning_effort if supported |
| [OpenAI](https://developers.openai.com/api/reference/resources/chat/subresources/completions/methods/create) | https://api.openai.com/v1/chat/completions | reasoning_effort |
| [Claude](https://platform.claude.com/docs/en/build-with-claude/effort) | https://api.anthropic.com/v1/messages | output_config.effort |
| [Gemini](https://ai.google.dev/gemini-api/docs/thinking) | https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent | generationConfig.thinkingConfig.thinkingLevel |

The model list gives examples. Sutty does not query the account or install models. Use a vision model for captures. Local servers may forward data. Check provider retention policies. No prompts, chat replies, images or keys are saved by Sutty. The API key goes in an authentication header. Redirects, cookies and proxies are disabled. Cancelling or closing cannot retract data already sent or costs incurred.

Limits are one 3 MiB PNG per request, 128 model ID characters, 16,000 UTF-16 units per question, up to six recent text exchanges within 32,000 units, 256 KiB per response and a 90-second network timeout. Previous images are never resent. The answer budget is 2,048 tokens by default or 8,192 with explicit effort. Failure and cancellation leave the draft available for review.

## Verification / 검증

Run the Core security self-test with synthetic HTTP handlers. For manual testing, capture a non-sensitive local or SSH error, check the preview and removal, cancel a cloud review, then check follow-up text, usage, cancellation, provider switching and closure. Never record keys, screenshots, prompts or raw replies as evidence. Live provider and SSH checks require a separate test environment.
