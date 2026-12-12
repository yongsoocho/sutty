# AI Assistant / AI 도우미

명령 팩 옆 AI 버튼과 메인 메뉴의 AI 도우미는 같은 창을 엽니다. 탭을 바꿔도 질문과 답변은 그대로 유지됩니다. 다른 작업을 시작하기 전에 필요하면 모두 지우기를 누르세요.

The AI button next to Packs and the main navigation item open the same window. Switching tabs keeps the question and answer. Use Clear all before changing contexts.

Commands 옆 AI 도우미를 열고 공급자와 모델 ID를 선택하거나 입력하세요. 기본값은 Ollama입니다. 로컬 서버와 모델은 직접 준비해야 합니다. 질문에 필요한 부분만 붙여넣고 민감한 정보는 제거하세요. 답변은 일반 텍스트이며 복사 후 명령과 대상을 직접 검토하세요. 실행과 PROD 승인은 기존 명령 화면에서만 진행합니다.

클라우드는 매 요청마다 모델, 질문, 전송 비용 안내를 확인한 뒤 한 번만 보냅니다. 구독과 API 요금은 별도일 수 있습니다. 공급자를 바꾸면 키와 답변을 지우며, 질문은 유지됩니다. 모두 지우기 또는 창 닫기로 질문과 키를 지울 수 있습니다. 취소해도 이미 전송한 데이터와 발생한 비용을 회수할 수 없습니다. 로컬 서버가 외부 서비스로 전달하는지와 공급자의 보관 정책을 확인하세요.

Open AI Assistant beside Commands. Run your own local server and enter the model ID, or select a cloud API and supply your own API key. Review the complete question and remove credentials and identifying details. Only the current question is included as user content. No terminal, clipboard, history, file or selection is read automatically. Answers are untrusted plain text. Copy manually and use the existing command and target review flow. No tool invocation, background calls, fallback, model installation or command execution is provided.

| Provider | Fixed POST endpoint | Model input |
| --- | --- | --- |
| [Ollama](https://docs.ollama.com/api/openai-compatibility) | http://127.0.0.1:11434/v1/chat/completions | Local model tag |
| [LM Studio](https://lmstudio.ai/docs/developer/openai-compat) | http://127.0.0.1:1234/v1/chat/completions | Loaded model identifier |
| [OpenAI GPT](https://developers.openai.com/api/reference/resources/chat) | https://api.openai.com/v1/chat/completions | Chat Completions model ID |
| [Anthropic Claude](https://platform.claude.com/docs/en/api/messages/create) | https://api.anthropic.com/v1/messages | Messages model ID |
| [Google Gemini](https://ai.google.dev/api/generate-content) | https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent | Bare model ID without the models/ prefix |

Each cloud request requires confirmation and sends the API key in an authentication header. API fees can be separate from subscription charges. Switching providers clears the key and answer but retains the question. Clear all or close the window to discard the inputs. Sutty does not persist prompts, answers or keys. A provider or local runtime may log or forward requests. Cancellation cannot retract sent data or incurred costs.

Requests bypass proxies, reject redirects and use no cookies. Limits are 128 model ID characters, 16,000 UTF-16 code units for the question, 64 KiB serialized request, 256 KiB response and 90 seconds including response reading. Errors omit provider response bodies.

## Verification / 검증

The Core security self-test uses synthetic HTTP handlers. For a separate live check, use a non-sensitive question and record only the build, runtime, model, date and result. Check confirmation cancellation before sending, in-flight cancellation, provider changes, copy and close. Verify opening the window sends nothing. Never attach keys, prompts or raw responses to evidence. Live provider and Windows UI checks remain pending.
