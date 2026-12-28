# Verify refresh delivery

Run `dotnet test tests/Backend --filter FullyQualifiedName~Refresh` from the repository root.
The disposable API includes the publisher in tests/Api/Refresh.cs.
The tests check authentication, per-session visibility, deduplication and event framing.

Run the frontend dispatch and session-switch checks with
`node --experimental-strip-types --test frontend/src/refresh/tests/subscription.test.mjs`.
