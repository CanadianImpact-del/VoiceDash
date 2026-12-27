namespace VoiceDash.Core;

/// <summary>A file VoiceDash downloads. The address can't change under it, and the hash says exactly which bytes are right.</summary>
/// <param name="Name">What to call it when talking to the user.</param>
public sealed record DownloadItem(string Name, string Url, long Size, string Sha256);

/// <summary>
/// Everything VoiceDash downloads, in one place. Each hash comes from the publisher where they give one and was
/// confirmed by hashing a real download (27 December 2026). Piper's zip has no published hash, so its is from the
/// download alone. The Python packages for the Mike voice are pinned in piper-requirements.txt.
/// </summary>
public static class Downloads
{
    private const string Voices = "https://huggingface.co/rhasspy/piper-voices/resolve/";
    private const string VoicesV1 = Voices + "375a0fe641dea077c2a47b4e9a056d6da521eed3/"; // tag v1.0.0
    private const string VoicesDec2026 = Voices + "6992629d6fdfcf57cbf19cae34e747a532a390f6/";
    private const string Whisper = "https://huggingface.co/sandrohanea/whisper.net/resolve/3172f1d6a8051229081aeb628e7021e0ee6217a3/"; // tag v5

    public static readonly DownloadItem WhisperBase = new("quick speech model", Whisper + "classic/ggml-base.en.bin",
        147964211, "a03779c86df3323075f5e796cb2ce5029f00ec8869eee3fdfb897afe36c6d002");

    /// <summary>Whisper.net's own conversion: it isn't the same file as whisper.cpp's medium.en-q5_0.</summary>
    public static readonly DownloadItem WhisperMedium = new("accurate speech model", Whisper + "q5_0/ggml-medium.en.bin",
        539225533, "281d4ed3dbc0be071eaf3ee3d9c1b1fac6eb8517387244f3b6fe6ddf733dd32c");

    public static readonly DownloadItem SpeechDetection = new("speech detection model",
        "https://raw.githubusercontent.com/snakers4/silero-vad/6478567951ae5c9979ad7b234185b5515f4be7a1/src/silero_vad/data/silero_vad.onnx", // tag v5.1.2
        2327524, "2623a2953f6ff3d2c1e61740c6cdb7168133479b267dfef114a4a3cc5bdd788f");

    public static readonly DownloadItem Piper = new("Piper voice program",
        "https://github.com/rhasspy/piper/releases/download/2023.11.14-2/piper_windows_amd64.zip",
        22477236, "f3c58906402b24f3a96d92145f58acba6d86c9b5db896d207f78dc80811efcea");

    /// <summary><see cref="VerifiedFiles.TreeHash"/> of the "piper" folder in that zip.</summary>
    public const string PiperFolderHash = "66c750f56e20b67c904e30a5c5ca97ecd18fc92eb758a97f4b9c45aa613ade48";

    /// <summary>A voice's model and its settings file.</summary>
    public sealed record Voice(DownloadItem Model, DownloadItem Config);

    private static Voice Pair(string root, string path, long size, string hash, long configSize, string configHash)
    {
        var id = path[(path.LastIndexOf('/') + 1)..];
        return new Voice(new DownloadItem($"voice {id}", root + path + ".onnx", size, hash),
            new DownloadItem($"voice {id} (settings)", root + path + ".onnx.json", configSize, configHash));
    }

