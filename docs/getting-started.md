# Getting started

## Tools

- Visual Studio 2022 or 2026, or any editor with the .NET 10 SDK
- Docker Desktop
- pgAdmin 4, to look at the database

## Build

Open `PragmaBackend.slnx` and build it, or run `dotnet build` in the repository root.

The first build compiles the generator, then runs it for the other projects. Until then an editor may show errors
for the generated classes.

## Run with Docker

All commands run in the repository root.

1. Copy `.env.example` to `.env` (`copy` on Windows, `cp` on Linux). It holds the user and password of the database.
2. Check `BackendServer/resources/docker.env.json`, which the backend container uses; see
   [Configuration](configuration.md). To sign in you need a Steam Web API key, or a Debug build and a whitelisted
   Steam id.
3. `docker compose build`. For a Debug build: `docker compose build --build-arg BUILD_TYPE=Debug`.
4. `docker compose up`. Add `-d` to give the terminal back.
5. `docker compose down` stops everything and keeps the data. `docker compose down -v` also removes the data.

The backend listens on ports 21330, 21331 and 21332, and the database on port 1264 of your machine.
`http://localhost:21330/instance-healthcheck` answers once the server is up.

## Run the server outside Docker

1. Start only the database: `docker compose up backend-pgdb` (stop it with `docker compose down backend-pgdb`).
2. Put your settings in `BackendServer/resources/env.json`; `env.example.json` next to it lists what there is.
3. Run the `BackendServer` project.

`env.json` is tracked by git. Don't commit API keys or secrets in it.
