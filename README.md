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

## Agent office

Choose **Agent office** below New chat. The office opens without starting a model. **Play demo** shows a scripted exchange using no files or model calls. Expand Atlas’s **Work details** to inspect a sample plan. End the demo to assign real work. Try clicking the cat.

- **Atlas delegates** is on by default. Choose which teammates are available, enter one brief, then click **Send to Atlas** or press **Ctrl+Enter**. Atlas creates one to five local tickets, assigns owners, waits for dependencies, and combines the completed work into a reply. These tickets live inside Jarvis. No external issue tracker is connected.
- Iris explores ideas using the supplied project material and local model knowledge. Pip investigates project evidence, Byte drafts solutions, Kit checks edge cases and Nova reviews. The six roles share one local Ollama service. For the smaller Vision model the office uses direct, structured text completion. Ordinary chat and image requests keep using the chat interface. They receive text, project notes, selected evidence and relevant handoffs. They have no web access or personal chat profile.
- Choose **Review plan first** to hold ticket execution. The **Ticket board** shows Waiting, Ready, Working and Done. Edit the owner, title or outcome, then use **Start tickets**. Atlas runs one ticket at a time. **Read result** shows the saved answer. **Resume plan** retries unfinished work and retains completed results.
- **Dictate** (Ctrl+Shift+D) adds to the team brief for editing. **Voice chat** (Ctrl+Shift+V) starts with a clear brief and no pending work. A pause sends confident speech to the selected local team. The microphone pauses during work and playback. You hear the final response and can ask a follow-up with the previous answer attached. **Review plan first** ends voice mode after the spoken plan so you can edit and start the tickets yourself. **End voice chat** or Esc stops audio. **Stop** on the assignment cancels submitted work. Spoken office tasks stay in the office log.
- Turn off Atlas to assign the selected teammates directly. **Parallel start** submits Pip and Byte independently, then sends both results to the next teammate. Actual concurrency depends on Ollama and available memory.
- **Chat log** distinguishes live drafts from completed messages. It shows how long the model has been quiet. **Full message** opens the saved response. A recipient’s **input** button shows the portion of that response included in the local request, including any excerpt marker. Older logs lack these records. The model has its own context limit. **Reply** attaches a short excerpt to a new task.
- Expand **Work details** on a new model reply to see a bullet summary or select **Full activity** for timings, the assignment, contributing handoffs and the complete visible model output. Planning previews are provisional until validation. The activity log records observable work and the model’s stated plan, excluding hidden reasoning.
- An office request allows five minutes for the first text and two minutes of silence between updates. If interrupted, unfinished replies stay in the log as unsent drafts. Unfinished plans remain drafts and never dispatch tickets. A reply cut off by the model’s output limit also stops the assignment before another agent starts.
- **Tasks** keeps a local queue and a log for each assignment. Select **Stop** to cancel the current task and pause the remaining queue. **Resume saved queue** continues pending assignments. Closing Jarvis interrupts active jobs. Select **Reuse** and review the draft to retry. An approved test command never replays. Work continues if you return to chat while Jarvis stays open.
- **Projects** selects a saved folder or creates a new saved project. Per-chat grants stay in chat. Choose **No folder** to work without access to disk. Scoped file search follows the existing project rules. **+ File** selects specific files. **Project** stores separate instructions and memory for that scope. The team has no web browser or arbitrary shell.
- For a writable project, **Propose edit** picks one existing UTF-8 text file of up to 6,000 characters. Include Byte and describe the change. A complete fenced response enables **Tasks → Review edit**. Check the diff before applying. **Roll back** restores the original bytes after review. If the file has changed externally, Jarvis refuses to replace it. **Save new file** uses the ordinary creation preview.
- **Project → Run .NET tests** is available for saved projects with automatic reading and write access. Confirm the displayed working folder and fixed command before each run. Test programs can execute arbitrary project code with your Windows account privileges, including network access and writes outside the folder. Only approve trusted projects. Kit logs the exit code and a bounded output tail. Stop cancels the process tree. A five-minute limit also applies.

Office logs, model replies, test output, project notes and edit snapshots are unencrypted local data. Forgetting a project removes its office records including rollback copies. It does not revert edits already made on disk. Keep regular backups.

## Settings

Select **Settings** in the sidebar or press **Ctrl+,**. The tabs share one **Save settings** button. Cancel discards changes. Reset defaults applies to the selected tab.

### Appearance