    /// <summary>By id, such as "en_US-lessac-medium".</summary>
    public static readonly IReadOnlyDictionary<string, Voice> PiperVoices = new[]
    {
        Pair(VoicesDec2026, "en/en_US/mike/medium/en_US-mike-medium", 63221984, "6876866e3dfadc7f044bc5e4fbac16c47b5a1e79eaec04e3bb0c2c6e9da8a857",
            6282, "8c6e040667a91624501e4b30c460ef389ad3c995164788c89dd9522151ecbc4c"),
        Pair(VoicesV1, "en/en_US/lessac/medium/en_US-lessac-medium", 63201294, "5efe09e69902187827af646e1a6e9d269dee769f9877d17b16b1b46eeaaf019f",
            4885, "efe19c417bed055f2d69908248c6ba650fa135bc868b0e6abb3da181dab690a0"),
        Pair(VoicesV1, "en/en_US/amy/medium/en_US-amy-medium", 63201294, "b3a6e47b57b8c7fbe6a0ce2518161a50f59a9cdd8a50835c02cb02bdd6206c18",
            4882, "95a23eb4d42909d38df73bb9ac7f45f597dbfcde2d1bf9526fdeaf5466977d77"),
        Pair(VoicesV1, "en/en_US/ryan/high/en_US-ryan-high", 120786792, "b3990d7606e183ec8dbfba70a4607074f162de1a0c412e0180d1ff60bb154eca",
            4166, "c6d3b98f08315cb4bebf0d49d50fc4ff491b503c64b940cd3d5ca28543b48011"),
        Pair(VoicesV1, "en/en_GB/alba/medium/en_GB-alba-medium", 63201294, "401369c4a81d09fdd86c32c5c864440811dbdcc66466cde2d64f7133a66ad03b",
            4888, "aa965a2f02ecced632c2694e1fc72bbff6d65f265fab567ca945918c73dd89f4"),
        Pair(VoicesV1, "en/en_GB/northern_english_male/medium/en_GB-northern_english_male-medium", 63201294, "57a219ae8e638873db7d18893304be5069c42868f392bb95c3ff17f0690d0689",
            4847, "69557ed3d974463453e9b0c09dd99a7ed0e52b8b87b64b357dbeeb2540a97d47"),
    }.ToDictionary(v => v.Model.Name["voice ".Length..]);

    // ---------- the voices that run in VoiceDash's own speech process ----------

    private const string PocketModel = "https://huggingface.co/csukuangfj2/sherpa-onnx-pocket-tts-int8-2026-01-26/resolve/4145e1e8ec6c81dc73a28641c6ab031ab57ea5b3/";
    private const string PocketSounds = "https://huggingface.co/kyutai/tts-voices/resolve/323332d33f997de8394f24a193e1a76df720e01a/";
    private const string KokoroModel = "https://huggingface.co/csukuangfj/kokoro-multi-lang-v1_0/resolve/8da34122463e59320677a45b8b86ff182ba07c82/";

    /// <summary>The program both engines run on: a zip with sherpa-onnx's own copy of ONNX Runtime.</summary>
    public static readonly DownloadItem SpeechRuntime = new("speech program",
        "https://api.nuget.org/v3-flatcontainer/org.k2fsa.sherpa.onnx.runtime.win-x64/2.0.4/org.k2fsa.sherpa.onnx.runtime.win-x64.2.0.4.nupkg",
        9050858, "0be6ec94ff038281433a58a7f88d28f44efd33f6b2e7d72d2200e02df3f7d40d");

    /// <summary>The two files used from that zip.</summary>
    public static readonly IReadOnlyList<(string Path, DownloadItem Item)> SpeechRuntimeFiles =
    [
        ("onnxruntime.dll", new("speech program", "", 17799168, "7f66f939a881baf4f46a2216496798edf4a1429878b646d12674aa62f27d8a25")),
        ("sherpa-onnx-c-api.dll", new("speech program", "", 5864960, "ed3560d8abd22766f97c873c00e51701fa92be2a2b9a20646e21a8cde681fb6a")),
    ];

    /// <summary>Pocket TTS by Kyutai, by the name of the file. The weights are CC BY 4.0.</summary>
    public static readonly IReadOnlyList<(string Path, DownloadItem Item)> PocketFiles =
    [
        ("lm_main.int8.onnx", new("Pocket TTS voice model", PocketModel + "lm_main.int8.onnx", 76341079, "bfc0c7e7e3d72864fa3bb2ee499f62f21ddc1474b885f5f3ca570f8be73e787e")),
        ("lm_flow.int8.onnx", new("Pocket TTS voice model", PocketModel + "lm_flow.int8.onnx", 9962530, "8d627d235c44a597da908e1085ebe241cbbe358964c502c5a5063d18851a5529")),
        ("encoder.onnx", new("Pocket TTS voice model", PocketModel + "encoder.onnx", 72713165, "e8f2f6d301ffb96e398b138a7dc6d3038622d236044636b73d920bab85890260")),
        ("decoder.int8.onnx", new("Pocket TTS voice model", PocketModel + "decoder.int8.onnx", 22693618, "12b0857402d31aead94df19d6783b4350d1f740e811f3a3202c70ad89ae11eea")),
        ("text_conditioner.onnx", new("Pocket TTS voice model", PocketModel + "text_conditioner.onnx", 16388343, "0b84e837d7bfaf2c896627b03e3f080320309f37f4fc7df7698c644f7ba5e6b1")),
        ("token_scores.json", new("Pocket TTS voice model", PocketModel + "token_scores.json", 123616, "5be2f278caf9b9800741f0fd82bff677f4943ec764c356f907213434b622d958")),
        ("vocab.json", new("Pocket TTS voice model", PocketModel + "vocab.json", 69478, "6fb646346cf931016f70c4921aab0900ce7a304b893cb02135c74e294abfea01")),
    ];

