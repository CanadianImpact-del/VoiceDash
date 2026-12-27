# Third-party notices

What VoiceDash uses from others, and the license each one states. Read from the packages, model cards and license files
themselves on 27 December 2026. These are facts to decide with, not legal advice.

## To look at before sharing or selling VoiceDash

| What | Why |
| --- | --- |
| **Lessac voice** | Its model card points to the Blizzard 2013 license, which allows "Research Purposes only" and excludes commercial use, including making or selling voice synthesis products |
| **Amy, Alba and Northern English voices** | Their model cards say they were fine-tuned from the Lessac voice, so the same question applies to them |
| **Ryan voice** | Trained on data under CC BY-NC-SA 4.0: **non-commercial**, share alike |
| **Amy voice**, its own data | The model card only says "See URL". That repository's general license is CC BY-SA 4.0, but it doesn't list an Amy voice: **unclear** |
| **Northern English voice**, its own data | CC BY-SA 4.0: share alike |
| **eSpeak NG**, inside the Piper program | GPL-3.0: **copyleft** |
| **piper-tts 1.9.2**, for the Mike voice | GPL-3.0-or-later: **copyleft** |
| **Microsoft.Windows.SDK.NET.dll** | Not open source: Microsoft's Windows SDK license, which has its own terms for passing files on |

Of the Piper voices, only **Mike**, the default, has no such question about its data (CC0, also its base model). It needs
`piper-tts`, though. The Pocket TTS and Kokoro voices have none either. CC BY 4.0 asks for the names of the makers, which are
in the tables below. In the Restricted profile Mike isn't available and **Lessac becomes the default**; the
voices that come with Windows are the alternative there.

None of the voices, Piper, `piper-tts` or the native part of sherpa-onnx are in VoiceDash's installer or repository. VoiceDash downloads them from their
publishers to the user's PC when they're first needed, and runs Piper as a separate program.

The Piper voices repository as a whole says MIT. The model cards of the single voices say what's in the table.

## In the installer

| What | Version | License |
| --- | --- | --- |
| .NET runtime and Windows desktop runtime | 10.0 | MIT, with their own third-party notices |
| Microsoft.Windows.SDK.NET (Windows Hello) | 10.0.19041 | Microsoft Windows SDK license |
| Anthropic | 13.25.0 | Apache-2.0 |
| Microsoft.Data.Sqlite.Core | 10.0.16 | MIT |
| Microsoft.Extensions.AI.Abstractions | 10.5.1 | MIT |
| Microsoft.ML.OnnxRuntime, Microsoft.ML.OnnxRuntime.Managed | 1.32.0 | MIT, with third-party notices in the package |
| NAudio.Core, NAudio.WinMM | 2.2.1 | MIT |
| SQLite3MC.PCLRaw (bundle, lib and provider), with SQLite3 Multiple Ciphers | 2.8.0 | MIT. SQLite itself is in the public domain |
| SQLitePCLRaw.core | 3.0.2 | Apache-2.0 |
| org.k2fsa.sherpa.onnx, only its .NET part | 2.0.4 | Apache-2.0 |
| System.Numerics.Tensors | 9.0.0 | MIT |
| System.Speech | 10.0.16 | MIT |
| Velopack, with its installer and updater | 1.2.161 | MIT |
| Whisper.net, Whisper.net.Runtime, Whisper.net.Runtime.Vulkan (whisper.cpp and ggml inside) | 1.8.1 | MIT |

The exact list of a release is its SBOM, the `.cdx.json` file.

## Downloaded when needed

| What | Version | License stated |
| --- | --- | --- |
| Whisper speech models `base.en`, `medium.en` | OpenAI's, converted by Whisper.net (tag v5) | MIT |
| Silero VAD | 5.1.2 | MIT |
| sherpa-onnx, the speech program for Pocket TTS and Kokoro, with ONNX Runtime | 2.0.4 | Apache-2.0; ONNX Runtime MIT. It has no eSpeak NG |
| Pocket TTS, by Kyutai | sherpa-onnx's conversion of 26 January 2026 | CC BY 4.0 |
| Pocket TTS voices Fern, Isla and Ivy: recordings by Alba MacKenna, in `kyutai/tts-voices` | commit 323332d | CC BY 4.0 |
| Pocket TTS voices Nora, Theo and Will: recordings p339, p360 and p259 of the CSTR VCTK corpus, noise removed by Kyutai | commit 323332d | CC BY 4.0 |
| Kokoro 82M with its voices and word lists | 1.0 | Apache-2.0 |
| Piper program | 2023.11.14-2 | MIT; contains eSpeak NG (GPL-3.0) and ONNX Runtime (MIT) |
| Voice: Mike | December 2026 | Data CC0; base model CC0 |
| Voice: Lessac | v1.0.0 | Data under the Blizzard 2013 research license |
| Voice: Amy | v1.0.0 | "See URL"; fine-tuned from Lessac |
| Voice: Ryan | v1.0.0 | Data CC BY-NC-SA 4.0 |
| Voice: Alba | v1.0.0 | Data CC BY 4.0; fine-tuned from Lessac |
| Voice: Northern English | v1.0.0 | Data CC BY-SA 4.0; fine-tuned from Lessac |
| piper-tts (Python, Mike only) | 1.9.2 | GPL-3.0-or-later |
| onnxruntime (Python) | 1.32.0 | MIT |
| numpy (Python) | 2.4.6 or 2.5.5 | BSD-3-Clause and others: 0BSD, MIT, Zlib, CC0-1.0 |
| packaging (Python) | 26.4 | Apache-2.0 or BSD-2-Clause |
| pathvalidate (Python) | 3.3.1 | MIT |
| protobuf (Python) | 7.37.1 | BSD-3-Clause |
| flatbuffers (Python) | 26.12.11 | Apache-2.0 |

llama.cpp, a language model, Kiwix and a copy of Wikipedia are only used if you download them yourself. Their licenses are
between you and their publishers.

## Only for building and testing

xunit and its runner (Apache-2.0), Microsoft.NET.Test.Sdk (MIT), coverlet (MIT), CycloneDX for .NET (Apache-2.0), vpk (MIT),
gitleaks (MIT). None of them are in the installer.

## VoiceDash itself

VoiceDash has no license yet, so others may read this code but have no general permission to use, change or share it. That's
for its owner to decide.
