# Trader workspace

The root route discovers CAP-01 through the foundation feature registry. The three
account controls switch the active session in this browser context. Sign in with
the exercise account from the identity README. Switching closes the current
refresh stream, clears its queries and unmounts the authenticated views before
signing out. The next sign-in opens a new stream and mounts fresh views.

## Contributing a view or row action

Default-export a `TraderFeature` from your capability's `index.ts`. Put
`views` and `rowActions` under `traderWorkspace`. Each entry supplies a
unique `id`, a canonical `resource` and a React `Component`. CAP-01
discovers these feature entries at build time.

- Use `newSupply` for the breed dictionary and buying, `marketView` for
  market listings, `traderPanel` for cash and inventory, `ownBids` for the
  buyer's bids and `sellerActiveBid` for the seller's active-bid controls.
- Use `petAnalysis`, `petLifecycle`, `notifications` and `leaderboard` for
  their corresponding views. Keep the server's newest-first order for
  `marketView` and chronological order for `notifications`. Show only names
  and aggregate totals in `leaderboard`. Component values belong in
  `traderPanel` for its authenticated Trader.
- Render `WorkspaceRowActions` from `Workspace/contributions` where a view
  accepts actions. An inventory row passes
  `row={{ resource: "traderPanel", petId, listingId }}`. Only actions for
  that resource receive the row. The owning view supplies eligible rows and
  each action applies its own business rules.

Discover bindings in the owning feature entry with
`import.meta.glob("./integration/*.ts", { eager: true, import: "default" })`,
typed to the binding shape the view or action expects. Pass those bindings to
the owning component. An action-only capability can discover action modules in
the same way and register their components. CAP-01 also accepts a default
`TraderWorkspaceRegistration` from its own integration directory.

Use the hooks in `Workspace/session` inside the mounted workspace:

- `useWorkspaceQuery(binding, input)` starts a read for the authenticated
  Trader and refetches on the binding's `resource`, any additional canonical
  selectors in `refresh`, and reconnect. Keep bindings and compound inputs
  stable between renders. Forward the supplied abort signal to the request.
  An absent binding yields `unavailable`. Keep private query data in the
  mounted view and use the authenticated session for each request.
- `useWorkspaceCommand(binding)` invokes the command for its resource.
  Forward the supplied abort signal and handle `unavailable`, `error` and
  `ready` results. Ignore `cancelled` results. After a successful write,
  server refresh signals update the eligible views.

## Manual verification

Build and start from the repository root with `docker compose build frontend`
and `docker compose up --build`. Open the workspace and confirm it presents
three account choices. Sign in, check that each unbound capability displays
Unavailable, and confirm the Network panel shows a single authenticated
`/api/v1/refresh` request and no capability reads. Switch to a second account
and check that the previous views disappear and the stream closes before the next
sign-in. Confirm a fresh stream on sign-in and no stream after signing out.
CAP01-E2E-01 verifies the integrated capability flows and private data isolation.
