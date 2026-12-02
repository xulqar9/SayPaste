# Third-party notices

SayPaste uses the following projects. Their licenses are independent of
SayPaste's license.

| Component | License and copyright |
| --- | --- |
| [NAudio 2.2.1](https://github.com/naudio/NAudio), including Core, WASAPI, WinMM, WinForms, ASIO and MIDI assemblies | MIT; Copyright 2020 Mark Heath |
| [Whisper.net 1.8.1](https://github.com/sandrohanea/whisper.net/tree/1.8.1) and matching runtime packages | MIT; Copyright (c) 2024 sandrohanea |
| [whisper.cpp and ggml](https://github.com/ggml-org/whisper.cpp/tree/6e7629b14680e6c958fef96cdea602306c0f7433), bundled by the Whisper.net runtime | MIT; Copyright (c) 2023-2024 The ggml authors |
| [OpenAI Whisper](https://github.com/openai/whisper), including the separately downloaded model weights | MIT; Copyright (c) 2022 OpenAI |
| [.NET Community Toolkit MVVM 8.4.0](https://github.com/CommunityToolkit/dotnet) | MIT; (c) .NET Foundation and Contributors. All rights reserved. |
| [.NET and Windows Desktop runtime](https://github.com/dotnet) | MIT and third-party notices shipped with the runtime; Copyright (c) .NET Foundation and Contributors |

The portable publish script copies the available package and runtime license
files into `licenses`. The .NET runtime's own third-party notices cover its
additional components. Windows, Visual C++ redistributables, and graphics
drivers are separate prerequisites and are not relicensed by this project.

Whisper model downloads are pinned to revision
`5359861c739e955e79d9a303bcbc70fb988958b1` of
[`ggerganov/whisper.cpp` on Hugging Face](https://huggingface.co/ggerganov/whisper.cpp/tree/5359861c739e955e79d9a303bcbc70fb988958b1).
Model integrity metadata is in `ModelCatalog.cs`.

The icon is original project artwork generated from `TrayIcon.CreateIcon`.

## MIT license

The following permission and warranty notice applies to the MIT-licensed
components identified above, with each component's copyright notice retained:

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
