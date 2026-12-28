public partial class Api
{
    [Fact]
    public void IdentityLoginWithOnlyUsernameAndPassword()
    {
        Start();
        foreach (var user in new[] { "a", "b", "c" })
        {
            ExpectEmpty401(Session);
            var username = "trader-" + user;
            var trader = Call("-", Session, 200, new { username, password = "pet-" + user }, inspect: CheckSessionCookie);
            Same(new { traderId = username, displayName = "Trader " + user.ToUpperInvariant() }, trader);
            Same(trader, Call("-", Session, inspect: ExactNoStore));
            Call("-", Session, 204, method: "DELETE");
        }
    }

    [Fact]
    public void IdentityPersistsAcrossRequestsAndSignIns()
    {
        Start();
        foreach (var user in new[] { "a", "b", "c" })
        {
            var other = user == "a" ? "trader-b" : "trader-a";
            clients[user].DefaultRequestHeaders.Add("X-Trader-Id", other);
            clients[user].DefaultRequestHeaders.Accept.ParseAdd("text/event-stream");
            var current = Call(user, Session + "?traderId=" + other, inspect: r => Assert.True(r.Headers.CacheControl!.NoStore));
            clients[user].DefaultRequestHeaders.Accept.Clear();
            Same(new { traderId = "trader-" + user, displayName = "Trader " + user.ToUpperInvariant() }, current);
            Call(user, Session, 204, method: "DELETE");
            ExpectEmpty401(Session, user: user);
            Login(user, user);
            Same(current, Call(user, Session));
        }
    }

    [Fact]
    public void UntrustedCredentialsAndIdsDoNotEstablishIdentity()
    {
        Start();
        foreach (var body in new object[] {
            new { username = "trader-a", password = "pet-b" },
            new { username = "trader-unknown", password = "pet-a" }, new { traderId = "trader-a" } })
            ExpectEmpty401(Session, body, inspect: r => Assert.False(r.Headers.Contains("Set-Cookie")));
        clients["-"].DefaultRequestHeaders.Add("X-Trader-Id", "trader-a");
        clients["-"].DefaultRequestHeaders.Add("Cookie", "trading-pets-session=invalid");
        ExpectEmpty401(Session + "?traderId=trader-a", inspect: r => Assert.Null(r.Headers.Location));
        ExpectEmpty401(Feed);
        ExpectEmpty401("leaderboard");
        foreach (var route in new[] { "refresh", Panel, "market/listings", "me/bids" })
            Call("-", route, 401);
    }

    [Fact]
    public void SwitchingAccountsOnlyReplacesOneSession()
    {
        Start();
        var unchanged = Login("b", "a");
        var switched = Login("a", "c");
        Same(switched, Call("a", Session));
        Same(unchanged, Call("b", Session));
    }

    [Fact]
    public void RefreshRequiresASession()
    {
        Start();
        Call("-", "refresh", 401);
        clients["-"].DefaultRequestHeaders.Add("X-Trader-Id", "trader-a");
        Call("-", "refresh?traderId=trader-a", 401);
    }

    [Fact]
    public void RefreshDeduplicatesAndScopesSelectors()
    {
        Start(Host.TestEndpoints);
        clients["a"].DefaultRequestHeaders.Add("X-Trader-Id", "trader-b");
        clients["b"].DefaultRequestHeaders.Add("X-Trader-Id", "trader-a");
        var first = Listen("a", "refresh?traderId=trader-b");
        var second = Listen("b", "refresh?traderId=trader-a");
        Post("a", "test/refresh", 204);
        Assert.Equal(new[] { "traderPanel", "leaderboard", "petLifecycle" }, Frame(first));
        Assert.Equal(new[] { "leaderboard" }, Frame(second));
    }

    JsonArray Notices(string who, string query = "")
    {
        var feed = Call(who, Feed + query, inspect: ExactNoStore);
        Assert.Equal("notifications", Assert.Single(feed.AsObject()).Key);
        return feed["notifications"]!.AsArray();
    }

    [Fact]
    public void PrivateFeedCommitRollbackAndRefresh()
    {
        Start(Host.TestEndpoints);
        var users = new[] { "a", "b", "c" };
        var readers = users.Select(Listen).ToArray();
        foreach (var user in users) Assert.Empty(Notices(user));
        foreach (var commit in new[] { "false", "true" })
        {
            Same(new[] { "trader-a", "trader-b" }, Post("a", "test/notices/" + commit));
            if (commit == "true")
                foreach (var reader in readers.Take(2)) Assert.Equal("notifications", Assert.Single(Frame(reader)));
            Post("a", "test/refresh-barrier", 204);
            foreach (var reader in readers) Assert.Equal("marketView", Assert.Single(Frame(reader)));
            if (commit == "false") foreach (var user in users) Assert.Empty(Notices(user));
        }
        var seller = Notices("a");
        var buyer = Notices("b");
        Assert.Equal(3, seller.Count);
        Assert.Equal(5, buyer.Count);
        var ids = new HashSet<string>();
        void Notice(JsonNode row, string kind, decimal price, string counterparty, string message)
        {
            var notificationId = (string)row["notificationId"]!;
            Assert.NotEmpty(notificationId);
            Assert.True(ids.Add(notificationId));
            Same(new { notificationId, kind, price, pet = new { petId = "poodle-1", breed = "Poodle" }, counterparty, message }, row);
        }
        Notice(seller[0]!, "bidReceived", 50m, "Trader B", "Trader B bid $50 on your Poodle.");
        Notice(seller[1]!, "bidAccepted", 50m, "Trader B", "You accepted Trader B's $50 bid on your Poodle.");
        Notice(seller[2]!, "bidWithdrawn", 49m, "Trader B", "Trader B withdrew their $49 bid on your Poodle.");
        Notice(buyer[0]!, "bidHighest", 50m, "Trader A", "Your $50 bid on Trader A's Poodle is currently highest.");
        Notice(buyer[1]!, "bidAccepted", 50m, "Trader A", "Trader A accepted your $50 bid on the Poodle.");
        Notice(buyer[2]!, "bidRejected", 40m, "Trader A", "Your $40 bid on the Poodle was rejected because Trader A withdrew the listing.");
        Notice(buyer[3]!, "bidOutbid", 40.25m, "Trader C", "Your $40.25 bid on the Poodle was outbid by Trader C.");
        Notice(buyer[4]!, "bidRejected", 42m, "Trader A", "Trader A rejected your $42 bid on the Poodle.");
        clients["a"].DefaultRequestHeaders.Add("X-Trader-Id", "trader-b");
        Same(seller, Notices("a", "?traderId=trader-b"));
        Assert.Empty(Notices("c", "?traderId=trader-a"));
    }

    static readonly (string, string, string, int, int, int, int)[] ExpectedBreeds = {
        ("labrador", "Dog", "Labrador", 12, 8, 5, 100),
        ("beagle", "Dog", "Beagle", 13, 7, 4, 90),
        ("poodle", "Dog", "Poodle", 14, 9, 6, 110),
        ("bulldog", "Dog", "Bulldog", 10, 6, 7, 80),
        ("pit-bull", "Dog", "Pit Bull", 11, 5, 5, 70),
        ("siamese", "Cat", "Siamese", 15, 9, 4, 90),
        ("persian", "Cat", "Persian", 14, 8, 6, 85),
        ("maine-coon", "Cat", "Maine Coon", 16, 7, 5, 80),
        ("bengal", "Cat", "Bengal", 12, 6, 5, 75),
        ("sphynx", "Cat", "Sphynx", 13, 5, 7, 70),
        ("parakeet", "Bird", "Parakeet", 8, 7, 3, 25),
        ("canary", "Bird", "Canary", 10, 6, 2, 20),
        ("cockatiel", "Bird", "Cockatiel", 12, 8, 3, 30),
        ("macaw", "Bird", "Macaw", 50, 9, 8, 120),
        ("lovebird", "Bird", "Lovebird", 15, 5, 3, 15),
        ("goldfish", "Fish", "Goldfish", 10, 5, 2, 5),
        ("betta", "Fish", "Betta", 5, 6, 1, 6),
        ("guppy", "Fish", "Guppy", 3, 4, 1, 4),
        ("angelfish", "Fish", "Angelfish", 8, 7, 2, 8),
        ("clownfish", "Fish", "Clownfish", 6, 8, 3, 10),
    };

    void StoredReferenceData(int stock)
    {
        var breeds = ReadRows("""
            SELECT Id, Type, Name, LifespanYears, InitialDesirability, MaintenanceCost, RetailPrice,
                   InitialHealth, InitialAgeYears FROM Breeds ORDER BY Id
            """, row => (row.GetString(0), row.GetString(1), row.GetString(2), row.GetInt32(3), row.GetInt32(4),
                ParseDecimal(row[5]), ParseDecimal(row[6]), row.GetInt32(7), row.GetInt32(8)));
        var supply = ReadRows("SELECT BreedId, Remaining FROM BreedSupply ORDER BY BreedId",
            row => (row.GetString(0), row.GetInt32(1)));
        var expected = ExpectedBreeds.OrderBy(b => b.Item1, StringComparer.Ordinal);
        Assert.Equal(expected.Select(b => (b.Item1, b.Item2, b.Item3, b.Item4, b.Item5, (decimal)b.Item6,
            (decimal)b.Item7, 100, 0)), breeds);
        Assert.Equal(expected.Select(b => (b.Item1, b.Item1 == "labrador" ? stock : 3)), supply);
    }

    void ReferenceData(int stock)
    {
        StoredReferenceData(stock);
        var expected = ExpectedBreeds;
        var breeds = Call("a", "pet-dictionary")["breeds"]!.AsArray().ToDictionary(x => (string)x!["breedId"]!);
        var supplies = Call("a", "new-supply")["supplies"]!.AsArray().ToDictionary(x => (string)x!["breedId"]!);
        Assert.Equal(expected.Length, breeds.Count);
        Assert.Equal(expected.Length, supplies.Count);
        foreach (var (breedId, type, breed, lifespanYears, startingDesirability, maintenanceCost, fixedRetailPrice) in expected)
        {
            Same(new { breedId, type, breed, lifespanYears, startingDesirability, maintenanceCost,
                startingHealthPercent = 100, startingAgeYears = 0, fixedRetailPrice }, breeds[breedId]);
            Same(new { breedId, breed, newSupplyCount = breedId == "labrador" ? stock : 3 }, supplies[breedId]);
        }
    }

    [Fact]
    public void DictionaryAndSupplyRequireAuthenticationAndAreReadOnly()
    {
        Start();
        foreach (var path in new[] { "pet-dictionary", "new-supply" })
        {
            ExpectEmpty401(path);
            Call("a", path, 405, new { }, "PUT");
        }
        ReferenceData(3);
    }

    [Fact]
    public void SeedAllBreedsAndKeepDepletedSupplyAcrossRestarts()
    {
        Start();
        StoredReferenceData(3);
        foreach (var user in new[] { "a", "b", "c" }) Cash(user, 0, 0); // No starting cash is configured.
        Sql("UPDATE BreedSupply SET Remaining=0 WHERE BreedId='labrador'");
        Start();
        ReferenceData(0);
    }

    [Fact]
    public void SupplyReadsCommittedStockIncludingZeroAcrossRestarts()
    {
        Start();
        ReferenceData(3);
        Sql("UPDATE BreedSupply SET Remaining=0 WHERE BreedId='labrador'");
        ReferenceData(0);
        Start();
        ReferenceData(0);
    }
}
