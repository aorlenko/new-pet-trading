public partial class Api
{
    [Fact]
    public void CreateRefreshCloseAndRelist()
    {
        Setup(Host.TestEndpoints, "fresh");
        Pet("expired", years: 30);
        Pet("other", "b");
        var seller = Listen("a");
        var viewer = Listen("b");
        const string state = "/test/listing-state/expired";
        var before = Call("a", state)["pet"]!;
        Same(true, before["expired"]);
        Same(0, before["intrinsicValue"]);
        ExpectEmpty401("listings", new { petId = "expired", askingPrice = 55 });
        foreach (var raw in new[] { "", "{", "null", "[]", "{}", """{"petId":"expired","askingPrice":"55"}""",
            """{"petId":"expired","askingPrice":1e999}""", """{"petId":"","askingPrice":55}""",
            """{"petId":"expired","askingPrice":55,"sellerId":"trader-b"}""" })
            Same("invalid_listing_request", Call("a", "listings", 400, raw)["code"]);
        foreach (var (petId, askingPrice, status, code) in new[] {
            ("expired", 0, 400, "invalid_listing_request"), ("expired", -1, 400, "invalid_listing_request"),
            ("other", 55, 403, "pet_not_owned"), ("unknown", 55, 404, "pet_not_found") })
            Same(code, Call("a", "listings", status, new { petId, askingPrice })["code"]);
        var original = CreateListing("expired", "a", 55.25m);
        var first = original["listingId"]!.GetValue<string>();
        void CheckActive(JsonNode listing)
        {
            var active = listing.DeepClone();
            active["isActive"] = true;
            Same(new { activeListings = new[] { active }, pet = before }, Call("a", state));
        }
        Assert.Equal(new[] { "marketView", "petAnalysis", "traderPanel" }, Frame(seller));
        Assert.Equal(new[] { "marketView", "petAnalysis" }, Frame(viewer));
        CheckActive(original);
        Same("listing_already_active", Call("a", "listings", 409, new { petId = "expired", askingPrice = 1 })["code"]);
        Post("a", "/test/listing-refresh-barrier", 204);
        Selectors(seller, "leaderboard");
        Selectors(viewer, "leaderboard");
        ListPet("fresh");
        var path = "/test/listing/" + first;
        Same(true, Post("a", path + "/false"));
        CheckActive(original);
        Same(true, Post("a", path + "/true"));
        Assert.Empty(Call("a", state)["activeListings"]!.AsArray());
        var closed = original.DeepClone();
        closed["isActive"] = false;
        Same(closed, Call("a", path));
        var second = CreateListing("expired", "a", 65);
        Assert.NotEqual(first, second["listingId"]!.GetValue<string>());
        Assert.True(second["listedAt"]!.GetValue<DateTimeOffset>() >= original["listedAt"]!.GetValue<DateTimeOffset>());
        Same(false, Post("a", path + "/true"));
        CheckActive(second);
        Same(closed, Call("a", path));
        Same("expired", Call("a", "/test/listings/trader-a")[0]);
    }

    [Fact]
    public async Task ConcurrentListingsLeaveOneActiveRow()
    {
        Setup(Host.TestEndpoints, "race");
        Login("b", "a"); // A second session for the same seller.
        JsonNode Create(string session) => RaceRequest("listings", new { petId = "race", askingPrice = 1 }, session);
        var results = await RaceResponses(() => Create("a"), () => Create("b"));
        var winner = Assert.Single(results, r => (int)r["status"]! == 201);
        var loser = Assert.Single(results, r => (int)r["status"]! == 409);
        Same("listing_already_active", loser["body"]!["code"]);
        var row = winner["body"]!.DeepClone();
        Same("race", row["petId"]);
        Same("trader-a", row["sellerId"]);
        Same(1, row["askingPrice"]);
        row["isActive"] = true;
        Same(row, Assert.Single(Call("a", "/test/listing-state/race")["activeListings"]!.AsArray()));
        var error = Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() =>
            Sql("INSERT INTO Listings SELECT 'duplicate',PetId,SellerId,AskingPrice,ListedAt,1 FROM Listings"));
        Assert.Equal(19, error.SqliteErrorCode); // SQLITE_CONSTRAINT
    }

    static string Withdraw(string listing) => $"listings/{listing}/withdraw";
    static string Accept(string bid) => $"bids/{bid}/accept";

    [Fact]
    public void SellerWithdrawsAndRelistsPoodle()
    {
        Setup(Host.RecordRefresh);
        Pet("pet", years: 30, desirability: 9);
        var listingId = ListPet("pet");
        var bidId = Bid(listingId, 40);
        var readers = Subscribe();
        Call("c", "pets/pet/lifecycle");
        ExpectEmpty401(Withdraw(listingId), method: "POST");
        foreach (var who in new[] { "b", "c" })
            Same("listing_not_yours", Post(who, Withdraw(listingId), 403)["code"]);
        Same("listing_not_found", Post("a", Withdraw("missing"), 404)["code"]);
        Same("invalid_listing_id", Post("a", Withdraw("%20"), 400)["code"]);
        Same("listing_already_active", Call("a", "listings", 409, new { petId = "pet", askingPrice = 65 })["code"]);
        Published(readers);
        Cash("b", 60, 40);
        Same(new { listingId, petId = "pet", status = "withdrawn" }, Post("a", Withdraw(listingId)));
        Published(readers, ("leaderboard marketView petAnalysis sellerActiveBid traderPanel",
            "leaderboard marketView notifications ownBids petAnalysis petLifecycle traderPanel",
            "leaderboard marketView petAnalysis petLifecycle"));
        Cash("b", 100, 0);
        Cash("a", 100, 0);
        Assert.Equal(0L, Sql("SELECT IsActive FROM Listings WHERE ListingId=$p0", listingId));
        Assert.Equal("trader-a", Sql("SELECT OwnerId FROM Pets WHERE Id='pet'"));
        Call("a", "pets/pet/lifecycle");
        Call("c", "pets/pet/lifecycle", 404);
        Same(new[] { new { bidId, listingId, petId = "pet", amount = 40, status = "rejected", reason = "listing withdrawn" } },
            Call("b", "me/bids")["bids"]);
        const string message = "Your $40 bid on the Poodle was rejected because Trader A withdrew the listing.";
        void OneRejection() => Assert.Equal(new[] { JsonSerializer.Serialize(new[] { "trader-b", message }) },
            SnapshotRows("SELECT RecipientId, Message FROM BidNotices WHERE Kind='bidRejected'"));
        OneRejection();
        Assert.Contains(Notices("b"), x => (string?)x!["message"] == message);
        var relisted = ListPet("pet", askingPrice: 65);
        var staleReaders = Subscribe();
        Assert.NotEqual(listingId, relisted);
        Same("listing_not_active", Post("a", Withdraw(listingId), 409)["code"]);
        Published(staleReaders);
        Cash("b", 100, 0);
        Assert.Equal(relisted, Sql("SELECT ListingId FROM Listings WHERE IsActive=1"));
        Assert.Equal(0L, Sql("SELECT COUNT(*) FROM Bids WHERE ListingId=$p0", relisted));
        OneRejection();
    }

    [Fact]
    public void WithdrawalWithoutBidsOnlyClosesListing()
    {
        Setup(Host.RecordRefresh);
        Pet("pet", years: 30, desirability: 9);
        var listing = ListPet("pet");
        var readers = Subscribe();
        Post("a", Withdraw(listing));
        Published(readers, ("marketView petAnalysis sellerActiveBid traderPanel",
            "marketView petAnalysis petLifecycle", "marketView petAnalysis petLifecycle"));
        Cash("a", 100, 0);
        Cash("b", 100, 0);
        Assert.Equal(0L, Sql("SELECT COUNT(*) FROM BidNotices"));
        Assert.Equal(0L, Sql("SELECT COUNT(*) FROM Bids"));
    }

    void FailNotice(string kind) => Sql($"CREATE TRIGGER FailNotice BEFORE INSERT ON BidNotices WHEN NEW.Kind='{kind}' BEGIN SELECT RAISE(ABORT,'test failure'); END");

    [Fact]
    public void NoticeFailureRollsBackWithdrawalAndRetryReleasesOnlyOneBid()
    {
        Setup(Host.RecordRefresh);
        foreach (var pet in new[] { "pet", "other" }) Pet(pet, years: 30, desirability: 9);
        var listing = ListPet("pet");
        var first = Bid(listing, 40);
        var second = Bid(ListPet("other", askingPrice: 30), 15);
        FailNotice("bidRejected");
        var readers = Subscribe();
        Post("a", Withdraw(listing), 500);
        Published(readers);
        Assert.Equal(1L, Sql("SELECT IsActive FROM Listings WHERE ListingId=$p0", listing));
        Assert.Equal("Active", Sql("SELECT Status FROM Bids WHERE BidId=$p0", first));
        Assert.Equal(DBNull.Value, Sql("SELECT Reason FROM Bids WHERE BidId=$p0", first));
        Cash("b", 45, 55);
        Assert.Equal(0L, Sql("SELECT COUNT(*) FROM BidNotices WHERE Kind='bidRejected'"));
        Sql("DROP TRIGGER FailNotice");
        Post("a", Withdraw(listing));
        Cash("b", 85, 15);
        Assert.Equal("Active", Sql("SELECT Status FROM Bids WHERE BidId=$p0", second));
    }

    [Fact]
    public async Task ConcurrentWithdrawalsWithZeroBidHaveOneEffect()
    {
        Setup(Host.RecordRefresh);
        Pet("old", years: 30);
        var listing = ListPet("old");
        Bid(listing, 0);
        var readers = Subscribe();
        JsonNode Close() => Post("a", Withdraw(listing), 0);
        Assert.Equal(new[] { 200, 409 }, (await Race(Close, Close)).Order());
        Cash("b", 100, 0);
        Assert.Equal(1L, Sql("SELECT COUNT(*) FROM BidNotices WHERE Kind='bidRejected'"));
        CheckWithdrawalRefresh(readers);
    }

    void CheckWithdrawalRefresh(StreamReader[] readers) =>
        Published(readers, ("marketView petAnalysis sellerActiveBid traderPanel",
            "marketView notifications ownBids petAnalysis petLifecycle traderPanel",
            "marketView petAnalysis petLifecycle"));

    [Fact]
    public void WithdrawalUsesLatestSettledPriceForLeaderboard()
    {
        Setup(Host.RecordRefresh, "pet");
        Post("a", Accept(Bid(ListPet("pet"), 30, "c")));
        Post("c", Accept(Bid(ListPet("pet", "c"), 40, "a")));
        var listing = ListPet("pet");
        Bid(listing, 40);
        var readers = Subscribe();
        Post("a", Withdraw(listing));
        CheckWithdrawalRefresh(readers);
    }

    [Fact]
    public void WithdrawalUsesLatestSettledBidWithoutAPriceRow()
    {
        Setup(Host.RecordRefresh);
        Pet("pet", years: 30);
        Sql("""
            INSERT INTO Listings (ListingId,PetId,SellerId,AskingPrice,ListedAt,IsActive)
            VALUES ('earlier','pet','trader-a','30',1,0), ('latest','pet','trader-c','40',2,0)
            """);
        Sql("""
            INSERT INTO Bids (BidId,ListingId,PetId,BuyerId,Amount,Status)
            VALUES ('earlier-bid','earlier','pet','trader-c','30','Settled'), ('latest-bid','latest','pet','trader-a','40','Settled')
            """);
        var listing = ListPet("pet");
        Bid(listing, 40);
        Assert.Equal(0L, Sql("SELECT COUNT(*) FROM PetTradePrices"));
        var readers = Subscribe();
        Post("a", Withdraw(listing));
        CheckWithdrawalRefresh(readers);
    }

    [Fact]
    public void MarketRequiresAuthentication()
    {
        Start();
        ExpectEmpty401("market/listings");
        ExpectEmpty401("listings/unknown/analysis");
    }

    [Fact]
    public void MarketOrderHistoryAnalysisAndClosure()
    {
        Start(seedCash: true);
        const string market = "market/listings";
        JsonNode Analyze(string id, int status = 200)
        {
            var result = Call("c", $"listings/{id}/analysis", status);
            if (status == 404) Same(new { code = "listingNotFound" }, result);
            return result;
        }
        Same(new { listings = Array.Empty<object>() }, Call("c", market));
        var pet = (string)Call("a", Purchase, 200, Order(("Poodle", 1)))["pets"]![0]!["petId"]!;
        Sql("UPDATE Pets SET CreatedAt=$p0", DateTimeOffset.UtcNow.AddDays(-730.5));
        Pet("other", desirability: 9);
        Pet("old", "a", 11, 70, 6, "bulldog");
        Sql("UPDATE BreedSupply SET Remaining=0 WHERE BreedId='bulldog'");
        Sql("INSERT INTO PetTradePrices (PetId,Price) VALUES ('other','60')");
        var first = ListPet("old");
        Post("a", Accept(Bid(first, 40)));
        Analyze(first, 404);
        var second = ListPet("old", "b", 55);
        Post("b", Accept(Bid(second, 45.25m, "a")));
        Analyze(second, 404);
        var dogListing = CreateListing("old", "a", 50);
        var bulldog = dogListing["listingId"]!.GetValue<string>();
        var poodleListing = CreateListing(pet, "a", 75.5m);
        var poodle = poodleListing["listingId"]!.GetValue<string>();
        Bid(poodle, 70);
        var dogRow = new { listing = dogListing, breedId = "bulldog", breedName = "Bulldog",
            mostRecentTradePrice = 45.25m, newSupplyCount = 0 };
        void CheckOrder(JsonNode listing) => Same(new { listings = new object[] {
            new { listing, breedId = "poodle", breedName = "Poodle", mostRecentTradePrice = (decimal?)null, newSupplyCount = 2 },
            dogRow } }, Call("c", market));
        CheckOrder(poodleListing);
        foreach (var (listing, breedName, maintenanceCost, age, petId, lifespanYears, health, desirability, intrinsicValue, expired) in new[] {
            (poodle, "Poodle", 6, 2, pet, 14, 100, 9, 84.86m, false),
            (bulldog, "Bulldog", 7, 11, "old", 10, 70, 6, 0m, true) })
        {
            var analysis = Analyze(listing);
            var metrics = analysis["pet"]!.AsObject();
            Assert.InRange((double)metrics["ageYears"]!, age, age + 0.0001);
            metrics.Remove("ageYears");
            Same(new { breedName, maintenanceCost, pet = new { petId, breedId = breedName.ToLowerInvariant(),
                lifespanYears, health, desirability, intrinsicValue, expired } }, analysis);
        }
        Same(new { code = "invalidListingId" }, Analyze("%20", 400));
        Analyze("unknown", 404);
        Analyze(poodle.ToUpperInvariant(), 404);
        Post("a", Withdraw(poodle));
        Analyze(poodle, 404);
        Same(new { listings = new[] { dogRow } }, Call("c", market));
        var newListing = CreateListing(pet, "a", 80);
        CheckOrder(newListing);
        var relisted = newListing["listingId"]!.GetValue<string>();
        Assert.NotEqual(poodle, relisted);
        Analyze(poodle, 404);
        Analyze(relisted);
    }

    static void CheckPanel(JsonNode panel, decimal available, decimal locked, params (string id, decimal value)[] pets)
    {
        Assert.Equal(4, panel.AsObject().Count);
        Same(available, panel["availableCash"]);
        Same(locked, panel["lockedCash"]);
        Same(available + locked + pets.Sum(p => p.value), panel["totalPortfolioValue"]);
        var rows = panel["inventory"]!.AsArray().ToDictionary(x => (string)x!["lifecycle"]!["petId"]!);
        Assert.Equal(pets.Length, rows.Count);
        foreach (var (id, value) in pets) Same(value, rows[id]!["marketValue"]);
    }

    [Fact]
    public void ScopedPanelAndMarketValuePrecedence()
    {
        Setup("live");
        Pet("retail", years: 30);
        Pet("traded", "b", 30);
        Pet("private", "b", 30);
        Same(new { code = "authenticationRequired" }, Call("-", Panel, 401));
        Post("b", Accept(Bid(ListPet("traded", "b"), 25, "a")));
        var listingId = ListPet("retail", "a", 60);
        var bid = Bid(listingId, 12);
        var panel = Call("a", Panel + "?traderId=trader-b");
        var rows = panel["inventory"]!.AsArray().ToDictionary(x => (string)x!["lifecycle"]!["petId"]!);
        var intrinsic = (decimal)rows["live"]!["lifecycle"]!["intrinsicValue"]!;
        Assert.True(intrinsic > 0);
        foreach (var petId in new[] { "live", "retail" })
        {
            var lifecycle = rows[petId]!["lifecycle"]!;
            var ageYears = lifecycle["ageYears"]!.GetValue<decimal>();
            var expired = petId == "retail";
            var years = expired ? 30 : 0;
            Assert.InRange(ageYears, years, years + 0.0001m);
            Same(new { petId, breedId = "poodle", ageYears, lifespanYears = 14, health = 100,
                desirability = 8, intrinsicValue = expired ? 0 : intrinsic, expired }, lifecycle);
        }
        Same(new { listingId, askingPrice = 60 }, rows["retail"]!["activeListing"]);
        Assert.False(rows["live"]!.AsObject().ContainsKey("activeListing"));
        Assert.False(rows["traded"]!.AsObject().ContainsKey("activeListing"));
        CheckPanel(panel, 75, 0, ("retail", 12), ("live", intrinsic), ("traded", 25));
        CheckPanel(Call("b", Panel), 113, 12, ("private", 0));
        Post("b", $"bids/{bid}/withdraw");
        CheckPanel(Call("a", Panel), 75, 0, ("retail", 0), ("live", intrinsic), ("traded", 25));
        CheckPanel(Call("b", Panel), 125, 0, ("private", 0));
        var free = Bid(ListPet("traded"), 0);
        CheckPanel(Call("a", Panel), 75, 0, ("retail", 0), ("live", intrinsic), ("traded", 0));
        Post("a", Accept(free));
        CheckPanel(Call("b", Panel), 125, 0, ("private", 0), ("traded", 0));
    }

    [Fact]
    public void NoInventoryCapAndEmptyPanel()
    {
        Setup();
        Sql("""
            WITH RECURSIVE ids(n) AS (SELECT 0 UNION ALL SELECT n+1 FROM ids WHERE n<1024)
            INSERT INTO Pets (Id,BreedId,OwnerId,CreatedAt,Health,Desirability)
            SELECT 'pet-'||n,'poodle','trader-a','2000-01-01 00:00:00+00:00','100','8' FROM ids
            """);
        CheckPanel(Call("a", Panel), 100, 0, Enumerable.Range(0,1025).Select(i => ($"pet-{i}", 0m)).ToArray());
        CheckPanel(Call("b", Panel), 100, 0);
    }

    [Fact]
    public async Task ReadsDuringSaleMatchACompleteSnapshot()
    {
        Setup();
        Pet("sale", years: 30);
        var listingId = ListPet("sale");
        var bid = Bid(listingId, 12);
        void BeforeSale(JsonNode panel)
        {
            CheckPanel(panel, 100, 0, ("sale", 12));
            Same(new { listingId, askingPrice = 50 }, panel["inventory"]![0]!["activeListing"]);
        }
        BeforeSale(Call("a", Panel));
        var sale = Task.Run(() => Post("a", Accept(bid)));
        for (int i = 0; i < 12; i++)
        {
            var panel = Call("a", Panel);
            if (panel["inventory"]!.AsArray().Count > 0) BeforeSale(panel);
            else CheckPanel(panel, 112, 0);
        }
        await sale;
        CheckPanel(Call("a", Panel), 112, 0);
    }

    [Fact]
    public void LeaderboardRequiresValidSession()
    {
        Start();
        ExpectEmpty401("leaderboard");
        clients["-"].DefaultRequestHeaders.Add("Cookie", "trading-pets-session=invalid");
        ExpectEmpty401("leaderboard");
    }

    [Fact]
    public void LeaderboardSharesOnlyNamesAndTotalsAcrossTrades()
    {
        Start(seedCash: true);
        Pet("sale", years: 30);
        void Totals(decimal seller)
        {
            var expected = new[] { seller, 500m, 450m };
            foreach (var user in new[] { "a", "b", "c" })
            {
                Same(expected[user[0] - 'a'], Call(user, Panel)["totalPortfolioValue"]);
                var result = Call(user, "leaderboard", inspect: ExactNoStore);
                Assert.Single(result.AsObject());
                var rows = result["entries"]!.AsArray().OrderBy(x => (string?)x!["traderName"]).ToArray();
                Assert.Equal(3, rows.Length);
                for (int i = 0; i < 3; i++)
                    Same(new { traderName = "Trader " + (char)('A'+i), totalPortfolioValue = expected[i] }, rows[i]);
            }
        }
        Totals(470);
        var bid = Bid(ListPet("sale"), 12.5m);
        Totals(482.5m);
        Post("a", Accept(bid));
        Totals(482.5m);
    }
}
