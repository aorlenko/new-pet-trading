global using Xunit;
global using System.Text.Json.Nodes;
global using System.Text.Json;
using System.Diagnostics;
using System.Net.Http.Json;
using System.Reflection;
using Microsoft.Data.Sqlite;

// One process and database per case. Kestrel chooses a free loopback port.
public partial class Api : IDisposable
{
    readonly DirectoryInfo root = Directory.CreateTempSubdirectory("pets-");
    readonly Dictionary<string, HttpClient> clients = new();
    readonly List<IDisposable> streams = new();
    Process? server;
    enum Host { Production, TestEndpoints, RecordRefresh }
    Host host;
    static readonly string ShippedApi = typeof(Api).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(item => item.Key == "ShippedApi").Value!;
    string Database => $"Data Source={root.FullName}/test.db;Pooling=False";
    const string Session = "identity/session", Feed = "me/notifications", Panel = "me/trader-panel";

    void Start(Host api = Host.Production, int? tick = null, bool seedCash = false)
    {
        Stop();
        host = api;
        var assembly = host == Host.Production ? ShippedApi : Path.Join(AppContext.BaseDirectory, "Api.dll");
        var info = new ProcessStartInfo("dotnet")
        {
            ArgumentList = { assembly, "--urls", "http://127.0.0.1:0" },
            WorkingDirectory = root.FullName, RedirectStandardOutput = true
        };
        info.Environment["ConnectionStrings__TradingPets"] = Database;
        info.Environment["Logging__LogLevel__Default"] = "Warning";
        info.Environment["Logging__LogLevel__Microsoft.Hosting.Lifetime"] = "Information";
        if (host != Host.Production) info.Environment["RecordRefresh"] = (host == Host.RecordRefresh).ToString();
        foreach (var (trader, cash) in new[] { ("a", "470"), ("b", "500"), ("c", "450") })
        {
            var key = "Accounts__StartingCash__trader-" + trader;
            if (seedCash) info.Environment[key] = cash;
            else info.Environment.Remove(key);
        }
        if (tick != null) info.Environment["ValuationScheduler__IntervalSeconds"] = tick.ToString();
        else info.Environment.Remove("ValuationScheduler__IntervalSeconds");
        var ready = new TaskCompletionSource<string>();
        server = new Process { StartInfo = info };
        server.OutputDataReceived += (_, e) =>
        {
            const string label = "Now listening on: ";
            if (e.Data == null) ready.TrySetException(new Exception("Test API exited"));
            else if (e.Data.Contains(label)) ready.TrySetResult(e.Data.Split(label)[1].Trim());
        };
        server.Start();
        server.BeginOutputReadLine();
        var url = ready.Task.WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
        foreach (var user in new[] { "-", "a", "b", "c" })
            clients[user] = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
                { BaseAddress = new Uri(url + "/api/v1/"), Timeout = TimeSpan.FromSeconds(15) };
        using var health = clients["-"].GetAsync("/health/ready").GetAwaiter().GetResult();
        Assert.Equal(200, (int)health.StatusCode);
        foreach (var user in new[] { "a", "b", "c" }) Login(user, user);
    }

    void Stop()
    {
        foreach (var stream in streams) stream.Dispose();
        streams.Clear();
        foreach (var client in clients.Values) client.Dispose();
        clients.Clear();
        if (server == null) return;
        if (!server.HasExited) server.Kill();
        server.WaitForExit();
        server.Dispose();
        server = null;
    }

    public void Dispose()
    {
        Stop();
        root.Delete(true);
    }

    static void Same(object expected, JsonNode? actual)
    {
        var node = JsonSerializer.SerializeToNode(expected);
        Assert.True(JsonNode.DeepEquals(node, actual), $"Expected {node}, received {actual}");
    }

