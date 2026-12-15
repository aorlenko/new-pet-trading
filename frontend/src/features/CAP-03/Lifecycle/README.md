# Pet lifecycle

Inventory and listed-pet analysis can pass the latest lifecycle snapshot from
their own workspace query into `PetLifecycleMetrics`. The component displays
the server's expiry flag and intrinsic value. Pass null or omit the snapshot
when the data is unavailable.

Surfaces that need a standalone snapshot can call `usePetLifecycle(petId)`
inside the authenticated Trader workspace and pass the data from a ready result
to the same component. The feature discovers the optional default export of
`CAP-03/integration/lifecycle.ts`. Its `petLifecycle` property is a
`PetLifecycleRead` for `GET /api/v1/pets/{petId}/lifecycle`. The binding
should pass the workspace signal to the same-origin request and return null
for an unavailable pet. The workspace query refetches on `petLifecycle`
signals and stream reconnects. Without the binding the hook reports
`unavailable`. Workspace views and actions can be registered separately via
the integration's `traderWorkspace` property.

From `frontend/`, run
`node --test src/features/CAP-03/Lifecycle/tests/metrics.test.mjs`
to check the display against the live and expired contract examples.
