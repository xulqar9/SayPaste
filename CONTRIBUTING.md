# Contributing

Use Windows x64 and the SDK selected by `global.json`.

```powershell
dotnet restore .\SayPaste.slnx --locked-mode
dotnet test .\SayPaste.slnx -c Release
dotnet format .\SayPaste.slnx --verify-no-changes --no-restore
```

Keep changes focused. Add tests for changed behavior, especially recording
lifetime, cancellation, clipboard ownership and native-worker recovery.
Normal tests must not use a microphone or modify the real clipboard.

When changing dependencies, regenerate the affected package lock files and
repeat native/published-build validation. Never upgrade Whisper's managed
and native packages independently.

Do not add game-process access, simulated input, overlays, or background
microphone monitoring. Operational logs must never contain transcripts,
recorded audio, or typed keys.

For bug reports, include app version, Windows version, selected model/backend,
hardware and reproduction steps. Review logs before sharing them; do not
upload private speech or clipboard contents. Clearly separate observed
results from assumptions.

See [architecture](docs/architecture.md) and
[validation](docs/validation.md) for the application boundaries and release
checks.
