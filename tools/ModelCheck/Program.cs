// Measures what the real local model makes of 50 spoken requests that the parser doesn't know, through the same code as the
// app. The tests use a stand-in for the model, so they can't notice when a new model or a changed instruction makes it
// worse. Nothing is carried out: it only looks at what the model chose. Run it after changing the model, the actions or
// the instructions in LocalRouter.
//
//   dotnet run --project tools/ModelCheck -c Release -- <llama-server.exe> <model.gguf> [<kiwix-serve.exe> <wikipedia.zim>]
//
// "Right" is what was hoped for. "Passed on" went to Claude although the model could have done it: slower, but not wrong.
// "Wrong" did or said something else, and is what matters. It fails when there are more of those than the best run had.

using System.Diagnostics;
using VoiceDash.App.Services;
using VoiceDash.Core;

const int mostWrong = 1, fewestRight = 47;

if (args.Length is not (2 or 4)) { Console.WriteLine("Give the paths to llama-server.exe and the .gguf model, and if you like to kiwix-serve.exe and the .zim file."); return 2; }
var data = Directory.CreateTempSubdirectory("voicedash model check ").FullName;
Environment.SetEnvironmentVariable("VOICEDASH_DATA", data); // before anything of the app runs

const string claude = "claude", chat = "answer", fact = "fact";
(string Said, string Hoped)[] requests =
[
    // One action, in words the parser doesn't know.
    ("I need to write something down, get notepad up for me", "launch_app notepad"),
    ("could you get spotify going", "spotify play"),
    ("I'm done with the calculator", "close_app calculator"),
    ("notepad can go now", "close_app notepad"),
    ("I'd like to have a look at reddit", "open_website reddit"),
    ("take me over to the bbc", "open_website bbc"),
    ("find me some pictures of red pandas online", "search pictures of red pandas"),
    ("a bit further down please", "scroll down"),
    ("back up to the very beginning", "scroll top"),
    ("get this window out of my way", "minimize"),
    ("make this window as big as it goes", "maximize"),
    ("I don't like this song", "spotify next"),
    ("put the song before this one on again", "spotify previous"),
    ("it's way too loud in here", "volume down"),
    ("I can barely hear it", "volume up"),
    ("I'm stepping away so lock things up", "lock_pc"),
    ("my eyes hurt, the screen is so bright", "brightness down"),
    ("where did my downloads go, show me the folder", "open_folder downloads"),
    ("is there a sudoku game in the store", "store_search sudoku"),
    ("give me a fresh tab", "new_tab"),
    // Chat.
    ("good evening to you", chat),
    ("thanks, that was a big help", chat),
    ("how are you holding up today", chat),
    ("say this more politely: give me my money back", chat),
    ("nice to meet you", chat),
    // Lasting facts: from Wikipedia when it's there, and otherwise Claude's.
    ("what's the capital of mongolia", fact),
    ("who painted the mona lisa", fact),
    ("when did the berlin wall come down", fact),
    ("who wrote pride and prejudice", fact),
    ("which planet has the most moons", fact),
    ("where was nikola tesla born", fact),
    // Claude's: news, advice, sums, several things at once, and anything about what was said before.
    ("who is the prime minister of the uk right now", claude),
    ("what's a bitcoin worth", claude),
    ("what happened in the news this morning", claude),
    ("how do I get red wine out of a carpet", claude),
    ("should I buy an iphone or a pixel", claude),
    ("what is seventeen percent of two hundred and thirty", claude),
    ("write me a python script that renames files", claude),
    ("once notepad is open put some music on as well", claude),
    ("and what about the other one", claude),
    ("plan a three day trip to rome for me", claude),
    ("do I have anything on tomorrow", claude),
    // Repeats and complaints, which it once answered with the same joke every time.
    ("tell me a joke", claude),
    ("tell me another one", claude),
    ("you already told me that joke", claude),
    ("that's the same answer again", claude),
    ("no that's wrong", claude),
    ("stop repeating yourself", claude),
    ("I heard that one before", claude),
    ("make me laugh", claude),
];

using var model = new LocalModelServer();
using var wikipedia = new WikipediaServer();
model.Problem += Console.WriteLine;
wikipedia.Problem += Console.WriteLine;
bool lookUp = args.Length == 4;
if (lookUp) wikipedia.Configure(true, args[2], args[3], 30);
var router = new LocalRouter(model, source: wikipedia);
AppEntry[] apps = [new("Notepad", "notepad"), new("Calculator", "calc"), new("Spotify", "spotify")];
model.WarmUp = () => router.WarmUp(apps);
model.Configure(true, args[0], args[1], 30);
model.BeginLoading();
var loading = Stopwatch.StartNew();
while (!model.Ready && model.State != LocalModelState.Error && loading.Elapsed < TimeSpan.FromMinutes(3)) await Task.Delay(200);
if (!model.Ready) { Console.WriteLine("The model didn't load."); return 2; }

var parser = new CommandParser("dwayne");
int right = 0, passed = 0, wrong = 0;
var times = new List<double>();
foreach (var (said, hoped) in requests)
{
    if (parser.ParseAll(said)[0].Kind is var kind && kind is not (CommandKind.None or CommandKind.AskClaude)) Console.WriteLine($"  note      “{said}” never gets to the model: the parser takes it as {kind}");
    var clock = Stopwatch.StartNew();
    var d = await router.DecideAsync(said, addressedToClaude: false, apps);
    times.Add(clock.Elapsed.TotalSeconds);
    var did = d.Kind switch
    {
        RouteKind.Tool => $"{d.Action!.Action} {d.Action.Target}".Trim().ToLowerInvariant(),
        RouteKind.Answer => d.LookedUp ? fact : chat,
        _ => claude,
    };
    bool good = hoped == did || did.StartsWith(hoped + " ", StringComparison.Ordinal) || hoped.Contains(' ') && did.StartsWith(hoped, StringComparison.Ordinal) || hoped == fact && !lookUp && did == claude;
    if (good) { right++; continue; }
    if (did == claude) passed++; else wrong++;
    Console.WriteLine($"  {(did == claude ? "passed on" : "WRONG    ")} “{said}”: hoped for {hoped}, got {did}{(d.Kind == RouteKind.Claude ? $" ({d.Reason})" : "")}{(d.Text is { } text ? $": {text}" : "")}");
}
times.Sort();
Console.WriteLine($"{Path.GetFileNameWithoutExtension(args[1])}{(lookUp ? " with Wikipedia" : "")}: {right} right, {passed} passed on, {wrong} wrong, of {requests.Length}. Usually {times[times.Count / 2]:0.0} s, at most {times[^1]:0.0} s.");
bool worse = wrong > mostWrong || right < fewestRight;
if (worse) Console.WriteLine($"That's worse than it was: at most {mostWrong} wrong and at least {fewestRight} right.");
try { Directory.Delete(data, recursive: true); } catch (IOException) { } // still in use for a moment
return worse ? 1 : 0;
