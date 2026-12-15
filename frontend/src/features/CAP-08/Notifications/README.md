# Notification feed

The workspace discovers CAP-08 at build time. To connect the live operation,
default-export a `ListMyNotifications` function from
`CAP-08/integration/notifications.ts`. Call `GET /api/v1/me/notifications` with
the current same-origin session and forward its abort signal. Return the
contract's `NotificationList` response. The workspace query reads on entry and
refetches on `notifications` signals and reconnect.

## Manual verification

1. Run `docker compose build frontend` and `docker compose up --build` from the
   repository root. Sign in to the workspace with a local exercise Trader.
2. With the binding absent, check that Notifications shows **Unavailable** and
   that the browser makes no request to `/api/v1/me/notifications`. Switch Trader
   and confirm the signed-out workspace hides the section before signing in again.
3. Check rendering against the CAP-08 contract examples. For seller acceptance,
   the received notice precedes “You accepted Trader B's $50 bid on your Poodle.”
   Both rows show Poodle, $50 and Trader B. For buyer delisting, the highest-bid
   notice precedes “Your $40 bid on the Poodle was rejected because Trader A
   withdrew the listing.” Both rows show Poodle, $40 and Trader A. The view
   renders every entry and uses the order and message supplied by the operation.
