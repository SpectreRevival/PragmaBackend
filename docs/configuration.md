# Configuration

The server reads `resources/env.json`, next to the built program, and does not start without it.

| Where | Used for |
|---|---|
| `BackendServer/resources/env.json` | running from the IDE or `dotnet run` |
| `BackendServer/resources/docker.env.json` | the backend container of `docker compose` |
| `Tests/resources/backend.env.json` | the backend container of the tests |
| `BackendServer/resources/test.env.json` | how the tests reach their database |
| `BackendServer/resources/env.example.json` | an example to copy from |

## Settings

| Key | Meaning |
|---|---|
| `DB_HOST`, `DB_PORT` | the database; default `localhost` and `5432` |
| `DB_USERNAME`, `DB_PASSWORD`, `DB_DATABASE` | required |
| `DB_CONNECT_TIMEOUT_S` | required; seconds to wait for the first connection, `0` for the default |
| `Kestrel` | the addresses the server listens on |
| `SENSITIVE_LOGGING` | `"true"` adds details to database errors |
| `STEAM_WEB_API_KEY` | to check the Steam tickets of players who sign in |
| `STEAM_AUTH_WHITELIST` | Steam ids that may sign in without that check; **Debug builds only** |
| `DEFAULT_GAME_SERVER_ZONE` | the game server zone a party starts with |
| `SPECTRE_GAME_INSTANCE_ID`, `SPECTRE_GAME_HOST`, `SPECTRE_GAME_PORT`, `SPECTRE_GAME_MATCH_DATA`, `SPECTRE_GAME_CONNECTION_TOKEN` | the game server a party is sent to |
| `Vivox:SecretKey`, `Vivox:Issuer`, `Vivox:Domain`, `Vivox:Server` | voice and text chat; without them chat is disabled |

## Build symbols

Debug builds define both. In other builds, set the MSBuild property or environment variable of the same name to `true`.

| Symbol | Effect |
|---|---|
| `DO_TICKET_BYPASS` | `STEAM_AUTH_WHITELIST` is honoured |
| `DO_RPC_TRACER` | every RPC is logged, also to `rpc_logs/player_<id>.log` next to the program |

The server's own log is written to `logs/` in the application data folder of the user running it.
