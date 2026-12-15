# Local Trader identity

| Trader ID and username | Display name | Exercise password |
| --- | --- | --- |
| `trader-a` | Trader A | `pet-a` |
| `trader-b` | Trader B | `pet-b` |
| `trader-c` | Trader C | `pet-c` |

Use `ExerciseTraders.All` for account initialization and to resolve names for authorized projections. Each entry contains only the stable ID and display name.

On private HTTP and SSE endpoints, apply `.RequireAuthorization(TraderAuthentication.Policy)` and read the authorized Trader from `context.User.GetCurrentTrader()`. Use that Trader ID to scope private data.

The frontend identity client signs in, reads the current Trader, and signs out through the same-origin session endpoint. A relative `EventSource` URL under `/api` sends the session cookie automatically. Close and recreate the stream when the active Trader changes.

Run `docker compose up --build` from the repository root, then run `python backend/Identity/tests/test_identity.py http://127.0.0.1:5173` in another shell to verify the identity flow through the frontend proxy.
