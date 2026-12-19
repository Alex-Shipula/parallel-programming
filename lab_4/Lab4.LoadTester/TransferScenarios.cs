using System.Diagnostics;
using System.Text.Json;

public static class TransferScenarios
{
    private record Reply(int Status, long Ms, string Body);

    public static async Task RunAsync(string scenario, HttpClient http, Dictionary<string, string> opts)
    {
        var count = int.Parse(opts.GetValueOrDefault("count", "10"));
        var hold = int.Parse(opts.GetValueOrDefault("hold", "6000"));
        var delay = int.Parse(opts.GetValueOrDefault("delay", "1500"));

        await http.PostAsync("accounts/reset", null);
        Console.WriteLine($"Сценарій: {scenario}");
        await PrintAccountsAsync(http, "Початковий стан");
        var deadlocksBefore = await GetDeadlocksAsync(http);
        Console.WriteLine();

        switch (scenario)
        {
            case "race":
                {
                    // Два одночасні списання по 800 з рахунку, на якому 1000
                    var path = $"transfers/vulnerable?mode=race&from=1&to=2&amount=800&delayMs={delay}";
                    PrintReplies(await BurstAsync(http, new[] { path, path }));
                    break;
                }
            case "audit":
                {
                    // Вразливий переказ тримає FOR UPDATE, а аудит чекає
                    var path = $"transfers/vulnerable?mode=forupdate&from=1&to=2&amount=100&delayMs={hold}";
                    await AuditProbeAsync(http, path);
                    break;
                }
            case "deadlock":
                {
                    // Зустрічні перекази A->B та B->A
                    var ab = $"transfers/vulnerable?mode=deadlock&from=1&to=2&amount=10&delayMs={delay}";
                    var ba = $"transfers/vulnerable?mode=deadlock&from=2&to=1&amount=10&delayMs={delay}";
                    PrintReplies(await BurstAsync(http, new[] { ab, ba }));
                    break;
                }
            case "safe-withdraw":
                {
                    // Тест 1: N одночасних списань по 800 з одного рахунку
                    var path = "transfers?from=1&to=2&amount=800&holdMs=100";
                    PrintReplies(await BurstAsync(http, Enumerable.Repeat(path, count)));
                    break;
                }
            case "audit-safe":
                {
                    // Тест 2: переказ тримає замок, аудит має пройти миттєво
                    await AuditProbeAsync(http, $"transfers?from=1&to=2&amount=100&holdMs={hold}");
                    break;
                }
            case "safe-deadlock":
                {
                    // Тест 3: зустрічні перекази A<->B (за замовчуванням 100 запитів)
                    var n = opts.ContainsKey("count") ? count : 100;
                    var paths = Enumerable.Range(0, n).Select(i => i % 2 == 0
                        ? "transfers?from=1&to=2&amount=1"
                        : "transfers?from=2&to=1&amount=1");
                    PrintReplies(await BurstAsync(http, paths));
                    break;
                }
            case "safe-timeout":
                {
                    // Тест 4: перший переказ тримає замок довше за lock_timeout (3 с)
                    var first = PostAsync(http, $"transfers?from=1&to=2&amount=100&holdMs={hold}");
                    await Task.Delay(500);
                    var second = await PostAsync(http, "transfers?from=1&to=2&amount=100");
                    Console.WriteLine("Другий запит (чекає замок довше за lock_timeout):");
                    PrintReplies(new[] { second });
                    Console.WriteLine("Перший запит:");
                    PrintReplies(new[] { await first });
                    break;
                }
            default:
                Console.WriteLine("Невідомий сценарій");
                return;
        }

        Console.WriteLine();
        await PrintAccountsAsync(http, "Кінцевий стан");
        await Task.Delay(1500);
        var deadlocksAfter = await GetDeadlocksAsync(http);
        Console.WriteLine($"pg_stat_database.deadlocks: {deadlocksBefore} -> {deadlocksAfter}");
    }

    private static async Task AuditProbeAsync(HttpClient http, string transferPath)
    {
        var transfer = PostAsync(http, transferPath);
        await Task.Delay(800); // даємо переказу взяти замок
        Console.WriteLine("Переказ тримає блокування, відправляємо запис аудиту...");
        var audit = await PostAsync(http, "audit/1");
        Console.WriteLine("Аудит:");
        PrintReplies(new[] { audit });
        Console.WriteLine("Переказ:");
        PrintReplies(new[] { await transfer });
    }

    private static async Task<Reply[]> BurstAsync(HttpClient http, IEnumerable<string> paths)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = paths.Select(async p => { await gate.Task; return await PostAsync(http, p); }).ToList();
        gate.SetResult();
        return await Task.WhenAll(tasks);
    }

    private static async Task<Reply> PostAsync(HttpClient http, string path)
    {
        var sw = Stopwatch.StartNew();
        var resp = await http.PostAsync(path, null);
        var body = await resp.Content.ReadAsStringAsync();
        return new Reply((int)resp.StatusCode, sw.ElapsedMilliseconds, body);
    }

    private static void PrintReplies(IReadOnlyList<Reply> replies)
    {
        for (var i = 0; i < replies.Count; i++)
            Console.WriteLine($"#{i + 1,-3} HTTP {replies[i].Status}  {replies[i].Ms,5} ms  {replies[i].Body}");
        var summary = replies.GroupBy(r => r.Status).OrderBy(g => g.Key).Select(g => $"{g.Key} x{g.Count()}");
        Console.WriteLine($"Підсумок: {string.Join(", ", summary)}");
    }

    private static async Task PrintAccountsAsync(HttpClient http, string title)
    {
        var json = await http.GetStringAsync("accounts");
        var root = JsonDocument.Parse(json).RootElement;
        Console.WriteLine($"{title}:");
        foreach (var a in root.GetProperty("accounts").EnumerateArray())
            Console.WriteLine($"  {a.GetProperty("ownerName").GetString(),-18} {a.GetProperty("balance").GetDecimal(),8}");
        var total = root.GetProperty("total").GetDecimal();
        Console.WriteLine(total == 3000m
            ? $"  Сума: {total} >>> інваріант дотримано"
            : $"  Сума: {total} >>> ІНВАРІАНТ ПОРУШЕНО (очікувалось 3000)");
    }

    private static async Task<long> GetDeadlocksAsync(HttpClient http)
    {
        var json = await http.GetStringAsync("diag/stats");
        return JsonDocument.Parse(json).RootElement
            .GetProperty("database")[0].GetProperty("deadlocks").GetInt64();
    }
}