# SayPaste

Push-to-talk dictation for the Windows clipboard.

Hold a key, say your message, and release. SayPaste transcribes locally and
copies the text. You open the game's chat, paste, and send it yourself.

**Development preview:** the native recognition and clipboard pipeline has
been exercised on Windows 11. Windows 10 22H2 clean-machine validation is a
release blocker, not a completed compatibility claim.

## What it does

- Configurable keyboard push-to-talk, even when another app has focus.
- Windows default microphone or a specific input device.
- Local multilingual Whisper recognition, with Vulkan GPU acceleration and
  CPU fallback.
- A tray icon, feedback sounds, and a small settings window that follows
  the Windows light or dark app theme and accent color.
- Clipboard protection: if you copy something else while dictating, SayPaste
  keeps it and offers **Copy last transcript** instead.

There is no simulated input, auto-paste, game-process access, overlay, wake
word, or idle microphone capture. This design avoids game integration, but
does **not** guarantee acceptance by every anti-cheat system. It also means
the target chat box must accept standard Windows paste: a few games
(Rocket League, for example) do not implement **Ctrl+V** in their chat, and
SayPaste will not type text into a game as a workaround. Dictation still
works for any app that accepts paste, such as Discord or Steam chat.

## Run on Windows

### Portable build

1. Extract the entire portable ZIP to a writable location. Keep the executable
   and its supporting files together.
2. Launch `SayPaste.App.exe`.
3. Select a microphone, spoken language, and model, then choose
   **Download selected model**. An existing verified model can be imported.
4. Wait for **Ready to dictate**. Hold **F8** or **Hold to test**, speak, and
   release.
5. After the copied cue, open chat and paste with **Ctrl+V**.

Closing the settings window leaves SayPaste in the tray. Use the tray's
**Exit** action to stop it. It does not start with Windows automatically.

No .NET installation is needed for the portable build. Native prerequisites:

- Windows x64; Windows 11 is the currently exercised environment.
- A current graphics driver with compatible Vulkan support for GPU mode.
  NVIDIA, AMD and Intel support depends on the adapter and driver; only the
  listed test hardware has been validated.
- The [Microsoft Visual C++ x64 redistributable](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist)
  if it is not already installed. Installing that prerequisite may require
  administrator approval; the app itself does not request elevation.
- Internet for the explicit model download, or a separately obtained model
  file for offline import. Normal dictation is offline.

No public release is created automatically by this repository. Build a
portable package using the developer instructions below.

### Model and processing choices

| Setting | Use it when |
| --- | --- |
| **Base**, default, approximately 142 MiB download | Recognition accuracy matters, especially across languages |
| **Tiny**, approximately 75 MiB download | You prefer lower latency and resource usage |
| **Auto**, default | Prefer Vulkan GPU acceleration; use CPU if GPU initialization or recognition fails |
| **CPU** | You want to leave the GPU available for a demanding game |

Model download size is not total RAM or VRAM usage. The model stays loaded
while the app is running. GPU inference shares resources with the game;
CPU mode can also compete for CPU time. Base is not silently replaced by
Tiny when falling back to CPU.

Select your spoken language for short messages. **Auto detect** is available,
but can misidentify very short utterances. Recognition transcribes into the
spoken language; it does not translate to English.

The target is under two seconds from key release to a successful clipboard
write for short messages on suitable hardware. That is not a universal
latency guarantee. See [validation and measurements](docs/validation.md).

## Interaction details

- F8 is the default binding. The game still receives it, so choose an unused
  key or modifier-plus-key combination.
- Only one message is processed at a time. A busy press is rejected with
  feedback; it is not queued.
- A recording stops at release or the 30-second limit. After reaching the
  limit, release before pressing again.
- Silence and cancelled or failed recognition do not replace the clipboard.
  Speech recognition can still mishear quiet speech, noise, names, or game
  terminology; review text before sending.
- If another app locks the clipboard, or its contents changed, the transcript
  remains available through **Copy last transcript**.
- Session lock, suspend, or keyboard removal cancels the operation and pauses
  dictation. Resume from the tray when ready.

## Privacy and local files

Settings, models and bounded operational logs live in:

```text
%LOCALAPPDATA%\SayPaste\
```

Audio stays in memory and is discarded after the operation. The app does not
save recordings, log transcripts or keystrokes, upload speech, or send
telemetry. It retains only the latest transcript in memory for recovery;
**Clear** or exiting removes that reference.

Model downloads go to a pinned Hugging Face artifact and are verified by
size and SHA-256 before use. Windows clipboard history, cloud clipboard,
clipboard managers, and other apps may retain or access copied text. Local
transcription does not disable those OS or third-party features.

## Build from source

Use Windows x64 and the .NET 10 SDK selected by `global.json`. Visual Studio
is optional; the SDK command line is sufficient.

```powershell
git clone https://github.com/xulqar9/SayPaste.git
Set-Location .\SayPaste
dotnet restore .\SayPaste.slnx --locked-mode
dotnet build .\SayPaste.slnx -c Release --no-restore
dotnet test .\SayPaste.slnx -c Release --no-build
dotnet run --project .\src\SayPaste.App\SayPaste.App.csproj
```

Create a self-contained portable package:

```powershell
.\scripts\Publish.ps1
```

The script tests and publishes the app into `artifacts`, produces a ZIP and
SHA-256 checksum, and includes license notices. It replaces only its marked
generated output directory on subsequent runs. Model weights are not bundled.

The app uses C#/.NET 10 and WPF, NAudio, Whisper.net, and CommunityToolkit.Mvvm.
Windows Raw Input provides key-down/key-up observation; a persistent worker
isolates native inference from the tray UI. See [architecture](docs/architecture.md)
and [contributing](CONTRIBUTING.md).

## Troubleshooting

| Symptom | Action |
| --- | --- |
| No microphone or capture denied | Check **Settings > Privacy & security > Microphone** on Windows 11, or **Privacy > Microphone** on Windows 10, including desktop-app access. Refresh devices. |
| Saved microphone is unavailable | Reconnect it or select another. SayPaste will not silently switch a specifically selected device. |
| Model fails verification | Download or import the selected model again. An incomplete download never replaces a working model. |
| GPU initialization fails | Check the backend shown in Settings, update the graphics driver, or select CPU. The failure is logged and CPU fallback is explicit. |
| Missing native DLL / load failure | Install the Microsoft Visual C++ x64 redistributable and keep the full portable folder intact. |
| Recognition is too slow | Try Tiny, select an explicit language, or compare Auto and CPU while your game is running. |
| Text was not copied | Check the status message and use **Copy last transcript**. Newer clipboard content is intentionally protected. |
| Game chat ignores Ctrl+V | Some games never implement paste in chat (Rocket League is a known example). That is a game limitation; SayPaste intentionally never types into games. Verify the text pastes into Notepad, and use dictation with chat apps that accept paste. |
| Binding does nothing | Finish setup, resume if paused, and release all binding keys before trying again. Reserved shortcuts are rejected. |
| Windows warns about an unsigned executable | This preview is unsigned. Verify its origin and checksum; do not disable Windows security protections globally. |

## License

[MIT](LICENSE). Dependencies and models retain their
[third-party licenses](THIRD-PARTY-NOTICES.md).