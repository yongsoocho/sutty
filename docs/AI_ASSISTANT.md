# AI Assistant MVP / 선택형 AI Assistant (#60)

Proposed first-party companion, separate from declarative command packs. No executable third-party plugin or new account/backend. Open AI beside Packs in the session Commands runner. Enter a model ID and a question; paste only manually reviewed text. The dialog is single-turn, in-memory and text-only. No automatic terminal capture, history upload, command insertion or execution. Copy answers and review them independently.

| Provider | Endpoint |
| --- | --- |
| Ollama | http://127.0.0.1:11434/v1/chat/completions |
| LM Studio | http://127.0.0.1:1234/v1/chat/completions |
| OpenAI | https://api.openai.com/v1/chat/completions |
| Claude | https://api.anthropic.com/v1/messages |
| Gemini | https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent |

Local runtimes must be installed/started separately and can themselves use cloud services; check the model and runtime settings. Cloud calls require a fresh explicit approval, an API key (memory only) and may incur separate charges. Provider retention/usage policies apply; disabling Sutty storage does not guarantee provider deletion. No credentials, keys, internal data or confidential output in prompts. No redirects, local proxy, fallback or request/body logging. 16,000-character prompts, 1 MiB responses and 90-second deadline. Close/cancel aborts the request; provider billing/remote computation may already have occurred.

Commands 패널의 AI 버튼에서 모델 ID와 질문을 입력합니다. 검토한 출력만 직접 붙여넣습니다. 단일 질문·답변을 메모리에서 다루고 자동 실행/입력/로그 수집은 없습니다. Ollama/LM Studio는 별도 실행이 필요하며 런타임의 클라우드 중계를 확인하세요. 클라우드 선택 시 API 키와 매 요청 승인, 별도 요금 및 공급자 데이터 정책이 적용됩니다. 키와 질문은 앱이 저장하지 않습니다.

## Acceptance pending

- Windows x64/ARM64 build, UI layout at supported widths/scales, cancellation/close/session detach.
- Synthetic contract tests for endpoint, approval, request body and text responses; then offline/401/429/timeout/oversize/malformed response and real local/approved cloud provider trials.
- No production data in test fixtures. No automatic execution or upload. Do not mark Live Validated on build alone.
- Follow-up: nonmodal side panel / explicitly reviewed conversation context if demanded; no agent tools.
