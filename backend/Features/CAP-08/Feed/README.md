# Private bid notices

Resolve `BidNoticeWriter` in the same scope as the trading mutation. Start the
transaction, update the trade, and call `Append` for each outcome. Pass the
affected bid's price and bidder. For an outbid notice, use the displaced bid's
details and pass the new highest bidder as `OutbidBy`. The writer stages rows in
`TradingPetsDbContext` and returns their recipient IDs.

Collect the IDs across outcomes. Save and commit with the trade, then publish
`RefreshSignal.ForTraders(RefreshResource.Notifications, recipientIds)` once
with the mutation's other refresh signals. On rollback, dispose the scope and
discard the IDs. The feed reads the authenticated Trader's notices by event
time, with insertion order breaking timestamp ties.

From the repository root, run
`dotnet test tests/Backend --filter FullyQualifiedName~PrivateFeed`. The scenario starts a
disposable backend and SQLite database. Its test producer exercises all bid
outcomes, transaction rollback, and recipient-scoped refresh. The producer
exists only in the disposable test copy.
