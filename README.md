# Jarvis Desktop

Jarvis Desktop is a native Windows chat client for local Ollama models. It supports streaming replies, screenshot questions, editable personal memory, explicit references to other chats and review of examples for training. The app stores data in your Windows profile. A separate, optional handoff to Codex requires review before sending.

## Quick start

Install the .NET 10 SDK with Windows desktop support and Ollama for Windows. Download the models you want to use. Coder is the default. Vision also accepts plain text.

```powershell
ollama pull qwen3-coder:30b
ollama pull qwen3-vl:8b
dotnet run --project Desktop -c Release
```

Model downloads are large. Check available disk space, RAM and GPU memory. To work in Visual Studio, open [Jarvis.slnx](Jarvis.slnx) and select Desktop as the startup project. The optional archive tools use Python 3.14. The optional Codex handoff requires a signed-in Codex desktop installation.

**Local data is unencrypted.** Chat text, screenshots, profile exports and training files can contain personal data. Keep exports outside the repository. Never share an archive or commit a populated database.

## Referencing another conversation

Right-click a recent chat and choose **Copy thread reference**. Start a new chat, paste the reference and add your question. **Reference in current draft** inserts it directly. The reference is an identifier, so the clipboard does not contain the conversation. The inserted reference appears in the saved question. The caption below the answer names the source.

**Chat archive** or **＋ Chat** opens an on-device search across the current Jarvis chats and the latest dated snapshot. Filter by source, title, project or identifier. Enable **Search messages** for a full-text scan. The preview goes to the first matching page. Choose **Add to draft** or copy a reference for later. Live means the current database. Jarvis in the source filter is its separate snapshot.

A question can include up to three references. A reference by itself asks for a summary. Only explicitly referenced text is fetched. For later questions that need other details from the source, include the reference again. Short sources fit in full. Longer chats use keyword matches, nearby passages and recent text within a shared text budget. The answer caption identifies excerpts and partial imports. No embeddings, tools, images or nested references are loaded from the source. Source text may be incomplete, misleading or stale. Verify important conclusions in the preview.

## Personal memory

Choose **Personal memory** in the lower left or enter `/memory`. Add your preferred name, facts about yourself and response preferences. Click **Save memory**. In a new chat, ask “Who are you and what do you know about me?” The local assistant identifies itself as Jarvis and can refer to the saved profile without retraining.

Send `/remember I mainly build desktop applications in C#.` to add a single fact. The app saves this command locally without calling a model. Review or delete individual lines in **Personal memory**. **Clear memory** deletes the profile. Old messages and reviewed examples stay separate and can still mention old facts, so start a new chat to check what is remembered.

The name, **About you**, **Reply style** and **Who Jarvis is** sections apply to local chats in this Windows account. Storage accepts long notes and the context builder selects lines per question. Use one short fact per line. The first fact has priority. The preferred name is limited to 80 characters.

Use **Private notes** for references you only want included when a local question explicitly contains `[[private]]`. Relevant private notes can appear in that reply and remain in saved history. The private tag is a context switch, not encryption. Chat references and private tags disable **Ask Codex**. The normal profile can also result in personal details in generated text. **Export profile** includes all fields, even private notes. Import loads an editable preview before saving.

Entries are stored in the unencrypted local database. Jarvis adds the profile to local Coder and Vision requests. It does not attach the profile automatically to Codex handoffs or JSONL exports. Check any text you choose to send or export for personal details. Ordinary chat messages do not silently become memories.

## Your local text archive

Archive snapshots are in `%LOCALAPPDATA%\JarvisDesktop\Archive\YYYY-MM-DD`. Treat the entire directory as private. It includes raw conversations that can contain confidential material or credentials. Copies remain when you delete the original or clear your profile. The archive is a snapshot, with no background sync or automatic training.

