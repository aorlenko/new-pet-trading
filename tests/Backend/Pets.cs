public partial class Api
{
    const string Purchase = "new-pet-purchases";
    static object Order(params (string breed, object quantity)[] lines) =>
        new { lines = lines.Select(x => new { x.breed, x.quantity }) };

    string[] PurchaseState() => [
        .. SnapshotRows("SELECT * FROM TraderCashPositions ORDER BY TraderId"),
        .. SnapshotRows("SELECT * FROM BreedSupply ORDER BY BreedId"),
        .. SnapshotRows("SELECT * FROM Pets ORDER BY Id")
    ];

    [Fact]
    public void SinglePurchaseReturnsReceiptEvenWhenRefreshFails()
    {
        Setup(Host.RecordRefresh);
        Call("a", "/test/fail-refresh", method: "POST");
        var result = Call("a", Purchase, 200, Order(("Beagle", 1)));
        Same(90, result["totalRetailPrice"]);
        Same(10, result["availableCash"]);
        Same(2, result["supplies"]![0]!["newSupplyCount"]);
        var pet = Assert.Single(result["pets"]!.AsArray());
        var panel = Call("a", Panel);
        Same(10, panel["availableCash"]);
        var owned = Assert.Single(panel["inventory"]!.AsArray());
        Same(pet!["petId"]!, owned!["lifecycle"]!["petId"]);
    }

    [Fact]
    public async Task PurchaseRejectionsAndRefreshVisibility()
    {
        Setup();
        Sql("UPDATE TraderCashPositions SET AvailableCash='300.0',LockedCash='150.0' WHERE TraderId='trader-a'");
        Sql("UPDATE TraderCashPositions SET AvailableCash='200.0' WHERE TraderId='trader-b'");
        var a = Listen("a");
        var b = Listen("b");
        var shared = new[] { "newSupply", "marketView", "leaderboard" };
        var order = Order(("Labrador", 1), ("Labrador", 1));
        var started = DateTimeOffset.UtcNow;
        var result = Call("a", Purchase, 200, order);
        Same(200, result["totalRetailPrice"]);
        Same(100, result["availableCash"]);
        Same(new[] { new { breedId = "labrador", breed = "Labrador", newSupplyCount = 1 } }, result["supplies"]);
        var pets = result["pets"]!.AsArray();
        Assert.Equal(2, pets.Select(p => p!["petId"]!.ToString()).Distinct().Count());
        Assert.Equal(2, pets.Count);
        Assert.Equal(2L, Sql("SELECT COUNT(*) FROM Pets"));
        foreach (var pet in pets)
        {
            var petId = (string)pet!["petId"]!;
            Assert.NotEmpty(petId);
            Same(new { petId, breed = "Labrador", ageYears = 0, healthPercent = 100, desirability = 8,
                intrinsicValue = 80, mostRecentSecondaryMarketTradePrice = (decimal?)null }, pet);
            Assert.Equal("trader-a", Sql("SELECT OwnerId FROM Pets WHERE Id=$p0 AND BreedId='labrador'", petId));
            Assert.Equal((100m, 8m), StoredMetrics(petId));
            var created = Assert.IsType<string>(Sql("SELECT CreatedAt FROM Pets WHERE Id=$p0", petId));
            Assert.InRange(DateTimeOffset.Parse(created), started, DateTimeOffset.UtcNow);
        }
        Assert.Equal(shared, Frame(a));
        Assert.Equal("traderPanel", Assert.Single(Frame(a)));
        Assert.Equal(shared, Frame(b));
        var before = PurchaseState();
        Same(new { code = "insufficient_available_cash", availableCash = 100, totalRetailPrice = 180 },
            Call("a", Purchase, 409, Order(("Beagle", 2))));
        Assert.Equal(before, PurchaseState());
        var shortfalls = new[] { new { breed = "Labrador", requestedQuantity = 2, newSupplyCount = 1 } };
        Same(new { code = "insufficient_new_supply", shortfalls }, Call("b", Purchase, 409, order));
        Assert.Equal(before, PurchaseState());
        foreach (var request in new[] { Order(("Labrador", 2)), order })
        {
            Same(new { code = "insufficient_new_supply_and_available_cash", availableCash = 100, totalRetailPrice = 200, shortfalls },
                Call("a", Purchase, 409, request));
            Assert.Equal(before, PurchaseState());
        }
        var huge = Call("a", Purchase, 409, Order(("Labrador", long.MaxValue), ("Labrador", 1), ("Beagle", 4)));
        Same(new {
            code = "insufficient_new_supply_and_available_cash", availableCash = 100,
            totalRetailPrice = 922337203685477581160m,
            shortfalls = new[] {
                new { breed = "Labrador", requestedQuantity = 9223372036854775808m, newSupplyCount = 1 },
                new { breed = "Beagle", requestedQuantity = 4m, newSupplyCount = 3 }
            }
        }, huge);
        Assert.Equal(before, PurchaseState());
        Cash("a", 100, 150);
        Cash("b", 200, 0);
        Assert.Equal(2L, Sql("SELECT COUNT(*) FROM Pets"));
        ReferenceData(1);
        var mixed = Call("b", Purchase, 200, Order(("Labrador", 1), ("Goldfish", 1)));
        Same(105, mixed["totalRetailPrice"]);
        Same(95, mixed["availableCash"]);
        Assert.Equal(2, mixed["pets"]!.AsArray().Count);
        Same(80, mixed["pets"]![0]!["intrinsicValue"]);
        Same(2.5m, mixed["pets"]![1]!["intrinsicValue"]);
        Assert.Equal(shared, Frame(b));
        Assert.Equal("traderPanel", Assert.Single(Frame(b)));
        Assert.Equal(shared, Frame(a));
        Assert.Equal(0L, Sql("SELECT Remaining FROM BreedSupply WHERE BreedId='labrador'"));
        Assert.Equal(2L, Sql("SELECT Remaining FROM BreedSupply WHERE BreedId='goldfish'"));
        Assert.Equal(3L, Sql("SELECT Remaining FROM BreedSupply WHERE BreedId='beagle'"));
        await Silent(5, a, b);
    }

    [Fact]
    public void InvalidPurchasesPreserveState()
    {
        Setup();
        var before = PurchaseState();
        ExpectEmpty401(Purchase, Order(("Labrador", 1)));
        Assert.Equal(before, PurchaseState());
        // No body and no content type.
        Same(new { code = "invalid_request" }, Post("a", Purchase, 400));
        Assert.Equal(before, PurchaseState());
        foreach (var body in new object[] { "null", "{}", "{\"lines\":", "{\"lines\":null}", Order(),
            "{\"lines\":[],\"lines\":[]}", "{\"lines\":[null]}", Order(("Labrador", 0)), Order(("Labrador", -1)),
            Order(("Labrador", 1.5)), Order(("Labrador", "2")), Order(("Labrador", 1), ("labrador", 1)),
            new { lines = new[] { new { breed = "Labrador", quantity = 1, price = 0 } } } })
        {
            Same(new { code = "invalid_request" }, Call("a", Purchase, 400, body));
            Assert.Equal(before, PurchaseState());
        }
        ReferenceData(3);
        Cash("a", 100, 0);
        Assert.Equal(0L, Sql("SELECT COUNT(*) FROM Pets"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConcurrentPurchasesCannotOversellOrOverdraw(bool stock)
    {
        Setup();
        if (stock) Sql("UPDATE TraderCashPositions SET AvailableCash='300.0'");
        var count = stock ? 2 : 1;
        var other = stock ? "b" : "c";
        if (!stock) Login(other, "a"); // A second session for the same trader.
        JsonNode Buy(string who, string breed) => RaceRequest(Purchase, Order((breed, count)), who);
        var results = await RaceResponses(() => Buy("a", "Labrador"), () => Buy(other, stock ? "Labrador" : "Beagle"));
        var committed = Assert.Single(results, r => (int)r["status"]! == 200)["body"]!;
        var rejected = Assert.Single(results, r => (int)r["status"]! == 409)["body"]!;
        Same(stock ? "insufficient_new_supply" : "insufficient_available_cash", rejected["code"]);
        Assert.Equal((long)count, Sql("SELECT COUNT(*) FROM Pets"));
        Assert.Equal(60L - count, Sql("SELECT SUM(Remaining) FROM BreedSupply"));
        Assert.Equal(6L - count, Sql("SELECT SUM(Remaining) FROM BreedSupply WHERE BreedId IN ('labrador','beagle')"));
        var total = committed["totalRetailPrice"]!.GetValue<decimal>();
        var prices = ReadRows("SELECT RetailPrice FROM Pets JOIN Breeds ON BreedId=Breeds.Id", row => ParseDecimal(row[0]));
        Assert.Equal(prices.Sum(), total);
        var cash = new[] { "a", "b", "c" }.Sum(user =>
            StoredDecimal("SELECT AvailableCash FROM TraderCashPositions WHERE TraderId=$p0", "trader-" + user));
        Assert.Equal((stock ? 900 : 300) - total, cash);
    }

    // Require the original SQLite TEXT value, including when the expected amount is zero.
    static decimal ParseDecimal(object? stored) =>
        decimal.Parse(Assert.IsType<string>(stored), System.Globalization.CultureInfo.InvariantCulture);

    decimal StoredDecimal(string query, params object[] values) => ParseDecimal(Sql(query, values));

    (decimal, decimal) StoredMetrics(string id) => (StoredDecimal("SELECT Health FROM Pets WHERE Id=$p0", id),
        StoredDecimal("SELECT Desirability FROM Pets WHERE Id=$p0", id));

    [Fact]
    public void LifecycleVisibilityAndCanonicalSnapshot()
    {
        Setup();
        Pet("pet", years: 3, health: 80, desirability: 5);
        var snapshot = Call("a", "pets/pet/lifecycle").AsObject();
        Assert.Equal(3, (double)snapshot["ageYears"]!, 6);
        snapshot.Remove("ageYears");
        Same(new { petId = "pet", breedId = "poodle", lifespanYears = 14, health = 80, desirability = 5,
            intrinsicValue = 34.57m, expired = false }, snapshot);
        foreach (var id in new[] { "pet", "unknown", "Pet" })
            Same(new { code = "petNotFound" }, Call("b", $"pets/{id}/lifecycle", 404));
        Same(new { code = "petNotFound" }, Call("a", "pets/Pet/lifecycle", 404));
        ListPet("pet");
        Call("b", "pets/pet/lifecycle");
        ExpectEmpty401("pets/pet/lifecycle");
        clients["-"].DefaultRequestHeaders.Add("Cookie", "trading-pets-session=invalid");
        ExpectEmpty401("pets/pet/lifecycle");
        Sql("UPDATE Listings SET IsActive=0");
        Same(new { code = "petNotFound" }, Call("b", "pets/pet/lifecycle", 404));
        Call("a", "pets/pet/lifecycle");
    }

    [Fact]
    public async Task LifecycleExpiresBetweenTicks()
    {
        Setup();
        var expiry = PetExpiringAt(DateTimeOffset.UtcNow.AddSeconds(4), "boundary", "poodle", 14);
        const string path = "pets/boundary/lifecycle";
        var current = Call("a", path);
        Same(false, current["expired"]);
        Assert.True((double)current["ageYears"]! < 14);
        var wait = expiry.AddMilliseconds(50) - DateTimeOffset.UtcNow;
        if (wait > TimeSpan.Zero) await Task.Delay(wait);
        var expired = Call("a", path);
        Same(true, expired["expired"]);
        Assert.True((double)expired["ageYears"]! >= 14);
        Same(0, expired["intrinsicValue"]);
        Same(80, expired["health"]);
        Same(5, expired["desirability"]);
    }

    void CheckTick(decimal retail)
    {
        var pet = Call("a", "/api/test/valuation/fresh");
        Same(false, pet["expired"]);
        var health = (decimal)pet["health"]!;
        var desirability = (decimal)pet["desirability"]!;
        Assert.NotEqual((80m, 5m), (health, desirability));
        Assert.InRange(health, 76, 84);
        Assert.InRange(desirability, 4.75m, 5.25m);
        Assert.Equal((health, desirability), StoredMetrics("fresh"));
        var value = retail * health * desirability / 1000 * (1 - (decimal)pet["ageYears"]! / 12);
        Assert.InRange(Math.Abs(value - (decimal)pet["intrinsicValue"]!), 0, 0.005m);
    }

    [Fact]
    public void ConfiguredTickScopesPrivateMetricsAndBoundsUpdates()
    {
        Start(Host.TestEndpoints);
        Pet("fresh", "a", 0, 80, 5, "labrador");
        Pet("upper", "a", 0, 100, 10, "labrador");
        Pet("lower", "a", 0, 0, 1, "labrador");
        // A closed listing must not make the owner's metrics public.
        Sql("INSERT INTO Listings (ListingId,PetId,SellerId,AskingPrice,ListedAt,IsActive) VALUES ('closed','fresh','trader-a','20',0,0)");
        Sql("UPDATE Breeds SET RetailPrice='1000000' WHERE Id='labrador'");
        Start(Host.TestEndpoints, tick: 3);
        var owner = Listen("a");
        var other = Listen("b");
        Selectors(owner, "traderPanel petLifecycle petAnalysis leaderboard");
        Selectors(other, "leaderboard");
        CheckTick(1000000);
        foreach (var id in new[] { "upper", "lower" })
        {
            Assert.Equal(1L, Sql("SELECT COUNT(*) FROM Pets WHERE Id=$p0", id));
            var (health, desirability) = StoredMetrics(id);
            Assert.InRange(health, 0, 100);
            Assert.InRange(desirability, 1, 10);
        }
    }

    static void Selectors(StreamReader reader, string expected, DateTimeOffset? deadline = null) =>
        Assert.Equal(expected.Split(' ').Order(), Frame(reader, deadline - DateTimeOffset.UtcNow).Order());

    [Fact]
    public void PrivateAndPublicExpiryPrecedeDefaultMinuteTick()
    {
        Start(Host.TestEndpoints);
        Pet("fresh", "a", 0, 80, 5, "labrador");
        var now = DateTimeOffset.UtcNow;
        var privateExpiry = PetExpiringAt(now.AddSeconds(8), "private", "labrador", 12);
        var publicExpiry = PetExpiringAt(now.AddSeconds(13), "public", "labrador", 12);
        var publicDeadline = publicExpiry.AddSeconds(3);
        Sql("INSERT INTO Listings (ListingId,PetId,SellerId,AskingPrice,ListedAt,IsActive) SELECT Id,Id,OwnerId,'20',0,Id='public' FROM Pets WHERE Id!='fresh'");
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        Start(Host.TestEndpoints);
        var owner = Listen("a");
        var other = Listen("b");
        Same(false, Call("a", "/api/test/valuation/private")["expired"]);
        Selectors(owner, "traderPanel petLifecycle petAnalysis", publicExpiry);
        Assert.True(DateTimeOffset.UtcNow >= privateExpiry);
        Same(true, Call("a", "/api/test/valuation/private")["expired"]);
        Same(0, Call("a", "/api/test/valuation/private")["intrinsicValue"]);
        Assert.True(DateTimeOffset.UtcNow < publicExpiry);
        Selectors(owner, "traderPanel petLifecycle petAnalysis marketView", publicDeadline);
        Assert.True(DateTimeOffset.UtcNow >= publicExpiry);
        Selectors(other, "petLifecycle petAnalysis marketView", publicDeadline);
        Same(true, Call("b", "/api/test/valuation/public")["expired"]);
        Same(0, Call("b", "/api/test/valuation/public")["intrinsicValue"]);
        Assert.True(DateTimeOffset.UtcNow < publicDeadline);
        Assert.Equal(1L, Sql("SELECT IsActive FROM Listings WHERE PetId='public'"));
        var fresh = Call("a", "/api/test/valuation/fresh");
        Same(80, fresh["health"]);
        Same(5, fresh["desirability"]);
        Assert.Equal((80m, 5m), StoredMetrics("fresh"));
        Assert.Equal(new[] { "marketView", "petAnalysis", "petLifecycle", "traderPanel" }, Frame(owner, TimeSpan.FromSeconds(65)).Except(["leaderboard"]).Order());
        var seconds = elapsed.Elapsed.TotalSeconds;
        Assert.True(seconds >= 59 && seconds < 67, $"The default tick arrived after {seconds} seconds");
        CheckTick(100);
    }
}
