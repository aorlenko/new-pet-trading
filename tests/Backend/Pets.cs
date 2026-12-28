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
    public void PurchaseRejectionsAndRefreshVisibility()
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
            Assert.Equal("trader-a", Sql("SELECT OwnerId FROM Pets WHERE Id=$p0 AND BreedId='labrador' AND CAST(Health AS NUMERIC)=100 AND CAST(Desirability AS NUMERIC)=8", petId));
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
        Same(new { code = "insufficient_new_supply_and_available_cash", availableCash = 100, totalRetailPrice = 200, shortfalls },
            Call("a", Purchase, 409, order));
        Assert.Equal(before, PurchaseState());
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
        Barrier([a, b]);
        Assert.Equal(0L, Sql("SELECT Remaining FROM BreedSupply WHERE BreedId='labrador'"));
        Assert.Equal(2L, Sql("SELECT Remaining FROM BreedSupply WHERE BreedId='goldfish'"));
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
        JsonNode Buy(string who, string breed) =>
            Call(who, Purchase, 0, Order((breed, count)), inspect: response =>
            {
                if ((int)response.StatusCode == 409)
                {
                    var error = JsonNode.Parse(response.Content.ReadAsStream())!;
                    Same(stock ? "insufficient_new_supply" : "insufficient_available_cash", error["code"]);
                }
            });
        var codes = await Race(() => Buy("a", "Labrador"), () => Buy(stock ? "b" : "a", stock ? "Labrador" : "Beagle"));
        Assert.Equal(new[] { 200, 409 }, codes.Order());
        Assert.Equal((long)count, Sql("SELECT COUNT(*) FROM Pets"));
        Assert.Equal(60L-count, Sql("SELECT SUM(Remaining) FROM BreedSupply"));
        Assert.Equal(stock ? 900L : 300L, Sql("SELECT CAST(SUM(AvailableCash) + (SELECT SUM(RetailPrice) FROM Pets JOIN Breeds ON BreedId=Breeds.Id) AS INTEGER) FROM TraderCashPositions"));
    }

    [Fact]
    public void LifecycleVisibilityAndCanonicalSnapshot()
    {
        Setup();
        Pet("pet", years: 3, health: 80, desirability: 5);
        var snapshot = Call("a", "pets/pet/lifecycle").AsObject();
        Assert.InRange((double)snapshot["ageYears"]!, 3, 3.00001);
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
        Pet("boundary", years: 14 - 3 / 31557600d, health: 80, desirability: 5);
        const string path = "pets/boundary/lifecycle";
        Same(false, Call("a", path)["expired"]);
        await Task.Delay(3200);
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
        var health = (decimal)pet["health"]!;
        var desirability = (decimal)pet["desirability"]!;
        Assert.NotEqual((80m, 5m), (health, desirability));
        Assert.InRange(health, 76, 84);
        Assert.InRange(desirability, 4.75m, 5.25m);
        foreach (var (column, expected) in new[] { ("Health", health), ("Desirability", desirability) })
            Assert.Equal(expected, Convert.ToDecimal(Sql($"SELECT {column} FROM Pets WHERE Id='fresh'"), System.Globalization.CultureInfo.InvariantCulture));
        var value = retail * health * desirability / 1000 * (1 - (decimal)pet["ageYears"]! / 12);
        Assert.InRange(Math.Abs(value - (decimal)pet["intrinsicValue"]!), 0, 0.005m);
    }

    [Fact]
    public void ConfiguredTickScopesPrivateMetricsAndBoundsUpdates()
    {
        Start();
        Pet("fresh", "a", 0, 80, 5, "labrador");
        Pet("upper", "a", 0, 100, 10, "labrador");
        Pet("lower", "a", 0, 0, 1, "labrador");
        // A closed listing must not make the owner's metrics public.
        Sql("INSERT INTO Listings (ListingId,PetId,SellerId,AskingPrice,ListedAt,IsActive) VALUES ('closed','fresh','trader-a','20',0,0)");
        Sql("UPDATE Breeds SET RetailPrice='1000000' WHERE Id='labrador'");
        Start(3);
        var owner = Listen("a");
        var other = Listen("b");
        Selectors(owner, "traderPanel petLifecycle petAnalysis leaderboard");
        Selectors(other, "leaderboard");
        CheckTick(1000000);
        Assert.Equal(0L, Sql("SELECT COUNT(*) FROM Pets WHERE CAST(Health AS REAL) NOT BETWEEN 0 AND 100 OR CAST(Desirability AS REAL) NOT BETWEEN 1 AND 10"));
    }

    static void Selectors(StreamReader reader, string expected) =>
        Assert.Equal(expected.Split(' ').Order(), Frame(reader).Order());

    [Fact]
    public void PrivateAndPublicExpiryPrecedeDefaultMinuteTick()
    {
        Start();
        Pet("fresh", "a", 0, 80, 5, "labrador");
        Pet("private", "a", 12 - 9 / 31557600d, 80, 5, "labrador");
        Pet("public", "a", 12 - 15 / 31557600d, 80, 5, "labrador");
        Sql("INSERT INTO Listings (ListingId,PetId,SellerId,AskingPrice,ListedAt,IsActive) SELECT Id,Id,OwnerId,'20',0,Id='public' FROM Pets WHERE Id!='fresh'");
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        Start();
        var owner = Listen("a");
        var other = Listen("b");
        Same(false, Call("a", "/api/test/valuation/private")["expired"]);
        Selectors(owner, "traderPanel petLifecycle petAnalysis");
        Same(true, Call("a", "/api/test/valuation/private")["expired"]);
        Same(0, Call("a", "/api/test/valuation/private")["intrinsicValue"]);
        Assert.True(elapsed.Elapsed.TotalSeconds < 15);
        Selectors(owner, "traderPanel petLifecycle petAnalysis marketView");
        Selectors(other, "petLifecycle petAnalysis marketView");
        Same(true, Call("b", "/api/test/valuation/public")["expired"]);
        Same(0, Call("b", "/api/test/valuation/public")["intrinsicValue"]);
        Assert.True(elapsed.Elapsed.TotalSeconds < 18);
        Assert.Equal(1L, Sql("SELECT IsActive FROM Listings WHERE PetId='public'"));
        var fresh = Call("a", "/api/test/valuation/fresh");
        Same(80, fresh["health"]);
        Same(5, fresh["desirability"]);
        Assert.Equal(new[] { "marketView", "petAnalysis", "petLifecycle", "traderPanel" }, Frame(owner).Except(["leaderboard"]).Order());
        Assert.InRange(elapsed.Elapsed.TotalSeconds, 59, 67);
        CheckTick(100);
    }
}
