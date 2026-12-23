# Adding an RPC

## 1. Declare it

In a service in `Model/protos/rpcs`. The service and method name make up the name the game uses:

```proto
syntax = "proto3";

package spectre;

import "FetchLoadoutsRequest.proto";
import "PlayerMatchmakingData.proto";

service MtnPlayerDataServiceRpc {
  rpc GetMatchmakingDataClientV1(Packets.FetchLoadoutsRequest) returns (Packets.PlayerMatchmakingDataResponse);
}
```

This is `MtnPlayerDataServiceRpc.GetMatchmakingDataClientV1Request` and `...Response`. Both have to be in
`BackendServer/resources/rpctypes.json`, or the build fails and suggests the closest name.

The request and response can be:

- a packet from `Model/api`
- one of our messages that has a packet, converted with `FromPacket` and `ToPacket`
- `google.protobuf.Empty`, for `{}` (`import "google/protobuf/empty.proto";`)

A new packet goes in `Model/api`, in `package Packets;`.

## 2. Build

The generated `GetMatchmakingDataClientV1Processor` in `Processors.Rpcs.MtnPlayerDataServiceRpc` leaves `Process`
unwritten, so the build fails with CS0534 until you write it.

## 3. Write `Process`

In `Processors/Rpcs/<service>/<method>.cs`:

```csharp
using Packets;

namespace Processors.Rpcs.MtnPlayerDataServiceRpc;

public sealed partial class GetMatchmakingDataClientV1Processor
{
    protected override async Task<PlayerMatchmakingDataResponse> Process(FetchLoadoutsRequest request, RpcContext context)
    {
        Guid playerId = context.ResolveActingPlayer(request.PlayerId);
        Model.PlayerMatchmakingData data = await Model.PlayerMatchmakingData.Retrieve(await context.Database(), playerId)
            ?? throw new InvalidDataException($"No matchmaking data for player {playerId}");
        return new PlayerMatchmakingDataResponse { Data = data.ToPacket() };
    }
}
```

## 4. Run

The server finds processors when it starts, and refuses to start if two handle the same RPC, so delete a hand-written
processor or a `staticws` file you replace.

## RpcContext

- `PlayerId` is the sender. A client can only act as itself; partner sessions, our game servers, can act for the
  player they name. Use `ResolveActingPlayer` or `MayActFor` for requests that name a player.
- `Database()` is the connection of the request's transaction. It is committed when `Process` returns and rolled back
  when it throws.
- `Notify(player, type, payload, reliable: false)` sends a notification after the commit. To the sender it arrives
  after the response. See [Notifications](protocol.md#notifications).

An exception in `Process` makes the server answer `{}`.

## One connection

Inside `Process`, read and write only through `context.Database()`. Methods without a connection, such as
`Retrieve(key)`, `RetrieveFromDatabase` and `SyncToDatabase`, and the hand-written models, open a second one. It does
not see what the request has written so far, and a write to a row the request already changed would wait forever.
This is checked: opening another connection inside `Process` throws an `InvalidOperationException` that names the
processor.

## Testing it

`Run(json, session)` handles one request without a socket; see `Tests/RpcProcessorTests.cs`. For the behaviour the
game sees, add a [scenario](testing.md#scenarios).