    JsonNode Call(string who, string path, int status = 200, object? body = null, string? method = null,
        Action<HttpResponseMessage>? inspect = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method ?? (body == null ? "GET" : "POST")), path);
        if (body is string raw) request.Content = new StringContent(raw, System.Text.Encoding.UTF8, "application/json");
        else if (body != null) request.Content = JsonContent.Create(body);
        using var response = clients[who].SendAsync(request).GetAwaiter().GetResult();
        var content = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        Assert.True(status == 0 || (int)response.StatusCode == status,
            $"{path} expected {status}, received {response.StatusCode} {content}");
        if (path.StartsWith(Panel))
            Assert.Equal("private, no-store", response.Headers.NonValidated["Cache-Control"].ToString());
        inspect?.Invoke(response);
        if (status == 0) return (int)response.StatusCode;
        return response.Content.Headers.ContentType?.MediaType == "application/json" && content.Length > 0
            ? JsonNode.Parse(content)! : new JsonObject();
    }

    void ExpectEmpty401(string path, object? body = null, string? method = null, string user = "-",
        Action<HttpResponseMessage>? inspect = null) =>
        Call(user, path, 401, body, method, response =>
        {
            Assert.Empty(response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult());
            inspect?.Invoke(response);
        });

    JsonNode Post(string who, string path, int status = 200) => Call(who, path, status, method: "POST");

    JsonNode Login(string browser, string user)
    {
        var result = Call(browser, Session, 200, new { username = "trader-" + user, password = "pet-" + user,
            traderId = user == "a" ? "trader-b" : "trader-a" }, inspect: CheckSessionCookie);
        Same(new { traderId = "trader-" + user, displayName = "Trader " + user.ToUpperInvariant() }, result);
        return result;
    }

    static void CheckSessionCookie(HttpResponseMessage response)
    {
        var cookie = response.Headers.GetValues("Set-Cookie").First().ToLowerInvariant();
        foreach (var flag in new[] { "httponly", "samesite=strict", "path=/api" }) Assert.Contains(flag, cookie);
        Assert.True(response.Headers.CacheControl!.NoStore);
    }

    static void ExactNoStore(HttpResponseMessage response) =>
        Assert.Equal("no-store", response.Headers.NonValidated["Cache-Control"].ToString());

    StreamReader Listen(string who) => Listen(who, "refresh");
    StreamReader Listen(string who, string path)
    {
        var response = clients[who].GetAsync(path, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult();
        streams.Add(response);
        response.EnsureSuccessStatusCode();
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType!.MediaType);
        ExactNoStore(response);
        var reader = new StreamReader(response.Content.ReadAsStream());
        streams.Add(reader);
        Assert.Equal(": connected", Line(reader));
        Assert.Equal("", Line(reader));
        return reader;
    }

    static readonly TimeSpan RefreshTimeout = TimeSpan.FromSeconds(5);

    static string Line(StreamReader stream, TimeSpan? timeout = null) =>
        stream.ReadLineAsync().WaitAsync(timeout ?? RefreshTimeout).GetAwaiter().GetResult()!;

    // Comments, payload and terminating blank line share one deadline.
    static string[] Frame(StreamReader stream, TimeSpan? timeout = null, Task<string?>? firstLine = null)
    {
        var clock = Stopwatch.StartNew();
        var budget = timeout ?? RefreshTimeout;
        string Next()
        {
            var remaining = budget - clock.Elapsed;
            if (remaining <= TimeSpan.Zero) throw new TimeoutException("Refresh frame overdue");
            return Line(stream, remaining);
        }
        var line = firstLine == null ? Next() : firstLine.WaitAsync(budget).GetAwaiter().GetResult()!;
        while (line.StartsWith(':')) { Assert.Empty(Next()); line = Next(); }
        Assert.Equal("event: refresh", line);
        var data = Next();
        Assert.StartsWith("data: ", data);
        Assert.Empty(Next());
        Assert.True(clock.Elapsed <= budget, $"Refresh frame exceeded {budget}");
        var json = JsonNode.Parse(data[6..])!;
        Assert.Single(json.AsObject());
        var resources = json["resources"]!.Deserialize<string[]>()!;
        Assert.Equal(resources.Length, resources.Distinct().Count());
        return resources;
    }

    // Keep each pending read so a subsequent frame can resume on the same subscription.
    static async Task<Task<string?>[]> Silent(int seconds, params StreamReader[] readers)
    {
        var reads = readers.Select(reader => reader.ReadLineAsync()).ToArray();
        await Task.Delay(TimeSpan.FromSeconds(seconds));
        Assert.All(reads, read => Assert.False(read.IsCompleted));
        return reads;
    }

    object? Sql(string query, params object[] values)
    {
        using var db = new SqliteConnection(Database);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = query;
        for (int i = 0; i < values.Length; i++) command.Parameters.AddWithValue("$p" + i, values[i]);
        return command.ExecuteScalar();
    }

    void Pet(string id, string owner = "a", double years = 0, int health = 100, int desirability = 8, string breed = "poodle") =>
        PetAt(id, DateTimeOffset.UtcNow.AddDays(-365.25 * years), owner, health, desirability, breed);

    void PetAt(string id, DateTimeOffset created, string owner, int health, int desirability, string breed) =>
        Sql("INSERT INTO Pets (Id,BreedId,OwnerId,CreatedAt,Health,Desirability) VALUES ($p0,$p1,$p2,$p3,$p4,$p5)",
            id, breed, "trader-" + owner, created, health, desirability);

    // Derive the deadline from the creation time that SQLite actually stored.
    DateTimeOffset PetExpiringAt(DateTimeOffset expiry, string id, string breed, int lifespanYears)
    {
        var lifespan = TimeSpan.FromDays(365.25 * lifespanYears);
        PetAt(id, expiry - lifespan, "a", 80, 5, breed);
        return DateTimeOffset.Parse((string)Sql("SELECT CreatedAt FROM Pets WHERE Id=$p0", id)!,
            System.Globalization.CultureInfo.InvariantCulture) + lifespan;
    }

    void Setup(params string[] pets) => Setup(Host.Production, pets);

    void Setup(Host api, params string[] pets)
    {
        Start(api);
        Sql("UPDATE TraderCashPositions SET AvailableCash='100.0',LockedCash='0.0'");
        foreach (var pet in pets) Pet(pet);
    }

    void Cash(string who, decimal available, decimal locked)
    {
        foreach (var (column, expected) in new[] { ("AvailableCash", available), ("LockedCash", locked) })
            Assert.Equal(expected, StoredDecimal($"SELECT {column} FROM TraderCashPositions WHERE TraderId=$p0", "trader-" + who));
    }

    string ListPet(string petId, string who = "a", decimal askingPrice = 50) =>
        CreateListing(petId, who, askingPrice)["listingId"]!.GetValue<string>();

    JsonNode CreateListing(string petId, string who, decimal askingPrice)
    {
        var listing = Call(who, "listings", 201, new { petId, askingPrice });
        var listingId = listing["listingId"]!.GetValue<string>();
        Assert.False(string.IsNullOrWhiteSpace(listingId));
        var listedAt = listing["listedAt"]!.GetValue<string>();
        Assert.Matches(@"T.*(Z|[+-]\d{2}:\d{2})$", listedAt);
        _ = listing["listedAt"]!.GetValue<DateTimeOffset>();
        Same(new { listingId, petId, sellerId = "trader-" + who, askingPrice, listedAt }, listing);
        return listing;
    }
    string Bid(string id, decimal amount, string who = "b")
    {
        var result = Call(who, $"listings/{id}/bids", 201, new { amount });
        var bidId = (string)result["bidId"]!;
        Assert.False(string.IsNullOrWhiteSpace(bidId));
        var petId = (string)Sql("SELECT PetId FROM Listings WHERE ListingId=$p0", id)!;
        Same(new { bidId, listingId = id, petId, amount, status = "active" }, result);
        return bidId;
    }

    JsonNode RaceRequest(string path, object? body = null, string who = "a")
    {
        JsonNode? response = null;
        var status = Call(who, path, 0, body, "POST",
            r => response = JsonNode.Parse(r.Content.ReadAsStream()));
        return new JsonObject { ["status"] = status, ["body"] = response };
    }

    static async Task<int[]> Race(Func<JsonNode> first, Func<JsonNode> second) =>
        (await RaceResponses(first, second)).Select(node => (int)node).ToArray();

    static async Task<JsonNode[]> RaceResponses(Func<JsonNode> first, Func<JsonNode> second)
    {
        using var gate = new Barrier(2);
        Task<JsonNode> Run(Func<JsonNode> act) => Task.Run(() =>
        {
            Assert.True(gate.SignalAndWait(TimeSpan.FromSeconds(10)));
            return act();
        });
        return await Task.WhenAll(Run(first), Run(second));
    }
}
