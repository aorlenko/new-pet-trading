# Refresh registrations

The workspace session owner uses the shared `refreshSubscription`. Call
`setTrader(trader)` with the identity resolved by the session client. Call
`setTrader(null)` before signing out, switching accounts or disposing of the
session owner. After the identity request succeeds, pass the resolved identity
to start its stream. Use the same subscription for every capability on the page.

Register a capability query through the feature's own integration code. Pass the
selectors it depends on, a read callback that passes the supplied AbortSignal to
its same-origin HTTP request, and an update callback. Treat the idle result as a
request to clear the view's data and error. The subscription starts an initial
read for signed-in Traders, refetches matching queries on a refresh event, and
refetches every registered query whenever the connection opens. Unregister when
the view or selected query is removed.
