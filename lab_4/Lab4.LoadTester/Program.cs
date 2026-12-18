using System.Diagnostics;
using System.Text.Json;

// Приклади:
//   dotnet run -- --base http://localhost:5000 --mode vulnerable --isolation ReadCommitted --count 5
//   dotnet run -- --base http://localhost:5000 --mode vulnerable --isolation RepeatableRead --count 5
//   dotnet run -- --base http://localhost:5000 --mode safe --count 5      (з кроку 5)
var opts = ParseArgs(args);
var baseUrl   = opts.GetValueOrDefault("base", "http://localhost:5000");
var mode      = opts.GetValueOrDefault("mode", "vulnerable");
var isolation = opts.GetValueOrDefault("isolation", "ReadCommitted");
var userId    = int.Parse(opts.GetValueOrDefault("user", "1"));
var count     = int.Parse(opts.GetValueOrDefault("count", "5"));
var delayMs   = int.Parse(opts.GetValueOrDefault("delay", "2000"));

var handler = new HttpClientHandler
{
    ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
};
using var http = new HttpClient(handler)
{
    BaseAddress = new Uri(baseUrl),
    Timeout = TimeSpan.FromSeconds(60)
};

// Якщо задано --scenario, запускаємо сценарії Завдання 2 і виходимо
if (opts.TryGetValue("scenario", out var scenario))
{
    await TransferScenarios.RunAsync(scenario, http, opts);
    return;
}

var path = mode == "safe"
    ? $"tokens/{userId}"
    : $"tokens/vulnerable/{userId}?isolation={isolation}&delayMs={delayMs}";

Console.WriteLine($"Режим: {mode}, ізоляція: {(mode == "safe" ? "Serializable" : isolation)}, паралельних запитів: {count}");

await http.PostAsync($"tokens/{userId}/reset", null);
Console.WriteLine($"Початковий стан: активних токенів = {await GetActiveAsync()}\n");

// Бар'єр: усі запити стартують одночасно
var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var sw = Stopwatch.StartNew();

var tasks = Enumerable.Range(1, count).Select(async i =>
{
    await gate.Task;
    var resp = await http.PostAsync(path, null);
    var body = await resp.Content.ReadAsStringAsync();
    return (Index: i, Status: (int)resp.StatusCode, Elapsed: sw.ElapsedMilliseconds, Body: body);
}).ToList();

gate.SetResult();
var results = await Task.WhenAll(tasks);

foreach (var r in results.OrderBy(r => r.Elapsed))
    Console.WriteLine($"#{r.Index,-2} HTTP {r.Status}  {r.Elapsed,5} ms  {r.Body}");

Console.WriteLine();
Console.WriteLine($"Підсумок: 200 x{results.Count(r => r.Status == 200)}, " +
                  $"400 x{results.Count(r => r.Status == 400)}, " +
                  $"інші x{results.Count(r => r.Status is not (200 or 400))}");

var active = await GetActiveAsync();
Console.WriteLine($"Активних токенів у БД: {active} (ліміт = 2)");
Console.WriteLine(active > 2
    ? ">>> ВРАЗЛИВІСТЬ ВІДТВОРЕНО: квоту обійдено"
    : ">>> Інваріант дотримано");

async Task<int> GetActiveAsync()
{
    var json = await http.GetStringAsync($"tokens/{userId}/active-count");
    return JsonDocument.Parse(json).RootElement.GetProperty("activeTokens").GetInt32();
}

static Dictionary<string, string> ParseArgs(string[] a)
{
    var d = new Dictionary<string, string>();
    for (var i = 0; i + 1 < a.Length; i += 2)
        d[a[i].TrimStart('-')] = a[i + 1];
    return d;
}