- **catalog.json** and **incoming** supply the app's source list and individual thread texts. **conversations.jsonl** contains one complete available record per line with its original source, project and ID. ChatGPT entries are limited to the text available through the connector. Progress messages can be present in local Codex logs. Tool activity, hidden instructions, reasoning, subagent logs and binary media are omitted.
- **summary.json** counts messages, missing connected threads, shortened messages, empty records and unreviewed pairs. Coverage of ChatGPT reflects the connected inventory at the time of capture. Empty conversations cannot supply context.
- **training-candidates.jsonl** contains unreviewed pairs. **training-index.jsonl** maps each row to the originating chat, project and message offsets. Skips partial conversations, known images, progress text, duplicates and some sensitive patterns. This filter can miss personal details, bad advice, confidential code and secrets. Review both sides, retain only good self-contained examples and keep evaluation threads separate. **reviewed.jsonl** is a separate snapshot of explicitly approved examples.
- To fill gaps, use **Chat archive → Import ChatGPT export** and choose a ChatGPT ZIP or conversations JSON on your PC. The importer uses Python 3.14 at the default Windows path and reads only conversation JSON entries. It keeps the latest selected path in a chat, retains visible alternate branches in the JSON export, preserves matching reference IDs, backs up matching input files under **before-import**, and rebuilds training candidates. It ignores other account data. This does not import an account's separate saved memory settings.
- For a local refresh with Python 3.14, run `python Tools\export_local.py <snapshot-directory>` and then `python Tools\prepare_archive.py <snapshot-directory>`. Use the same snapshot directory to retain the existing connected records. The package step replaces the generated JSONL files. Keep your own reviewed edits separate. Run `python Tools\test_archive.py` for the synthetic ZIP and exclusion checks.

## First use

1. If the status shows **Start Ollama**, click it. Jarvis starts the installed Ollama service on loopback with cloud models disabled, one model at a time, Flash Attention and a Q8 cache. If you start Ollama yourself, your own service settings apply.
2. Choose **Qwen Coder** and send a question. Press Shift+Enter to insert a line break or Esc to stop. A cold model load takes time. The first request after a model switch also reloads weights.
3. **Image** selects a local PNG or JPEG for Qwen Vision. Jarvis stores a resized copy in the conversation. A follow-up in Vision can reuse the most recent image within the retained turns. Coder receives text only.
4. **Learn from this** below a local response opens a review window. Rewrite the prompt and answer into a self-contained example. Remove sensitive data from both. Only explicitly saved text pairs enter **Reviewed examples**. Select entries and export them to a new JSONL file. Removing a chat does not remove approved copies or exported files. This is dataset preparation. No weights are trained automatically.
5. **Ask Codex** is a separate, opt-in cloud request. Type or paste the question you want to share, review it and approve the send. Jarvis passes that text through stdin to the signed-in Windows Codex CLI in a temporary working directory. This is a single-turn handoff using the CLI, with no automatic fallback, no attached history or pictures, a read-only sandbox and app, plugin and shell tools disabled. The CLI uses its own account, instructions and service metadata. The signed-in account's plan limits apply. Cancel the preview to stay local.

## Data and limits

- The SQLite database lives under %LOCALAPPDATA%\JarvisDesktop\history.db. Chat text, approved pairs and saved images are local, unencrypted application data. JSONL exports are plain text too. Keep credentials out of both. The app does not index your folders or read email.
- Local requests go only to 127.0.0.1 on port 11434. The two allowed tags are qwen3-coder:30b and qwen3-vl:8b. The app never downloads models. The service can keep running after the window closes. The model idle timeout requested by the app is five minutes.
- The context is 8,192 tokens. The app supplies up to eight recent exchanges within a 16,000-character text budget, plus at most one image. Tokenization varies and Ollama may shorten long inputs. Replies are limited to 1,536 generated tokens.
- Coder starts with 31 GPU layers. **Max GPU for Coder** requests automatic placement, which can consume substantially more GPU memory. Switching placement may require reloading the model. Avoid simultaneous GPU-heavy work when testing.
- This is a chat and dataset-review client. It has no autonomous file edits, agent scheduling, open network endpoint or background training.

## Build and verify

Use the .NET 10 SDK and Windows Desktop runtime. From this directory in PowerShell, run

```powershell
dotnet build Jarvis.slnx -c Release
dotnet run --project Checks -c Release
dotnet publish Desktop -c Release -r win-x64 --self-contained false -o artifacts/current
```

Close the published app before republishing. The default checks use temporary data and a simulated local endpoint. The optional live check sends a small synthetic C# question through the desktop UI to Ollama, and checks Codex login status without a cloud prompt. The reference-only test runs a synthetic cross-chat question with the smaller model on CPU to leave the GPU free. The benchmark uses synthetic text and a WPF screenshot fixture.

```powershell
dotnet run --project Checks -c Release -- --live-check
dotnet run --project Checks -c Release -- --live-reference
dotnet run --project Checks -c Release -- --benchmark 31
dotnet run --project Checks -c Release -- --benchmark -1
```

The benchmark reports local timings and requires NVIDIA’s `nvidia-smi` to sample GPU memory. Performance depends on hardware, placement and concurrent workloads.
