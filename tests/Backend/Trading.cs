public partial class Api
{
    static string Active(string id) => $"listings/{id}/active-bid";
    static string Offers(string id) => $"listings/{id}/bids";
    const string Batch = "bids/batch";
    static object Entry(string listingId, decimal amount) => new { listingId, amount };
    JsonArray Own(string who) => Call(who, "me/bids")["bids"]!.AsArray();
    StreamReader[] Subscribe()
    {
        var readers = new[] { "a", "b", "c" }.Select(Listen).ToArray();
        if (host == Host.RecordRefresh) Call("a", "/test/publishes"); // Discard setup calls.
        return readers;
    }

    // Exact publish calls since the last check, then the same events and nothing else on each stream.
    void Published(StreamReader[] readers, params (string a, string b, string c)[] calls)
    {
        static string[] Split(string selectors) =>
            selectors.Split(' ', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal).ToArray();
        var expected = calls.Select(call => new[] { Split(call.a), Split(call.b), Split(call.c) }).ToArray();
        Same(expected, Call("a", "/test/publishes"));
        foreach (var call in expected)
            for (int i = 0; i < readers.Length; i++)
                if (call[i].Length > 0) Assert.Equal(call[i], Frame(readers[i]).Order(StringComparer.Ordinal));
        Barrier(readers);
        Call("a", "/test/publishes"); // Discard the barrier.
    }

    static void Frames(StreamReader[] readers, string a, string b, string c, Task<string?>[]? firstLines = null)
    {
        var expected = new[] { a, b, c };
        for (int i = 0; i < expected.Length; i++)
            Assert.Equal(expected[i].Split(' ').Order(), Frame(readers[i], firstLine: firstLines?[i]).Order());
    }

    (string first, string second, string third) Listings(Host api = Host.RecordRefresh)
    {
        Setup(api);
        foreach (var id in new[] { "first", "second", "third" }) Pet(id, "a", 30, 100, 9, "bulldog");
        return (ListPet("first"), ListPet("second"), ListPet("third"));
    }

    const string SellerChange = "leaderboard notifications sellerActiveBid";
    const string BuyerChange = "leaderboard notifications ownBids traderPanel";

    [Fact]
    public void PriorityCashPrivacyAndNotices()
    {
        var (id, _, _) = Listings();
        var readers = Subscribe();
        Call("a", Active(id), 204);
        Call("b", Active(id), 404);
        Call("-", "me/bids", 401);
        Assert.Empty(Own("c"));
        Call("a", Offers(id), 403, new { amount = 55 });
        foreach (var raw in new[] { "{}", """{"amount":"55"}""", """{"amount":-1}""", """{"amount":1,"buyerId":"trader-a"}""" })
            Same("invalid_request", Call("b", Offers(id), 400, raw)["code"]);
        var bid = Bid(id, 55);
        Cash("b", 45, 55);
        Published(readers, (SellerChange, BuyerChange, "leaderboard"));
        Same("equal_to_active_bid", Call("c", Offers(id), 409, new { amount = 55 })["code"]);
        Assert.Empty(Own("c"));
        Assert.Empty(Notices("c"));
        Published(readers);
        var lower = Call("c", Offers(id), 201, new { amount = 52 });
        Same("rejected", lower["status"]);
        Same("below active bid", lower["reason"]);
        Published(readers, ("", "", "notifications ownBids"));
        Cash("c", 100, 0);
        Same(bid, Call("a", Active(id))["bidId"]);
        var replacement = Call("c", Offers(id), 201, new { amount = 60 });
        Same("active", replacement["status"]);
        var higher = replacement["bidId"]!.GetValue<string>();
        Published(readers, (SellerChange, BuyerChange, BuyerChange));
        Cash("b", 100, 0);
        Cash("c", 40, 60);
        Assert.Empty(Own("a"));
        Same(new { bidId = bid, listingId = id, petId = "first", amount = 55, status = "outbid" },
            Assert.Single(Own("b")));
        var own = Own("c");
        Assert.Equal(2, own.Count);
        Assert.Contains(own, row => JsonNode.DeepEquals(row, lower));
        Assert.Contains(own, row => JsonNode.DeepEquals(row, replacement));
        var active = Call("a", Active(id));
        Same(higher, active["bidId"]);
        Same("Trader C", active["buyerTraderName"]);
        Call("c", Active(id), 404);
        foreach (var (user, kind, price, counterparty) in new[] {
            ("a", "bidReceived", 60, "Trader C"), ("b", "bidOutbid", 55, "Trader C"), ("c", "bidHighest", 60, "Trader A") })
        {
            var notice = Notices(user).Last()!;
            Same(kind, notice["kind"]);
            Same(price, notice["price"]);
            Same(counterparty, notice["counterparty"]);
            Same("first", notice["pet"]!["petId"]);
        }
    }

    [Fact]
    public void CashBoundaryAndMultipleLocks()
    {
        var (first, second, third) = Listings();
        Bid(first, 35, "c");
        var readers = Subscribe();
        var error = Call("c", Offers(second), 422, new { amount = 66 });
        Same("insufficient_available_cash", error["code"]);
        Same("insufficient available cash", error["bid"]!["reason"]);
        Assert.Contains(Own("c"), row => JsonNode.DeepEquals(row, error["bid"]));
        Same("bidRejected", Notices("c").Last()!["kind"]);
        Published(readers, ("", "", "notifications ownBids"));
        Cash("c", 65, 35);
        Call("a", Active(second), 204);
        Bid(second, 65, "c");
        Cash("c", 0, 100);
        Published(readers, (SellerChange, "leaderboard", BuyerChange));
        Bid(third, 0, "c");
        Published(readers, ("notifications sellerActiveBid", "", "notifications ownBids"));
        Cash("c", 0, 100);
    }

    [Fact]
    public async Task ConcurrentBidsKeepOneActiveAndConsistentLocks()
    {
        var (id, _, _) = Listings(Host.Production);
        var codes = await Race(() => Call("b", Offers(id), 0, new { amount = 55 }),
            () => Call("c", Offers(id), 0, new { amount = 60 }));
        Assert.All(codes, status => Assert.Equal(201, status));
        Assert.True((string?)Assert.Single(Own("b"))!["status"] is "outbid" or "rejected");
        Same(60, Call("a", Active(id))["amount"]);
        Assert.Equal(1L, Sql("SELECT COUNT(*) FROM Bids WHERE Status='Active'"));
        Cash("b", 100, 0);
        Cash("c", 40, 60);
    }

    [Fact]
    public void BatchValidationAndAtomicApplication()
    {
        var (first, second, _) = Listings();
        Bid(second, 40);
        JsonNode Apply(int a, int b, int status) =>
            Call("c", "/test/batch", status, new[] { Entry(first, a), Entry(second, b) });
        var readers = Subscribe();
        var balances = Balances();
        foreach (var (a,b,status) in new[] { (50,39,409), (50,40,409), (60,41,422) })
        {
            var result = Apply(a,b,status);
            Assert.Equal(balances, Balances());
            if (status == 409) Same(1, result["bidIndex"]);
            else
            {
                Assert.True(result.AsObject().TryGetPropertyValue("bidIndex", out var bidIndex));
                Assert.Null(bidIndex);
            }
            Cash("b", 60, 40);
            Cash("c", 100, 0);
            Assert.Empty(Own("c"));
            Published(readers);
        }
        var ids = Apply(50,50,200);
        Same(new[] { first, second }.Select(id => (string)Call("a", Active(id))["bidId"]!), ids);
        Cash("b", 100, 0);
        Cash("c", 0, 100);
    }

    [Fact]
    public void ReleaseJoinsDelistingOrSettlementAndRollsBack()
    {
        var (first, second, _) = Listings(Host.TestEndpoints);
        var bid = Bid(first, 40);
        var path = $"/test/release/{first}/Rejected?close=true&commit=";
        Post("a", path + "true&expectedBidId=stale", 404);
        Post("a", path + "false");
        Cash("b", 60, 40);
        Same(bid, Call("a", Active(first))["bidId"]);
        Post("a", path + "true");
        Cash("b", 100, 0);
        Same(new { bidId = bid, listingId = first, petId = "first", amount = 40,
            status = "rejected", reason = "listing withdrawn" }, Assert.Single(Own("b")));
        Call("a", Active(first), 409);
        Call("c", Active(first), 404);
        Bid(second, 45);
        Post("a", $"/test/release/{second}/Settled?commit=true&close=true");
        Cash("b", 55, 0);
        Cash("a", 145, 0);
        Assert.Single(Own("b"));
    }

    [Fact]
    public void BatchReplacesAndCreatesInRequestOrder()
    {
        var (first, second, _) = Listings();
        var incumbent = Bid(second, 40);
        var readers = Subscribe();
        var result = Call("c", Batch, 201, new { bids = new[] { Entry(second, 60), Entry(first, 40) } });
        var created = result["bids"]!.AsArray();
        Assert.Equal(2, created.Count);
        Assert.NotEqual((string?)created[0]!["bidId"], (string?)created[1]!["bidId"]);
        var own = Own("c");
        Assert.Equal(2, own.Count);
        foreach (var (index, listingId, petId, amount) in new[] { (0, second, "second", 60), (1, first, "first", 40) })
        {
            var bidId = (string)Call("a", Active(listingId))["bidId"]!;
            Same(new { bidId, listingId, petId, amount, status = "active" }, created[index]);
            Assert.Contains(own, item => JsonNode.DeepEquals(item, created[index]));
        }
        Same(new { bidId = incumbent, listingId = second, petId = "second", amount = 40,
            status = "outbid" }, Assert.Single(Own("b")));
        Cash("b", 100, 0);
        Cash("c", 0, 100);
        Assert.Equal(new[] { "bidHighest", "bidOutbid" }, Notices("b").Select(x => (string)x!["kind"]!));
        Assert.Equal(new[] { "bidHighest", "bidHighest" }, Notices("c").Select(x => (string)x!["kind"]!));
        Published(readers, (SellerChange, BuyerChange, BuyerChange));
    }

    static void Refused(JsonNode error, string code, int? index = null)
    {
        Same(code, error["code"]);
        if (index.HasValue) Same(index.Value, error["bidIndex"]);
        Assert.NotEmpty((string)error["message"]!);
        Assert.Equal(index.HasValue ? 3 : 2, error.AsObject().Count);
    }

    void Barrier(StreamReader[] readers)
    {
        Post("a", "test/refresh-barrier", 204);
        foreach (var reader in readers) Selectors(reader, "marketView");
    }

    string[] Balances() => SnapshotRows("SELECT * FROM TraderCashPositions ORDER BY TraderId");

    void TradePrice(string petId, decimal expected)
    {
        Assert.Equal(1L, Sql("SELECT COUNT(*) FROM PetTradePrices"));
        Assert.Equal(petId, Sql("SELECT PetId FROM PetTradePrices"));
        var price = Assert.IsType<string>(Sql("SELECT Price FROM PetTradePrices"));
        Assert.Equal(expected, decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture));
    }

    string[] SnapshotRows(string query) => ReadRows(query, reader =>
    {
        var values = new object[reader.FieldCount];
        reader.GetValues(values);
        return JsonSerializer.Serialize(values);
    });

    T[] ReadRows<T>(string query, Func<Microsoft.Data.Sqlite.SqliteDataReader, T> read)
    {
        using var db = new Microsoft.Data.Sqlite.SqliteConnection(Database);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = query;
        using var reader = command.ExecuteReader();
        var rows = new List<T>();
        while (reader.Read()) rows.Add(read(reader));
        return rows.ToArray();
    }

    [Fact]
    public void RefusedBatchLeavesRowsLocksNoticesAndRefreshUnchanged()
    {
        var (first, second, third) = Listings();
        Bid(second, 40);
        Bid(third, 20, "c");
        var readers = Subscribe();
        const string bids = "SELECT * FROM Bids ORDER BY rowid";
        const string notices = "SELECT * FROM BidNotices ORDER BY rowid";
        var balances = Balances();
        var originalBids = SnapshotRows(bids);
        var originalNotices = SnapshotRows(notices);
        var entry = Entry(first, 40);
        foreach (var (list, user, status, code, index) in new[] {
            (new[] { entry, Entry("missing", 30) }, "c", 404, "listing_not_found", 1),
            (new[] { entry, Entry(second, 39) }, "c", 409, "below_active_bid", 1),
            (new[] { entry, Entry(second, 40) }, "c", 409, "equal_to_active_bid", 1),
            (new[] { entry, Entry(second, 41) }, "c", 422, "insufficient_available_cash", -1),
            (new[] { entry, Entry(first, 45) }, "c", 400, "invalid_batch", -1),
            (new[] { entry }, "c", 400, "invalid_batch", -1),
            (new[] { entry, Entry(second, 45) }, "a", 403, "own_pet", 0) })
        {
            Refused(Call(user, Batch, status, new { bids = list }), code, index < 0 ? null : index);
            Assert.Equal(balances, Balances());
            Assert.Equal(originalBids, SnapshotRows(bids));
            Assert.Equal(originalNotices, SnapshotRows(notices));
            Cash("b", 60, 40);
            Cash("c", 80, 20);
            Published(readers);
        }
    }

    [Fact]
    public void BatchRequestValidationAndAuthentication()
    {
        var (first, second, _) = Listings();
        var readers = Subscribe();
        var entry = Entry(first, 40);
        var balances = Balances();
        Refused(Call("-", Batch, 401, new { bids = new[] { entry, Entry(second, 45) } }), "trader_credentials_required");
        Assert.Equal(balances, Balances());
        foreach (var raw in new[] { "{", """{"bids":null}""", """{"bids":[],"bids":[]}""", """{"bids":[],"buyerId":"trader-a"}""" })
        {
            Refused(Call("c", Batch, 400, raw), "invalid_request");
            Assert.Equal(balances, Balances());
        }
        foreach (var bad in new object?[] { null, new { }, new { listingId = second, amount = "45" },
            Entry(second, -1), new { listingId = second, amount = (int?)null }, Entry(" ", 45),
            new { listingId = second, amount = 45, unknown = true } })
        {
            Refused(Call("c", Batch, 400, new { bids = new[] { entry, bad } }), "invalid_request", 1);
            Assert.Equal(balances, Balances());
        }
        Assert.Equal(0L, Sql("SELECT COUNT(*) FROM Bids"));
        Assert.Equal(0L, Sql("SELECT COUNT(*) FROM BidNotices"));
        Cash("c", 100, 0);
        Published(readers);
    }

    string DecisionListing()
    {
        Setup();
        Pet("bengal-one", "a", 30, breed: "bengal");
        return ListPet("bengal-one");
    }

    static object DecisionRow(string listingId, string bidId, decimal amount, string status) =>
        new { bidId, listingId, petId = "bengal-one", amount, status };

    JsonNode AddedNotice(string user, JsonArray before, string message)
    {
        var after = Notices(user);
        Assert.Equal(before.Count + 1, after.Count);
        for (int i = 0; i < before.Count; i++) Same(before[i]!, after[i]);
        var notice = after.Last()!;
        Same(new { petId = "bengal-one", breed = "Bengal" }, notice["pet"]);
        Same(message, notice["message"]);
        return notice;
    }

    void Decision(string listing, string bid, decimal amount, string status)
    {
        Assert.Equal(status, Sql("SELECT Status FROM Bids WHERE BidId=$p0", bid));
        Same(DecisionRow(listing, bid, amount, status.ToLowerInvariant()),
            Assert.Single(Own("c"), row => (string?)row!["bidId"] == bid));
        Assert.Equal("trader-a", Sql("SELECT OwnerId FROM Pets WHERE Id='bengal-one'"));
        Assert.Equal(1L, Sql("SELECT IsActive FROM Listings WHERE ListingId=$p0", listing));
        Call("a", Active(listing), 204);
    }

    const string SharedDecision = "marketView petAnalysis leaderboard";
    const string SharedSale = SharedDecision + " petLifecycle";

    [Fact]
    public void WithdrawExpiredPetReleasesExactLockAndNotifiesSeller()
    {
        var listing = DecisionListing();
        Pet("bengal-two", "a", 30, breed: "bengal");
        Bid(ListPet("bengal-two"), 7.25m, "c");
        var bid = Bid(listing, 12, "c");
        void ExpiredAndNeverTraded()
        {
            var pet = Call("a", "pets/bengal-one/lifecycle");
            Same(true, pet["expired"]);
            Same(0, pet["intrinsicValue"]);
            Assert.Equal(0L, Sql("SELECT COUNT(*) FROM Bids WHERE PetId='bengal-one' AND Status='Settled'"));
        }
        ExpiredAndNeverTraded();
        Cash("c", 80.75m, 19.25m);
        CheckPanel(Call("a", Panel), 100, 0, ("bengal-one", 12), ("bengal-two", 7.25m));
        var buyer = Notices("c");
        var seller = Notices("a");
        var readers = Subscribe();
        Same(DecisionRow(listing, bid, 12, "withdrawn"), Post("c", $"bids/{bid}/withdraw"));
        Frames(readers, SharedDecision + " sellerActiveBid traderPanel notifications", SharedDecision,
            SharedDecision + " ownBids traderPanel");
        Same("bid_inactive", Post("c", $"bids/{bid}/withdraw", 409)["code"]);
        Cash("c", 92.75m, 7.25m);
        Decision(listing, bid, 12, "Withdrawn");
        ExpiredAndNeverTraded();
        CheckPanel(Call("a", Panel), 100, 0, ("bengal-one", 0), ("bengal-two", 7.25m));
        var notice = AddedNotice("a", seller, "Trader C withdrew their $12 bid on your Bengal.");
        Same("bidWithdrawn", notice["kind"]);
        Same("Trader C", notice["counterparty"]);
        Same(12, notice["price"]);
        Same(buyer, Notices("c"));
        Assert.Empty(Notices("b"));
    }

    [Fact]
    public void RejectionAuthorizationStaleConflictAndBuyerNotice()
    {
        var listing = DecisionListing();
        var old = Bid(listing, 12);
        var bid = Bid(listing, 24.5m, "c");
        var seller = Notices("a");
        var other = Notices("b");
        var buyer = Notices("c");
        var readers = Subscribe();
        foreach (var (action, wrong, valid) in new[] { ("withdraw","a","b"), ("reject","c","a") })
        {
            Same("trader_credentials_required", Post("-", $"bids/{bid}/{action}", 401)["code"]);
            Same("bid_not_found", Post(wrong, $"bids/{bid}/{action}", 404)["code"]);
            Same("bid_not_found", Post("b", $"bids/missing/{action}", 404)["code"]);
            Same("bid_inactive", Post(valid, $"bids/{old}/{action}", 409)["code"]);
        }
        Cash("c", 75.5m, 24.5m);
        Post("a", $"bids/{bid}/reject", 204);
        Frames(readers, SharedDecision + " sellerActiveBid traderPanel", SharedDecision,
            SharedDecision + " ownBids traderPanel notifications");
        Same("bid_inactive", Post("a", $"bids/{bid}/reject", 409)["code"]);
        Cash("c", 100, 0);
        Decision(listing, bid, 24.5m, "Rejected");
        var notice = AddedNotice("c", buyer, "Trader A rejected your $24.5 bid on the Bengal.");
        Same("bidRejected", notice["kind"]);
        Same("Trader A", notice["counterparty"]);
        Same(24.5m, notice["price"]);
        Same(seller, Notices("a"));
        Same(other, Notices("b"));
    }

    [Fact]
    public async Task ConcurrentDecisionsSaveOneOutcomeAndNotice()
    {
        var listing = DecisionListing();
        var bid = Bid(listing, 12, "c");
        var codes = await Race(() => Post("c", $"bids/{bid}/withdraw", 0), () => Post("a", $"bids/{bid}/reject", 0));
        Assert.True(codes is [200,409] or [409,204]);
        Cash("c", 100, 0);
        Assert.Equal(1L, Sql("SELECT COUNT(*) FROM BidNotices WHERE Kind IN ('bidWithdrawn','bidRejected')"));
        Decision(listing, bid, 12, codes[0] == 200 ? "Withdrawn" : "Rejected");
    }

    [Fact]
    public async Task ExpiredPoodleSettlesOnceWithPrivateNoticesAndScopedRefresh()
    {
        Setup("current");
        Pet("expired", years: 30);
        var listing = ListPet("expired");
        var bid = Bid(listing, 50);
        Cash("a", 100, 0);
        Cash("b", 50, 50);
        Post("-", Accept(bid), 401);
        foreach (var user in new[] { "b", "c" })
            Same("bid_not_found", Post(user, Accept(bid), 404)["code"]);
        var readers = Subscribe();
        JsonNode Settle() => RaceRequest(Accept(bid));
        var results = await RaceResponses(Settle, Settle);
        Same(new { bidId = bid, listingId = listing, petId = "expired", sellerTraderId = "trader-a",
            buyerTraderId = "trader-b", price = 50, mostRecentSecondaryMarketTradePrice = 50 },
            Assert.Single(results, r => (int)r["status"]! == 200)["body"]);
        Same(new { code = "bid_inactive", message = "The bid is no longer active." },
            Assert.Single(results, r => (int)r["status"]! == 409)["body"]);
        Same("bid_inactive", Post("a", Accept(bid), 409)["code"]);
        Frames(readers, SharedSale + " sellerActiveBid traderPanel notifications",
            SharedSale + " ownBids traderPanel notifications", SharedSale);
        Assert.Equal(new[] { """["current","trader-a"]""", """["expired","trader-b"]""" },
            SnapshotRows("SELECT Id, OwnerId FROM Pets ORDER BY Id"));
        Assert.Equal(new[] { "[0]" }, SnapshotRows("SELECT IsActive FROM Listings"));
        Assert.Equal(new[] { """["Settled"]""" }, SnapshotRows("SELECT Status FROM Bids"));
        TradePrice("expired", 50);
        Cash("a", 150, 0);
        Cash("b", 50, 0);
        Cash("c", 100, 0);
        foreach (var user in new[] { "a", "b" })
        {
            var notice = Assert.Single(Notices(user), x => (string?)x!["kind"] == "bidAccepted")!;
            Same(new { petId = "expired", breed = "Poodle" }, notice["pet"]);
            Same(50, notice["price"]);
            Same(user == "a" ? "You accepted Trader B's $50 bid on your Poodle."
                : "Trader A accepted your $50 bid on the Poodle.", notice["message"]);
            Same(user == "a" ? "Trader B" : "Trader A", notice["counterparty"]);
        }
        Assert.Empty(Notices("c"));
        Same(new { bids = Array.Empty<object>() }, Call("b", "me/bids"));
        await Silent(1, readers);
    }

    [Fact]
    public void ResaleReplacesPriceAndStaleBidCannotSettle()
    {
        Setup("current");
        var listingId = ListPet("current");
        var old = Bid(listingId, 20);
        var bidId = Bid(listingId, 25, "c");
        var pending = Balances();
        Same("bid_inactive", Post("a", Accept(old), 409)["code"]);
        Assert.Equal(pending, Balances());
        Cash("a", 100, 0);
        Cash("b", 100, 0);
        Cash("c", 75, 25);
        Same(new { bidId, listingId, petId = "current", sellerTraderId = "trader-a", buyerTraderId = "trader-c",
            price = 25, mostRecentSecondaryMarketTradePrice = 25 }, Post("a", Accept(bidId)));
        TradePrice("current", 25);
        Cash("a", 125, 0);
        Cash("b", 100, 0);
        Cash("c", 75, 0);
        var balances = Balances();
        var free = Bid(ListPet("current", "c"), 0, "a");
        var readers = Subscribe();
        Post("c", Accept(free));
        Frames(readers, SharedSale + " ownBids traderPanel notifications", SharedSale,
            SharedSale + " sellerActiveBid traderPanel notifications");
        TradePrice("current", 0);
        Assert.Equal(balances, Balances());
        Assert.Equal("trader-a", Sql("SELECT OwnerId FROM Pets"));
    }

    [Fact]
    public async Task FailedNoticeWriteRollsBackSettlement()
    {
        Setup("current");
        var bid = Bid(ListPet("current"), 50);
        var readers = Subscribe();
        var balances = Balances();
        FailNotice("bidAccepted");
        Post("a", Accept(bid), 500);
        Assert.Equal(balances, Balances());
        Assert.Equal(new[] { "[1]" }, SnapshotRows("SELECT IsActive FROM Listings"));
        Assert.Equal(new[] { """["Active"]""" }, SnapshotRows("SELECT Status FROM Bids"));
        Assert.Equal("trader-a", Sql("SELECT OwnerId FROM Pets"));
        Assert.Equal(0L, Sql("SELECT COUNT(*) FROM PetTradePrices"));
        Assert.Equal(0L, Sql("SELECT COUNT(*) FROM BidNotices WHERE Kind='bidAccepted'"));
        Cash("a", 100, 0);
        Cash("b", 50, 50);
        var firstLines = await Silent(1, readers);
        Sql("DROP TRIGGER FailNotice");
        Post("a", Accept(bid));
        Frames(readers, SharedSale + " sellerActiveBid traderPanel notifications",
            SharedSale + " ownBids traderPanel notifications", SharedSale, firstLines);
        await Silent(1, readers);
    }
}