Open **Appearance** in Settings. Dark is the default. Light, Midnight and Follow Windows are also available. Pick an accent color, adjust chat and code text size, or use Compact for less space between messages. Changes preview immediately across open windows. **Save settings** stores your choices in the local database. **Cancel** reverts the preview. **Reset defaults** previews the original choices. Windows file pickers and system message boxes use operating system settings.

### Voice & dictation

Jarvis supports local Whisper recognition for English and the installed Windows recognizers. Speech output uses Windows. In **Settings → Voice & dictation**, choose a recognizer, speaking voice and speed. **Test microphone** displays one sentence without creating a chat or task. Select **Test voice** to hear a sample. Automatic playback of typed local replies starts off. **Read aloud** under any reply plays it on demand. Fenced code stays on screen.

- **Dictate** (Ctrl+Shift+D) appends speech to your draft. Choose **Done** and edit the text before sending. This also works with existing text, an attached image or file references.
- **Voice chat** (Ctrl+Shift+V) starts from an empty composer. A pause submits the spoken turn to the selected local model using the current conversation and its folder permissions. The microphone pauses while Jarvis generates and speaks, then reopens for the next turn. Uncertain recognition and explicit commands or references require review. Speech can be misheard. Use Dictate for sensitive text.
- **Esc** or the stop control ends the session. Switching away from the window ends microphone sessions too. Listening also has a timeout. A restart never turns the mic back on. Jarvis keeps no audio recordings. Submitted text and replies are stored in normal local chat history. A preview restart can retain the current transcript as a draft.

To add English Whisper on Windows, run `pwsh -File .\Install-Whisper.ps1`. The installer verifies the 488 MB model and stores it in the local JarvisDesktop application data folder. Whisper runs on the CPU and becomes the default when installed, unless you already chose another recognizer. The app never downloads a model during a microphone session. The Windows recognizer remains available in Settings.

Whisper previews longer phrases and updates the words after a pause. Stopping while listening finishes any buffered speech into the draft without sending it. Switching windows also closes the microphone. Voice chat waits for roughly a second and a half of quiet after speech. A continuous phrase reaching 24 seconds goes to the draft for review. For longer briefs, use Dictate. Audio stays in memory and is discarded after recognition. Transcription can make mistakes. Run `dotnet run --project Checks -c Release -- --check-whisper` after installing to test with synthetic English speech.

Use Windows Settings to choose the default input and output, allow desktop microphone access and install speech language packs. Only engines exposed to Windows desktop speech APIs appear in the lists. Recognition improves with a quiet room and a correctly matched language. Text chat works without any speech devices.

### Performance

**Max GPU for Coder** lets Ollama choose GPU placement on the next request. Leave it off to reserve more memory for other apps.

## Working with local files

1. Choose **Project folder** in the top bar, then **Choose folder**. Leave the default scope for only this chat, or check **Save as a reusable project** and enter a name. Select that project in other chats to reuse its folder and permissions. New chats start disconnected.
2. Turn off **Search for relevant files automatically** for explicit selection only. **＋ File** adds up to four file references to a message. References look like `[[file:src/Program.cs]]`. The app reads the current file from disk at send time. Avoid sharing folders containing credentials or other sensitive material.
3. Choose whether to allow creating files. In a writable folder, ask “Give me a PDF summary” or “Create notes.txt”. You can also use `/pdf`, `/txt`, or `/file Example.cs` with a description. **Save file…** under a reply opens the same editor. Edit the file name and contents, then choose **Create file**. With no attached folder you can choose a one-off destination without granting read access.
4. **Disconnect** removes the current chat’s access. **Forget project** revokes the saved project for all its linked chats. Choosing this chat only with the same folder creates an independent permission. Earlier answers and exports can still include quotes from the files.

A chat folder grants access to local files under that path. The chat composer runs no shell commands. Files created with the ordinary save dialog require review and never overwrite existing files. The agent office has separate opt-in edit and test actions. Choose an existing subdirectory for nested outputs. Links, system and hidden files, common credential names, network paths, parent traversal and build folders are excluded. These filters cannot recognize every secret. File names and matching passages go to the local model. Ask Codex is disabled for attached folders and explicit file references.

Supported inputs include source code, plain text, Markdown, CSV, text-based PDFs and the main text of DOCX files. Text files are limited to 2 MiB. Documents are limited to 12 MiB, with up to 150 PDF pages. Scans need OCR or a screenshot supplied to Vision. PDF output is a simple paginated text document supporting Markdown headings. Other output formats are UTF-8 text.

