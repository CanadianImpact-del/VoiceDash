using System.Globalization;
using System.Text.RegularExpressions;
using static VoiceDash.Core.Database;

namespace VoiceDash.Core;

/// <summary>A question that was asked out loud, and its answer.</summary>
/// <param name="CanAge">The answer can go out of date, or fitted only that moment. It's never given again by itself.</param>
public sealed record Exchange(long Id, DateTimeOffset At, long Conversation, string Model, string Question, string Answer, bool CanAge);

/// <param name="Same">The same question, word for word. Otherwise one like it, to be offered.</param>
public sealed record EarlierAnswer(Exchange Exchange, bool Same);

/// <summary>
/// Decides whether an old answer may be given again. A wrong one is worse than asking a model twice, so a question must have
/// a form whose answers don't change, and be about nothing that does. In doubt it's no.
/// </summary>
public static partial class Reuse
{
    // Leaves out what only makes a sentence polite. Everything else has to be the same.
    [GeneratedRegex(@"^(?:(?:please|hey|hi|so|okay|ok|and|well|um|uh|(?:can|could|would) you (?:please )?(?:tell|explain to) me|do you (?:happen to )?know|tell me|i (?:want|would like) to know)[\s,]+)+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Before();
    [GeneratedRegex(@"[\s,]+(?:please|thanks|thank you)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex After();

    /// <summary>A question without its politeness and end marks. Names, numbers, signs and capitals stay, for "US" isn't "us" and C# isn't C.</summary>
    public static string Key(string question)
    {
        var s = string.Join(' ', question.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Trim(' ', '?', '!', '.', ',');
        s = After().Replace(Before().Replace(s, ""), "");
        var words = s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => w.Replace('’', '\'').Trim('?', '!', ',', ';', ':', '"', '“', '”').TrimEnd('.')).Where(w => w.Length > 0).ToArray();
        if (words.Length == 0) return "";
        words[0] = words[0].ToLowerInvariant();
        words[0] = words[0] switch { "what's" or "whats" => "what is", "who's" => "who is", "where's" => "where is", "how's" => "how is", "when's" => "when is", var w => w };
        return string.Join(' ', words);
    }

    // Forms whose answers stay the same: what a thing is, why something is so, who made it, sums, how to do something.
    [GeneratedRegex(@"^(?:what (?:is|are) (?:an? \w[\w' -]{1,40}|the (?:capital|meaning|opposite|definition|plural|past tense|chemical (?:symbol|formula)|formula|square root|boiling point|freezing point|melting point|atomic (?:number|weight)|difference|purpose|origin|etymology) (?:of|for|between) .+|\d[\d.,]* (?:plus|minus|times|divided by|percent of|[-+*/x%]) .+|[\w'-]+(?: [\w'-]+)?)" +
        @"|what does .+ (?:mean|stand for|do)|what do .+ (?:mean|eat)|what (?:causes|caused) .+|define .+|(?:how do you )?(?:spell|pronounce) .+|(?:translate|how do you say) .+" +
        @"|why (?:is|are|do|does|did|was|were|can|can't|don't|doesn't) .+|how (?:does|do|did) .+ (?:work|form|fly|swim|breathe|grow|sleep|communicate)" +
        @"|how (?:do you|to|should you|can you) .+|how (?:many|much) .+ (?:in|are in|make|does) .+|how (?:far|big|heavy|tall|deep|hot) (?:is|are) (?:the )?[\w' -]+" +
        @"|who (?:wrote|invented|painted|discovered|composed|directed|founded|designed|built|was) .+|(?:when|where|in what year|what year) (?:was|were|did) .+|what year .+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Lasting();

    // It leans on what was said before, or on who and where the owner is.
    [GeneratedRegex(@"\b(?:it|its|it's|itself|that|that's|this|these|those|they|they're|them|their|he|he's|him|his|she|she's|her|hers|one|ones|thing|things|here|same|again|else|other|others|another|more|instead|also|too|above|before|previous|earlier|" +
        @"continue|former|latter|both|i|i'm|i've|i'd|me|my|mine|we|we're|us|our|ours|you|your|yours|yourself|dwayne|claude)\b", RegexOptions.CultureInvariant)]
    private static partial Regex Leans();

    // What changes, or where an old or wrong answer does harm. Beginnings of words.
    [GeneratedRegex(@"\b(?:" +
        // time
        @"now|today|tonight|tomorrow|yesterday|current|present|latest|newest|recent|still|yet|nowadays|lately|moment|week|month|season|soon|next|upcoming|until|ago|so far|age\b|old\b|alive|dead\b|die\b|died|dies|married|clock|o'clock|time\b|times\b|date\b|dates\b|calendar|holiday|" +
        // who or what is first at the moment
        @"president|prime minister|minister|king\b|queen\b|pope|mayor|governor|senator|chancellor|ceo|chief|head of|leader|boss|owner|owns|coach|captain|champion|winner|won\b|win\b|wins\b|winning|score|record|rank|top\b|best|worst|richest|poorest|biggest|largest|smallest|tallest|highest|longest|fastest|popular|favou?rite|trend|famous|population|how many people|" +
        // weather, news, prices, timetables
        @"weather|rain|snow|storm|forecast|sunny|sunrise|sunset|sunburn|temperature outside|news|headline|happening|happened to|election|vote|polls?\b|war\b|strike|pric|cost|cheap|expensive|worth|value|stock|share|crypto|bitcoin|currenc|exchange|dollar|euro\b|euros|pound|" +
        @"schedul|timetable|opening|open\b|opens|closed|closes|hours|flight|train|bus\b|traffic|route|near|nearest|deliver|appointment|meeting|event|playing|showing|streaming|on tv|" +
        // software, the owner's work and PC
        @"version|update|upgrade|releas|install|download|software|driver|support|windows|linux|macos|ios\b|android|iphone|browser|chrome|firefox|edge\b|python|javascript|typescript|dotnet|\.net|node\b|docker|kubernetes|github|git\b|api\b|sdk|framework|library|librar|" +
        @"file|folder|document|code\b|repo|branch|commit|project|bug\b|error|test|build\b|deploy|server|database|battery|cpu|gpu|memory|disk|drive\b|volume|wifi|wi-fi|network|internet|computer|laptop|pc\b|screen|monitor|printer|app\b|apps\b|window|process|running|model|ai\b|" +
        // health and safety
        @"health|doctor|hospital|medic|drug|dose|dosage|mg\b|pill|tablet|symptom|disease|illness|ill\b|sick|pain|hurt|injur|cancer|pregnan|birth control|baby|babies|vaccin|allerg|blood|heart|diabet|pressure|diet|calorie|vitamin|supplement|infect|treat|cure|therap|mental|depress|anxi|suicid|stress|poison|toxic|safe|danger|overdose|alcohol|drunk|smok|bleed|burn|fever|headache|" +
        @"aspirin|ibuprofen|paracetamol|acetaminophen|antibiotic|insulin|emergency|first aid|cpr\b|chok|bleach|ammonia|" +
        // law and money
        @"legal|illegal|law\b|laws|lawyer|court|sue\b|sued|contract|licen[cs]|permit|visa|passport|immigra|citizen|police|arrest|rights|crime|criminal|guilt|penalt|fined?\b|allowed|regulat|copyright|patent|" +
        @"money|tax|loan|mortgage|interest|invest|insur|salary|wage|pay\b|pays|paid|bank|credit|debt|budget|pension|retire|rent\b|inflation|econom|gdp)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Changes();

    // An answer that says itself that it may not last, or that isn't one.
    [GeneratedRegex(@"\b(?:as of|currently|right now|at the moment|today|this year|latest|recently|up to date|may have changed|can change|might have|knowledge cutoff|training|i'm not sure|i am not sure|i don't know|i do not know|i don't have|i can't|i cannot|i couldn't|unable to|i won't|sorry|" +
        @"which one|do you mean|did you mean|could you clarify|let me know which|i've (?:opened|set|sent|started)|i (?:opened|started|searched)|weather|price)\b|\?\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Unsure();

    [GeneratedRegex(@"\b(?:are|is|were|was) there\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Existing();
    [GeneratedRegex(@"\b\d{4}\b", RegexOptions.CultureInvariant)]
    private static partial Regex Year();

    /// <summary>May an answer to this ever be given a second time?</summary>
    public static bool Lasts(string question, DateTimeOffset now)
    {
        var key = Key(question);
        if (key.Length is < 8 or > 200 || !Lasting().IsMatch(key)) return false;
        // "How do you" speaks to nobody.
        var about = Regex.Replace(Existing().Replace(key, " "), @"^(?:how (?:do|can|should) you|how do you say)\b", " ", RegexOptions.IgnoreCase);
        return !Leans().IsMatch(about.ToLowerInvariant()) && !Regex.IsMatch(key, @"\bthere\b(?<!(?:are|is|were|was) there)", RegexOptions.IgnoreCase) && !Changes().IsMatch(key)
            && !Year().Matches(key).Any(y => int.Parse(y.Value, CultureInfo.InvariantCulture) is var n && n >= now.Year - 2 && n <= now.Year + 100);
    }

    public static bool AnswerLasts(string answer) => answer.Trim().Length >= 2 && !Unsure().IsMatch(answer);

    private static readonly HashSet<string> Turns = [.. ("not no never none without except don't doesn't didn't isn't aren't wasn't weren't can't cannot won't shouldn't couldn't wouldn't on off up down in out before after over under above below left right first last more less " +
        "most least start stop begin end open close enable disable increase decrease add remove max min maximum minimum hot cold high low old new long short big small buy sell win lose north south east west to from only all any").Split(' ')];

    /// <summary>
    /// Alike enough to offer: the same names, numbers, and small words that turn a meaning around, and at most one other word different.
    /// </summary>
    public static bool Alike(string a, string b)
    {
        string[] x = Key(a).Split(' '), y = Key(b).Split(' ');
        static IEnumerable<string> Fixed(string[] words) => words.Where((w, i) => w.Any(char.IsDigit) || i > 0 && char.IsUpper(w[0]) || w.Any(c => !char.IsLetter(c) && c is not ('\'' or '-')) || Turns.Contains(w.ToLowerInvariant()));
        if (!Fixed(x).SequenceEqual(Fixed(y))) return false;
        var (p, q) = (Memory.Stems(a), Memory.Stems(b));
        int same = p.Intersect(q).Count();
        return same >= 2 && p.Count - same <= 1 && q.Count - same <= 1 || same >= 1 && p.SetEquals(q);
    }
}

/// <summary>What was asked and answered, when the owner wants it kept. In the encrypted database, and only there.</summary>
public sealed class Conversations(Database db)
{
    internal const string Tables5 =
        """
        CREATE TABLE exchange (id INTEGER PRIMARY KEY, at TEXT NOT NULL, conversation INTEGER NOT NULL, model TEXT NOT NULL, question TEXT NOT NULL, answer TEXT NOT NULL,
            key TEXT NOT NULL, can_age INTEGER NOT NULL);
        CREATE INDEX exchange_at ON exchange(at);
        CREATE INDEX exchange_key ON exchange(key);
        CREATE VIRTUAL TABLE exchange_text USING fts5(question, answer, tokenize = 'porter unicode61 remove_diacritics 2');
        INSERT INTO exchange_text(exchange_text, rank) VALUES ('secure-delete', 1);
        """;

    public const int DefaultDays = 30, MostDays = 365, LongestAnswer = 4000;

    /// <summary>Keeps an exchange, unless there's anything in it that looks like a secret or it's too long to be of use.</summary>
    /// <param name="lasting">False when the answer leaned on something else: an earlier question, or something that was done for it.</param>
    /// <returns>Its number, or null when it wasn't kept.</returns>
    public async Task<long?> SaveAsync(string question, string answer, string model, long conversation, bool lasting, DateTimeOffset now, int keepDays, SecretFilter secrets)
    {
        (question, answer) = (question.Trim(), answer.Trim());
        if (question.Length is 0 or > 400 || answer.Length is 0 or > LongestAnswer || secrets.Clean(question).Found || secrets.Clean(answer).Found) return null;
        bool canAge = !lasting || !Reuse.Lasts(question, now) || !Reuse.AnswerLasts(answer);
        return await db.ReadAsync<long?>(c =>
        {
            using var all = c.BeginTransaction();
            Insert(c, "exchange", ("at", Time(now)), ("conversation", conversation), ("model", model), ("question", question), ("answer", answer), ("key", Reuse.Key(question)), ("can_age", canAge ? 1 : 0));
            var id = Convert.ToInt64(Scalar(c, "SELECT last_insert_rowid()"), CultureInfo.InvariantCulture);
            Run(c, "INSERT INTO exchange_text (rowid, question, answer) VALUES ($i, $q, $a)", ("i", id), ("q", question), ("a", answer));
            Expire(c, keepDays, now);
            all.Commit();
            return id;
        }, null);
    }

    private const string Columns = "id, at, conversation, model, question, answer, can_age";
    private static Exchange Row(Microsoft.Data.Sqlite.SqliteDataReader r) => new(r.GetInt64(0), Moment(r.GetString(1)), r.GetInt64(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetInt64(6) != 0);

    /// <summary>An earlier answer that can be given again, or one worth offering. Null: ask a model.</summary>
    /// <param name="model">Only from this one, when the owner asked for it by name.</param>
    public Task<EarlierAnswer?> FindAsync(string question, DateTimeOffset now, int keepDays, string? model = null)
    {
        if (!Reuse.Lasts(question, now)) return Task.FromResult<EarlierAnswer?>(null);
        var since = Time(now.AddDays(-keepDays));
        return db.ReadAsync<EarlierAnswer?>(c =>
        {
            // The rules are asked again: they may have become stricter since it was saved.
            bool Fine(Exchange e) => !e.CanAge && Reuse.Lasts(e.Question, now) && Reuse.AnswerLasts(e.Answer) && (model is null || e.Model == model) && e.At <= now;
            var same = Rows(c, $"SELECT {Columns} FROM exchange WHERE key = $k AND at >= $s ORDER BY at DESC LIMIT 5", Row, ("k", Reuse.Key(question)), ("s", since)).FirstOrDefault(Fine);
            if (same is not null) return new(same, true);
            var words = Memory.Words(question);
            if (words.Count == 0) return null;
            var like = Rows(c, $"SELECT {Columns} FROM exchange WHERE id IN (SELECT rowid FROM exchange_text WHERE exchange_text MATCH $m ORDER BY rank LIMIT 30) AND at >= $s ORDER BY at DESC", Row,
                ("m", "question : (" + Match(words) + ")"), ("s", since)).FirstOrDefault(e => Fine(e) && Reuse.Alike(question, e.Question));
            return like is null ? null : new(like, false);
        }, null);
    }

    /// <summary>The same question, whatever the answer: for "have I asked this before".</summary>
    public Task<Exchange?> AskedAsync(string question, long except) => db.ReadAsync<Exchange?>(c =>
        Rows(c, $"SELECT {Columns} FROM exchange WHERE key = $k AND id <> $x ORDER BY at DESC LIMIT 1", Row, ("k", Reuse.Key(question)), ("x", except)).FirstOrDefault(), null);

    /// <summary>The newest first. With words: those with all of them.</summary>
    public Task<IReadOnlyList<Exchange>?> SearchAsync(string about, DateTimeOffset? since = null, DateTimeOffset? until = null, int most = 200) => db.ReadAsync<IReadOnlyList<Exchange>?>(c =>
    {
        var words = Memory.Words(about);
        var (from, to) = (("s", (object?)(since is { } s ? Time(s) : "")), ("u", (object?)(until is { } u ? Time(u) : "9")));
        if (words.Count == 0) return about.Trim().Length > 0 ? [] : Rows(c, $"SELECT {Columns} FROM exchange WHERE at >= $s AND at < $u ORDER BY at DESC LIMIT {most}", Row, from, to);
        return Rows(c, $"SELECT {Columns} FROM exchange WHERE at >= $s AND at < $u AND id IN (SELECT rowid FROM exchange_text WHERE exchange_text MATCH $m) ORDER BY at DESC LIMIT {most}", Row,
            ("m", string.Join(" AND ", words.Select(Quoted))), from, to);
    }, null);

    private static string Quoted(string w) => $"\"{w.Replace("\"", "")}\"";
    private static string Match(IReadOnlyList<string> words) => string.Join(" OR ", words.Select(Quoted));

    public Task<bool> DeleteAsync(long id) => db.WriteAsync(c =>
    {
        Run(c, "DELETE FROM exchange_text WHERE rowid = $i", ("i", id));
        Run(c, "DELETE FROM exchange WHERE id = $i", ("i", id));
    });

    public Task<bool> TrimAsync(int keepDays, DateTimeOffset now) => db.WriteAsync(c => Expire(c, keepDays, now));

    private static void Expire(Microsoft.Data.Sqlite.SqliteConnection c, int keepDays, DateTimeOffset now)
    {
        var limit = Time(now.AddDays(-Math.Clamp(keepDays, 1, MostDays)));
        Run(c, "DELETE FROM exchange_text WHERE rowid IN (SELECT id FROM exchange WHERE at < $l)", ("l", limit));
        Run(c, "DELETE FROM exchange WHERE at < $l", ("l", limit));
    }

    public Task<bool> ClearAsync() => db.WriteAsync(Clear);

    internal static void Clear(Microsoft.Data.Sqlite.SqliteConnection c)
    {
        Run(c, "DELETE FROM exchange_text");
        Run(c, "DELETE FROM exchange");
        Run(c, "VACUUM");
    }
}
