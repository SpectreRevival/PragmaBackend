# Protocol

The game signs in over HTTP, then does nearly everything over websockets with JSON messages. The `.proto` files
describe the shape of the payloads; nothing is sent as binary protobuf.

## Signing in

`POST /v1/account/authenticateorcreatev2`

```json
{ "providerId": "STEAM", "providerToken": "<steam ticket>", "gameShardId": "...", "loginQueuePassToken": "..." }
```

The response has two tokens, and the player is created on the first sign-in:

```json
{ "pragmaTokens": { "pragmaGameToken": "<jwt>", "pragmaSocialToken": "<jwt>" } }
```

## Connecting

The game opens two websockets, one with each token, sent as `Authorization: Bearer <jwt>`. The token's
`pragmaPlayerId` says who the player is, and `backendType` whether the connection is `GAME` or `SOCIAL`. A player has
one connection of each kind; a newer one closes the older.

## Messages

A request:

```json
{ "requestId": 12, "type": "MtnPlayerDataServiceRpc.GetMatchmakingDataClientV1Request", "payload": { "playerId": "..." } }
```

Everything the server sends has a `sequenceNumber`, counting up from 0 per connection, and one of three bodies.

A response, with the `requestId` of its request:

```json
{ "sequenceNumber": 0, "response": { "requestId": 12, "type": "MtnPlayerDataServiceRpc.GetMatchmakingDataClientV1Response", "payload": { } } }
```

A notification, which no request asked for directly:

```json
{ "sequenceNumber": 1, "notification": { "type": "PartyRpc.PartyDetailsV1Notification", "payload": { } } }
```

A service error, with the game's platform error code:

```json
{ "sequenceNumber": 2, "serviceError": { "requestId": 13, "status": 3, "error": 1234 } }
```

## RPC types

A type is named `Service.Method` followed by `Request`, `Response` or `Notification`. The names the game knows are in
`BackendServer/resources/rpctypes.json`.

## Payloads

The server writes payloads from protobuf messages like this:

- field names as written in the packet's `.proto` file
- fields with default values are included
- enums as numbers
- `int64` as text, as protobuf's JSON format does

When reading, unknown fields are ignored. Hand-written processors and static files can send other JSON.

## Errors

A request with no processor, or one whose processor throws, is answered with `{}`; the reason is in the log.
A message that cannot be parsed, including one with a type that is not in `rpctypes.json`, is logged and not answered.

## Notifications

- A response is sent before the notifications its request caused for the sender.
- A notification goes to the connection (`GAME` or `SOCIAL`) on which requests of its service arrive. Until that is
  known, it goes to both.
- A *reliable* notification is stored in the database until the client has received it, and sent again at the next
  connection if need be. It can arrive twice, but is not lost.
- A client that has 1024 messages waiting is disconnected.