Automatic search examines at most 1,500 eligible paths, ranks up to 180 candidates by names and words, and uses up to three matches. It can miss a file. Pick files explicitly for exact paths or long documents. The source caption flags shortened excerpts. Turn off automatic lookup if the chat does not need project context.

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

- The SQLite database lives under %LOCALAPPDATA%\JarvisDesktop\history.db. Chat text, approved pairs and saved images are local, unencrypted application data. JSONL exports are plain text too. Keep credentials out of both. The app searches explicitly attached project folders locally. It does not crawl unrelated folders or read email.
- Local requests go only to 127.0.0.1 on port 11434. The two allowed tags are qwen3-coder:30b and qwen3-vl:8b. The app never downloads models. The service can keep running after the window closes. The model idle timeout requested by the app is five minutes.
- The context is 8,192 tokens. The app supplies up to eight recent exchanges within a 16,000-character text budget, plus at most one image. Tokenization varies and Ollama may shorten long inputs. Replies are limited to 1,536 generated tokens.
- Coder starts with 31 GPU layers. **Max GPU for Coder** requests automatic placement, which can consume substantially more GPU memory. Switching placement may require reloading the model. Avoid simultaneous GPU-heavy work when testing.
- Jarvis applies no topic blacklist to local questions or replies. Each model determines its own answer. File access, private-note controls and explicit approvals for actions remain independent of discussion topics.
- This is a chat and dataset-review client. It has no autonomous file edits, agent scheduling, open network endpoint or background training.

## Live development preview

Run `pwsh -File .\Preview-Jarvis.ps1 -Watch` on Windows to watch the application source. It publishes a separate preview and rebuilds after desktop, core or archive-tool edits. Run the command without `-Watch` for a single build or to refresh a running watcher.

Jarvis remembers its window position, size and maximized state on close. The first launch and recovery from a disconnected screen use the rightmost display. A minimized window reopens visibly. The placement file stays in the local application data folder.

After a successful build, the script closes older Jarvis windows launched from this checkout’s artifacts directory before opening a single replacement. The application saves a one-time local restart record for its chat, draft, attached screenshot, model selection and folder. An interrupted generation leaves its prompt available for resubmission. An open editor can finish before replacement. A failed build keeps the last working window. Check `artifacts/live-preview/build.log` for diagnostics. Closing the latest preview ends the watch session. A preview shares the normal local database. Use the automated suite for isolated fixture data.

## Regression suite

From PowerShell on Windows with .NET 10 and Python 3.14 installed, run the same checks as the Windows GitHub Actions workflow.

```powershell
pwsh -File .\Test-Jarvis.ps1
```

This builds the solution, runs discoverable xUnit tests, opens hidden WPF test windows with a simulated Ollama service, runs the Python archive tests and verifies that the Windows build publishes with its dependencies. It uses temporary fixtures. No account, GPU, model downloads or personal chat database are needed. The workflow runs on pushes, pull requests and manual dispatch.

Use `pwsh -File .\Test-Jarvis.ps1 -Live` for the optional loopback model test and Codex sign-in check. It uses the locally installed Vision model on CPU with synthetic data, verifies cross-chat recall and reads a sample text file into a reviewed PDF. It does not send a cloud prompt. Live model answers can vary. For only the file-to-PDF test, run `dotnet run --project Checks -c Release -- --live-files`.

Run `dotnet run --project Checks -c Release -- --live-office` to verify a two-agent handoff on a temporary sample project through the local Vision model on CPU. Use `--live-lead` for an Atlas plan, review pause, dispatch and final answer. Use `--live-office-speech` for a synthetic Windows voice question, a local teammate’s answer and in-memory speech playback.

The default tests simulate the audio devices. With an English Windows recognizer and the David voice installed, run `dotnet run --project Checks -c Release -- --check-speech` to test the real engines with synthetic audio. Use `--live-speech` to pass a synthetic spoken question through the WPF window, the local Vision model on CPU and the speech synthesizer. Both checks use memory streams and leave the microphone and speakers idle.

For each feature, add a success case and an error or cancellation case. Include the permission boundary, a persistence or migration test when state changes, and a WPF flow when adding controls. Put isolated cases in **Tests**, desktop and transport exercises in **Checks**, and export fixtures in **Tools/test_archive.py**. Use generated test data, never real project content or conversations.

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
