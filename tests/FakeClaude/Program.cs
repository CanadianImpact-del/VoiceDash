using System.Text.Json;

var question = await Console.In.ReadToEndAsync();
if (question.Contains("SLOW")) await Task.Delay(TimeSpan.FromMinutes(1));
if (question.Contains("SIGNED OUT")) { Console.Error.Write("Invalid API key · Please run /login. You asked: " + question); return 1; }
if (question.Contains("OFFLINE")) { Console.Error.Write("connect ENOTFOUND api.anthropic.com"); return 1; }
if (question.Contains("GARBAGE")) { Console.Write("not json"); return 0; }

Console.OutputEncoding = System.Text.Encoding.UTF8;
var reply = question.Contains("OPEN PAINT") ? "Sure. [[open: Paint]]" : $"{question}|{string.Join(' ', args)}";
Console.Write(JsonSerializer.Serialize(new { result = reply, session_id = "11111111-2222-3333-4444-555555555555", is_error = false, usage = new { input_tokens = 3, output_tokens = 4 } }));
return 0;
