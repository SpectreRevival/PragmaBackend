# Architecture

The server emulates the backend that Pragma made for Spectre Divide.

## Projects

### Model

- `api/`: the messages the game sends and expects, as `.proto` files compiled into the namespace `Packets`. They
  describe the game's API, so they must not change; fields are only ever added.
- `protos/`: our own data: every table, the composite types inside them, and the RPCs. The classes, their database
  code and their conversion to and from the packets are generated from these files; see [Proto syntax](proto-syntax.md).
- `Persistence/`: the connection to Postgres and the base classes the generated tables use.
- `commands/`: SQL scripts; see [Database](database.md#sql-scripts).
- `defaults/`: the data a new player starts with.
- `private/`, if present: packets of code that is not in this repository.

### Generator

The `protoc` plugin that writes the code for `Model/protos`, and checks that it matches the packets in `Model/api`.

### Processors

One processor per request the game makes. RPCs declared in `Model/protos/rpcs` are implemented in `Rpcs/`; older
processors in `Processors/` and `Parties/` are written by hand.

### BackendServer

The web server: it receives the requests, hands them to the processors, and sends the answers.

### Tests

See [Testing](testing.md).

## How a request is answered

**HTTP** requests are matched by method and path to an `HTTPPacketHandler`. A file in `httpstatic/` answers a GET of
its path, without the file extension.

**Websocket** requests are matched by RPC type to a `WebsocketPacketProcessor`. That is one of:

1. a processor generated from a service in `Model/protos/rpcs`
2. a processor written by hand
3. a file in `staticws/` named after the RPC type, sent as it is; only used if there is no processor

Two processors for one RPC type stop the server at startup. A request without any is answered with `{}`.

## Hooks

`Processors/Hooks/ServerHooks.cs` declares interfaces through which code that is not in this repository can change
behaviour: session identity, session lifecycle, authentication, matchmaking, party sync and inventory. An
implementation compiled into `Processors` is found at startup, one per interface at most. The log says which were
found.
