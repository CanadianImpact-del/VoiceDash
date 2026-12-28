using System.Text.Json;

// Answers one line of JSON per question, like Claude Code with --input-format and --output-format stream-json.
Console.OutputEncoding = new System.Text.UTF8Encoding(false);
Console.InputEncoding = new System.Text.UTF8Encoding(false);
void Out(object line) => Console.WriteLine(JsonSerializer.Serialize(line));
void Piece(string text) => Out(new { type = "stream_event", @event = new { type = "content_block_delta", delta = new { type = "text_delta", text } } });
void Result(string result, bool error = false) =>
    Out(new { type = "result", subtype = error ? "error_during_execution" : "success", is_error = error, result, usage = new { input_tokens = 3, output_tokens = 4 } });

int count = 0;
bool slow = false;
Out(new { type = "system", subtype = "init" });
while (Console.ReadLine() is { } line)
{
    using var doc = JsonDocument.Parse(line);
    if (doc.RootElement.GetProperty("type").GetString() == "control_request")
    {
        Out(new { type = "control_response" });
        if (slow) Result("", error: true);
        slow = false;
        continue;
    }
    count++;
    var question = doc.RootElement.GetProperty("message").GetProperty("content").GetString()!;
    question = question[(question.IndexOf("]\n", StringComparison.Ordinal) + 2)..]; // without the date
    if (question.Contains("SLOW")) { slow = true; continue; }
    if (question.Contains("SIGNED OUT")) { Console.Error.Write("Invalid API key · Please run /login. You asked: " + question); return 1; }
    if (question.Contains("TOO OLD")) { Console.Error.Write("error: unknown option '--no-session-persistence'"); return 1; }
    if (question.Contains("OFFLINE")) { Result("connect ENOTFOUND api.anthropic.com", error: true); continue; }
    if (question.Contains("LIMIT")) { Result("You've hit your session limit", error: true); continue; }
    if (question.Contains("GARBAGE")) { Console.WriteLine("not json"); return 0; }
    if (question.Contains("PIECES"))
    {
        foreach (var piece in new[] { "First sen", "tence. Second one [", "1]. [", "[open: Pa", "int]", "] " }) Piece(piece);
        await Task.Delay(300);
        Piece("Last.");
        Result("First sentence. Second one [1]. [[open: Paint]] Last.");
        continue;
    }
    var reply = question.Contains("OPEN PAINT") ? "Sure. [[open: Paint]]" : $"{question}|question {count}|{string.Join(' ', args)}";
    Piece(reply);
    Result(reply);
    if (question.Contains("LAST ONE")) return 1;
}
return 0;
