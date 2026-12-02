# Architecture

SayPaste has three projects:

- `SayPaste.Core`: settings and model metadata, the dictation coordinator,
  hotkey state, audio policy, persistence, and the bounded worker protocol.
- `SayPaste.App`: WPF views, tray lifecycle, Raw Input, WASAPI, native
  clipboard access, and the recognition worker.
- `SayPaste.Tests`: behavior tests, a headless WPF layout test, and an
  explicitly enabled native-worker/clipboard integration test.

## Dictation path

```text
Keyboard down
  -> coordinator accepts a new operation
  -> snapshot clipboard sequence number
  -> open selected/default microphone
Keyboard up (or safety limit)
  -> stop accepting audio, stop WASAPI capture
  -> downmix and resample to 16 kHz mono
  -> local worker recognizes speech
  -> reject empty/no-speech output
  -> lock clipboard and compare sequence number
  -> write Unicode text or preserve newer content
  -> update tray/status and play the appropriate cue
```

Audio is bounded to 30 seconds. The microphone is never opened to warm a
model or display an idle level meter. The settings test control uses the
same recording path as the keyboard binding.

Raw Input is registered for background keyboard notifications. It does not
reserve or suppress the binding. Typematic repeats and multiple keyboards
are tracked; rejected or limited operations require a fresh release/press.

The coordinator serializes capture, recognition and clipboard work. Device
changes are applied only while idle. Cancellation invalidates the current
operation before it can commit a late result.

## Recognition isolation

The same executable has an internal `--worker` mode. It is started without
a window and receives bounded, length-prefixed messages through a randomly
named, current-user-only Windows pipe. Each recognition response must match
its request ID.

Whisper.net loads native libraries process-wide. The persistent worker lets
the app keep the model warm, switch backends by restarting the worker, and
recover from a native crash without losing the tray process. A Windows job
object terminates the worker when the owning app exits. Initialization and
recognition have deadlines; cancellation terminates the app-owned worker
and reinitializes recognition before returning to Ready.

Auto tries Vulkan when CPU instruction prerequisites allow it, verifies
actual offload using diagnostics from the pinned runtime, and falls back
visibly to CPU. GPU recognition failure gets one CPU retry. A failed GPU
is not probed repeatedly during the same session; saving settings explicitly
retries initialization. CPU-only mode never attempts Vulkan.

Version 1.8.1 is pinned because current 1.9.x native runtime documentation
requires Windows 11. It is a Windows 10 compatibility candidate, not proof
of Windows 10 support. Updating the wrapper and native runtimes requires
repeating the compatibility and packaging checks together.

## Persistence

Settings are validated and saved through a temporary file followed by
replacement. Invalid settings are reported rather than silently reset.

Model downloads and imports have fixed expected sizes and SHA-256 hashes.
Only a completely verified file replaces the selected model. The application
does not download executables or install drivers.

Only timings, backend choices and operational failures enter the bounded
log. Speech text and audio do not. Clipboard retry recovery uses one
in-memory transcript, not a history database.

## Product boundary

No game-process inspection, overlays, simulated keys, auto-paste, global
keyboard suppression, wake words, or idle audio capture. The application
does not dynamically inspect a game to choose a GPU or change its settings.
