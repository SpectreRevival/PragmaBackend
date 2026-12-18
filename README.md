Emulates the backend service made by Pragma for the game spectre divide.

# Recommended Tools
- Visual Studio (either 2022 or 2026)
- pgAdmin 4
- Docker desktop
# Overview of Projects / Submodules

## Model
- `api/`: the messages the game sends and expects, as `.proto` files compiled into the namespace `Packets`. They
  describe the game's API, so they must not change; fields are only ever added.
- `protos/`: our own data: every table, the composite types inside them, and the RPCs. The classes, their database
  code and their conversion to and from the packets are generated from these files; see `Generator/README.md`.
- `Persistence/`: the connection to Postgres and the base classes the generated tables use.
- `defaults/`: the data a new player starts with.

## Generator
- the protoc plugin that writes the code for `Model/protos`, and checks that it matches the packets in `Model/api`

## Processors
- one processor per request the game makes; RPCs declared in `Model/protos/rpcs` are implemented in `Rpcs/`

## BackendServer
- the web server: it receives the requests, hands them to the processors, and sends the answers

## Tests
- `scenarios/`: recordings of the API, step by step, that every change has to keep (see `Tests/scenarios`)

# Development guide / setup workflow
1. With your ide of choice open the solution and get it to build. You can also rename env.example.json to env.json if you want to use the json configuration secrets file.
2. `cd Docker`
3. On windows, `copy .env.example .env` or on linux `cp .env.example .env`
4. `docker build -t pragmabackend:latest -f Backend.dockerfile ..`
5. `docker build -t pragmabackend-pgdb:latest -f Postgres.dockerfile .`
6. `docker compose up` Note that you can add the -d flag to this command if you would like your terminal to detach from the console view.
7. When finished, `docker compose down` will stop the application while preserving data while `docker compose down -v` will stop the application and remove all data.
If you want to only start the database, use `docker compose up backend-pgdb` and `docker compose down backend-pgdb`
