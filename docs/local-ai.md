# Run RiseUp with local AI

For a Windows x64 practicum demo, install the .NET 10 SDK and Python 3.12 or newer. Double-click **Start-RiseUp-AI.cmd** in the checkout. On Linux x64 use `python3 tools/ai/run.py`. Wait for the web host to say it is listening and open [RiseUp](http://127.0.0.1:5214). Stop the app and the three model processes together with Ctrl+C in that terminal.

The launcher runs the Development SQLite demo with fictional accounts. Use a private computer and keep the ports local. It does not install system services or change the default database configuration. It always creates the demo tables and accounts, even when your saved user secrets turn setup off for another database. Set `ConnectionStrings__RiseUpDemo` to a separate SQLite data source to isolate rehearsals.

### Your own database, or Visual Studio

| You want | Do this |
|---|---|
| The demo with AI | Double-click **Start-RiseUp-AI.cmd** |
| Your own database with AI | Double-click **Start-RiseUp-AI-My-Database.cmd** (the same as `--database configured`). It uses the provider, connection and setup choice from your appsettings and user secrets, unchanged. |
| Visual Studio with AI | Run `Start-RiseUp-AI.cmd --models-only` and leave the window open. Then start the profile **RiseUp (local AI)**. It also uses your own database settings. |

The other Visual Studio profiles run without the models. If **RiseUp (local AI)** starts before the models, it stops with a message that says so.

## First launch

- Budget approximately 5.5 GiB for weights, additional space for extraction and .NET dependencies, and enough free RAM for all three models at once. A machine with 24–32 GB RAM is preferable. CPU speed varies considerably.
- Python downloads [llama.cpp b7966](https://github.com/ggml-org/llama.cpp/releases/tag/b7966) and three quantized models. The launcher verifies SHA-256 digests before use. It caches them under `~/.riseup-ai`. Use `RISEUP_AI_HOME` for a separate directory outside the checkout. Keep that directory private. Do not commit weights, tokens or runtime files.
- To prepare downloads in advance, run `py -3 tools/ai/run.py --download-only` on Windows. No Python packages, paid API or Hugging Face account are required for these public files. The first .NET build may also restore NuGet packages.
- The app port can be changed with `--port 5215`. The three private model listeners require free ports 18781–18783. Each model uses one thread per physical core, up to eight. On a shared VM try `RISEUP_AI_THREADS=1` to reduce contention.
- In a prepared checkout with a current Release build, `--no-build` skips compilation. Rerun without that flag after changing the application.

After the site starts it prepares the AIs in the background and logs **Local AI is ready**. Until then pages use their normal fallbacks. On a four-core laptop this took about 90 seconds the first time and 20 seconds after that. Later runs are quicker because prepared text vectors are kept in `embeddings.bin` beside the models. A model that stops while the site is running is restarted, up to five times.

## What runs

| Task | Model and downloadable build | How to check it |
|---|---|---|
| Text moderation | [Qwen3Guard-Gen-4B](https://huggingface.co/Qwen/Qwen3Guard-Gen-4B) · [Q4_K_M conversion](https://huggingface.co/mradermacher/Qwen3Guard-Gen-4B-GGUF) | Submit a fictional startup update. Only an explicit safe verdict can allow publication. |
| Matching and guide retrieval | [BGE-M3](https://huggingface.co/BAAI/bge-m3) · [Q8_0 conversion](https://huggingface.co/ggml-org/bge-m3-Q8_0-GGUF) | Open Recommended as a verified founder or investor after the log says the AI is ready. |
| Assistant | [Qwen3-4B-Instruct-2507](https://huggingface.co/Qwen/Qwen3-4B-Instruct-2507) · [Q4_K_M conversion](https://huggingface.co/unsloth/Qwen3-4B-Instruct-2507-GGUF) | Choose Ask RiseUp in the desktop header. Ask “Amar wallet kothay?” as a founder. Follow the Wallet link. Then choose **Look again with AI** to have this model pick from the closest guides. |

Review each model's license and the conversion source before redistribution. These are third-party GGUF conversions. Quantization can change results. Evaluate Bengali, romanized Bengali and local financial language with human reviewers before considering a public rollout.

## Boundaries and failure behavior

The launcher writes a new bearer token to `session.key` in the model folder for each run and removes it on exit. RiseUp uses explicit local settings (`Ai__LocalModels=true`, `Ai__ContentSafetyProvider=Qwen3Guard`, `Ai__LocalTokenFile`) only in the web process. Model listeners bind to IPv4 loopback. The app disables proxies and redirects for these calls. Never enter the token in a browser or commit it. Normal production startup keeps moderation disabled unless an operator explicitly configures a provider.

- The guard screens proposed post text and the founder-written pitch note. RiseUp also blocks short submissions and misleading financial claims. A rejection, ambiguous response or timeout cannot publish or deliver, and cannot debit a pitch credit. Comments, direct messages, uploaded evidence, videos and decks are outside this model's scope.
- BGE-M3 receives industry, stage and allowed public text. A 1,024-dimensional cosine similarity contributes up to 28 points alongside industry and stage. Only previously authorized candidate IDs can be returned. An eight-second ranking deadline preserves the rule-based fallback. Reusable embeddings can finish within a bounded two-minute cache warmup after the UI returns. The cache is limited to 4,096 entries. The copy on disk holds text hashes and vectors, never the text, and is rebuilt every 30 days. Questions are not stored.
- The assistant is read-only. The server selects allowed guides for the current user. Only application code creates destination buttons. Every answer is text written and checked by people, in English, Bangla or Banglish. **No model writes answers.** In tests the 4B model reversed facts, for example about credit refunds, and garbled Bangla. BGE-M3 compares the question with example questions for each guide open to your role. **Look again with AI** asks the larger model to choose among the six closest guides. It can only return a number, and the reply is marked **chosen by AI**. Questions that are not about RiseUp get a short refusal.
- The assistant keeps the last eight turns in this tab's session storage for navigation. Follow-ups use a previous topic, language and page path. The server reconstructs the relevant instructions for the current account. Earlier chat text is not sent to the model. Clear chat removes the local conversation. Avoid entering passwords, personal identifiers, payment data or private documents. Buttons never submit a pitch or edit an account.
- Without the models the guide compares spelling with the same example questions. It is less accurate with synonyms. The default development sandbox and deterministic matching continue to work. On a slow CPU the local models may take minutes or exceed their deadlines. The app keeps the guide available during inference.

## Regression checks

From the repository root with the .NET 10 SDK installed, run `dotnet test RiseUp.slnx -c Release --filter "FullyQualifiedName~LocalAiTests|FullyQualifiedName~AssistantReturns|FullyQualifiedName~LayeringTests"`. These cover contracts using synthetic responses and a local SQLite app. They do not certify model quality.

`AssistantQuestions.json` holds 185 questions in three languages with the guide each should reach. To add a phrasing that the guide misunderstands, put a similar example in `GuideCatalog.Examples.cs` and the question itself in the JSON file. The spelling comparison is always tested. To test the real models, start them with `--models-only` and set `RISEUP_AI_TEST_TOKEN_FILE` to the `session.key` path before running `dotnet test tests/RiseUp.Facade.Tests -c Release --filter AssistantAccuracyTests`.

With the demo running and Playwright dependencies installed per [the browser guide](../tools/browser/README.md), run `node tools/browser/check-assistant.cjs http://127.0.0.1:5214` for real desktop navigation.