    /// <summary>The recordings its voices are taken from.</summary>
    public static readonly IReadOnlyDictionary<string, DownloadItem> PocketVoices = new Dictionary<string, DownloadItem>
    {
        ["casual"] = new("Pocket TTS voice", PocketSounds + "alba-mackenna/casual.wav", 958542, "46264e83cb99115c3d210260e029117566d9c64f20266d10daa78107759ede3e"),
        ["announcer"] = new("Pocket TTS voice", PocketSounds + "alba-mackenna/announcer.wav", 958542, "e8b55193435db043833dda62fb759ee2779ace195811340ee8d28c7c4a4ccc24"),
        ["a-moment-by"] = new("Pocket TTS voice", PocketSounds + "alba-mackenna/a-moment-by.wav", 958542, "a1805f0e3610f0d5985f4abb51979620a012899e810019960310944bbcba509d"),
        ["p259_023_enhanced"] = new("Pocket TTS voice", PocketSounds + "vctk/p259_023_enhanced.wav", 717182, "7aba504fe0b3b16478b69eb27ce6007e3cb42b0c1915b5f1c6a6024ae37d679b"),
        ["p339_023_enhanced"] = new("Pocket TTS voice", PocketSounds + "vctk/p339_023_enhanced.wav", 759340, "2f12e7f155eb3118f55425394f1b049e5b1b67bdc9b3932c8ba4521420aeb84a"),
        ["p360_023_enhanced"] = new("Pocket TTS voice", PocketSounds + "vctk/p360_023_enhanced.wav", 751140, "b6743e9195e5e3fd34fe9d1633ae93f7ffab787b249e45f6467d7d6f7a6ee6ad"),
    };

    /// <summary>Kokoro 82M, version 1.0. The smaller int8 model isn't used: it's slower than real time on a laptop's processor.</summary>
    public static readonly IReadOnlyList<(string Path, DownloadItem Item)> KokoroFiles =
    [
        ("model.onnx", new("Kokoro voice model", KokoroModel + "model.onnx", 325560556, "b40f62b166ac8164b0627ef48a0b358eda0985e272fb03ef5252e7206305da11")),
        ("voices.bin", new("Kokoro voice model", KokoroModel + "voices.bin", 28200960, "1c5a5b983d3d50d8586d437a51f3faa2da7919ce76a013c081e65671a3447c29")),
        ("tokens.txt", new("Kokoro voice model", KokoroModel + "tokens.txt", 687, "6ebb6bb288f20f3ae8d004d3c2ca27697da27c037d75e81a60e2a6a663f95425")),
        ("lexicon-us-en.txt", new("Kokoro voice model", KokoroModel + "lexicon-us-en.txt", 5956885, "7daaab53a181be9885b853a8582bf1838186317e5dadacbcef9c426d6fa0da14")),
        ("lexicon-gb-en.txt", new("Kokoro voice model", KokoroModel + "lexicon-gb-en.txt", 6366635, "c4cbb37316f62210dff52718a7afcaae24f50c032cc75ab47ae67b831d1049e7")),
    ];

    public static IEnumerable<DownloadItem> All =>
        new[] { WhisperBase, WhisperMedium, SpeechDetection, Piper }.Concat(PiperVoices.Values.SelectMany(v => new[] { v.Model, v.Config }))
            .Append(SpeechRuntime).Concat(PocketFiles.Select(f => f.Item)).Concat(PocketVoices.Values).Concat(KokoroFiles.Select(f => f.Item));
}
