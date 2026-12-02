param([string]$OutputPath = (Join-Path (Split-Path $PSScriptRoot -Parent) 'artifacts\fixture.wav'))

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Speech
$path = [IO.Path]::GetFullPath($OutputPath)
New-Item -ItemType Directory -Path ([IO.Path]::GetDirectoryName($path)) -Force | Out-Null
$voice = New-Object System.Speech.Synthesis.SpeechSynthesizer
try {
    $voice.SelectVoiceByHints([System.Speech.Synthesis.VoiceGender]::NotSet,
        [System.Speech.Synthesis.VoiceAge]::NotSet, 0,
        [Globalization.CultureInfo]::GetCultureInfo('en-US'))
    $format = New-Object System.Speech.AudioFormat.SpeechAudioFormatInfo(
        16000, [System.Speech.AudioFormat.AudioBitsPerSample]::Sixteen,
        [System.Speech.AudioFormat.AudioChannel]::Mono)
    $voice.SetOutputToWaveFile($path, $format)
    $voice.Speak('Team, regroup at the west gate. I will cover the entrance.')
    Write-Output "Synthetic test audio: $path"
} finally {
    $voice.Dispose()
}
