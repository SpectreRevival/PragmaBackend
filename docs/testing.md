# Testing

```
dotnet test
```

Docker has to be running. The tests build their own images and start a Compose project, `pragmabackend-tests`
(`docker-compose.yml` with `docker-compose.test.yml`), with its own ports and database. It does not touch your
development data, and is removed after the run.

## Scenarios

`Tests/scenarios` records the API step by step, and every change has to keep it. Each folder is one test: two new
players send the requests of its files, in order of file name.

To add a step, write a file with the player and the request:

```json
{
  "$schema": "../step.schema.json",
  "player": 0,
  "request": {
    "type": "MtnLoadoutServiceRpc.FetchPlayerOutfitLoadoutsV1Request",
    "payload": { "playerId": "$player0.id" }
  }
}
```

Run the test. It adds what the server sent as `response` and `notifications`. Check that it is right, and commit it.
From then on it is compared and never overwritten. After an intended change, delete those two fields and run the test
again.

- `save` keeps a value of the response for later steps, such as `"save": { "partyId": "party.partyId" }`, used as
  `$partyId`.
- A folder can have a `setup.sql` for data that no RPC can create.
- Build servers never record; a step without a recording fails there.

## Other tests

- `GeneratorTests`, `GeneratorDatabaseTests`: what is generated for `Tests/protos/Everything.proto`
- `RpcProcessorTests`: processors, with `Tests/protos/TestRpcs.proto`
- `WebsocketTests`, `HTTPTests`: recorded requests in `Tests/testrequests`; `wsSkipTests.txt` and
  `httpSkipTests.txt` list those that are skipped. A websocket test `name.json` can have a `name.setup.sql` next to it for
  data that no RPC can create; `$PLAYER_ID` in it is the player who sends the request

## Style

CI fails if `dotnet format PragmaBackend.slnx --verify-no-changes` would change anything. Run
`dotnet format PragmaBackend.slnx` before you push.
