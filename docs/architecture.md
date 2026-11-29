# Architecture

The in-repo map of how this project is driven. The product description and the task series live
outside this public repo (see `AGENTS.local.md`). `infra/` is the compose for the local services
and the database setup.

## Layout

```
src/                           the .NET app
├── librarian.slnx
├── Directory.Build.props      net10.0, nullable, warnings as errors, CPM, lock files (locked mode)
├── Directory.Packages.props   exact package versions
├── nuget.config               nuget.org only, signatures required, trusted signers pinned
├── Dockerfile                 the deploy image: both hosts published (Api the entrypoint)
├── Dockerfile.dev             the dev image for compose: the .NET 10 runtime only — the host's
│                              build output is bind-mounted over /app (see infra/compose.yaml)
├── librarian/
│   ├── Application            the brain: Ports/{Feature}/, Handlers/{Feature}/,
│   │                          Domain/, Services/ when the first shared service exists;
│   │                          references only abstractions (a test enforces it):
│   │                          EF Core, Microsoft.Extensions.AI, MAF — never a vendor
│   │                          package (Npgsql, Pgvector, OpenAI)
│   ├── Adapters               one directory per technology (Docling/, Mistral/,
│   │                          FileSystem/, Postgres/); → Application
│   ├── Evals                  the eval runner, a dev tool never shipped: one subcommand per
│   │                          eval leg (`search` first); cases and runs live outside the repo,
│   │                          their root in the dev overlay (Evals:Root); → Application, Adapters
│   ├── Ingest                 worker host, scans the inbox on a timer; → Application, Adapters
│   └── Api                    ASP.NET Core host; → Application, Adapters
└── tests/
    ├── Tests                  xUnit v3, the unit suite (CI runs it)
    └── PostgresTests          the Postgres-backed ones, run locally against compose
```

References point one way: hosts → Application and Adapters; Adapters → Application. Two programs,
each its own container at deploy: only Ingest gets the inbox mounted; Api cannot write to the library.

## A document's journey

Two workers in the Ingest host carry a PDF from the inbox into the library; the `ingestions` row
is the trace (`started` → `extracted` → `embedded`/`error`). The rules live in each step's code:

```
inbox ──► read ──► extract ──► store ──► Postgres ◄── ask ◄── MCP ◄── outside agents
```

- **Read** — `Adapters/Docling/DoclingReader.cs`: docling-serve renders the PDF to its own
  markdown, tables included, with a page-break placeholder that splits it into pages; the pages
  joined are the document's text. A read is a failure only when it comes back empty
  (`Ingest/ReaderFailure.cs`) — a scan — and only then does it fall back to Mistral OCR.
- **Extract** — `Ingest/Handler.cs` + `Ingest/Extract/`: one model call over the whole document
  returns the card — kind, validity, description, issuer — and code checks every value against
  the text (`FieldVerifier.cs`); the PDF is filed under `processed/<kind>/<yyyy-MM>/`.
- **Store** — `Store/Handler.cs` + `Store/Sections.cs`: sections cut at headings, every table
  its own section whole, prose grouped up to `Sections.ProseLimit`; chunks fit the embedding
  budget under a `kind — issuer — description` prefix, and a table over the budget splits by
  rows with its header repeated (`Chunker.cs`). TEI embeds; one `SaveChanges` writes document,
  fields, sections, chunks.
- **Ask** — outside the document's path: [its own journey](#an-asks-journey).

## An ask's journey

The Api host serves the ask over MCP. The agent answers no one: it returns a dossier — `status`,
`values`, `sources` with verbatim quotes — and the calling agent writes the answer from it.
Its instructions carry the library overview and the database schema, so it starts informed.
The rules live in `Ask/`:

```
question ──► refine ──► [ think ──► one tool ──► read ] × rounds ──► submit ──► the asks row
```

- **Refine** — one call turns the question into itself plus sub-queries, each with its period.
- **The loop** — one tool per round, every result stays in the conversation, a section returns
  once. The tools: `sql`, `keyword_search` and `vector_search` (a window around the match),
  `get_section` (a section whole). The card narrows, the section text answers, a missing field
  is never evidence. The rounds are the cost: each is a model call, the tools take milliseconds.
- **Submit** — the only way out: `status` says how complete the evidence is, never the verdict;
  the values verbatim, every source with its quote.
- **The record** — the `asks` row; the dossier goes back over MCP to the caller.

## Domain

The domain classes live in Application, in `Domain/`; no project of their own. Rules for every
domain class:

- Created only through a factory named `Create` (`Document.Create(...)`, `Ingestion.Create(...)`);
  the constructor is private (a private parameterless one exists for EF Core).
- No public setters anywhere. State changes through methods named for what they do.
- Rich: the rules about a class's state live in the class, not in the handler.
- Enums are stored and read as strings (`HasConversion<string>()`), never as numbers.
- Plain C#: no base classes, no attributes for persistence. EF Core maps them from configuration.

Database access is EF Core used directly from the handlers: one `DbContext` in Application
(`Domain/LibrarianDbContext.cs`), no repository or unit of work on top. The context applies the
`IModelConfiguration`s it is given; the mapping that needs vendor types (the `vector` and
`tsvector` columns are Npgsql types) lives in Adapters, in `Postgres/`. Npgsql is wired in
Adapters (`AddPostgres`: `AddDbContext` with `UseNpgsql` + `UseVector`, migrations assembly
`Adapters`).

## Conventions

Code shape, where things belong and the no-comment rule: [code-style.md](code-style.md).
Config, branches, packages and the build are below.

## Packages

- Exact versions, central (`Directory.Packages.props`); per-project `packages.lock.json`, restore
  always locked (`dotnet restore --locked-mode`; generate the locks once with
  `-p:RestoreLockedMode=false`).
- `nuget.config`: nuget.org only, `signatureValidationMode=require`, trusted signers pinned by
  SHA-256 fingerprint. Prove a bump with `dotnet nuget verify --all` on the restored packages; a
  bump goes on its own branch.

## Config

Each program reads `appsettings.json` — only what is identical in every environment, never a
connection string, machine path or secret — then `appsettings.{Environment}.json`, then
environment variables (`__` is `:`; env wins). No `.env` files. Anything that can change from
one environment to another (a connection string among them) lives only in the overlay or the
environment. The dev overlay `appsettings.Development.json` is gitignored; its keys:

    // librarian/Ingest/appsettings.Development.json
    { "Librarian": { "Root": "/home/USER/.local/share/librarian-dotnet-dev" },
      "Mistral": { "ApiKey": "..." },
      "ConnectionStrings": { "Postgres": "Host=127.0.0.1;Port=5432;Database=librarian;Username=librarian;Password=librarian" } }

    // librarian/Api/appsettings.Development.json
    { "Urls": "http://127.0.0.1:5080",
      "ConnectionStrings": { "Postgres": "Host=127.0.0.1;Port=5432;Database=librarian;Username=librarian;Password=librarian" } }

    // librarian/Evals/appsettings.Development.json
    { "Mistral": { "ApiKey": "..." },
      "Librarian": { "Root": "/home/USER/.local/share/librarian-dotnet-dev" },
      "ConnectionStrings": {
        "Postgres": "Host=127.0.0.1;Port=5432;Database=librarian;Username=librarian;Password=librarian",
        "PostgresReader": "Host=127.0.0.1;Port=5432;Database=librarian;Username=librarian_reader;Password=..." },
      "Evals": { "Root": "/home/USER/.local/share/librarian-dotnet-dev/evals-dotnet" },
      "Ask": { "InstructionsPath": "/home/USER/.local/share/librarian-dotnet-dev/ask-v1.md" } }

`Properties/launchSettings.json` sets the environment for `dotnet run`. From `src/`:

    dotnet run --project librarian/Api       # http://127.0.0.1:5080/health
    dotnet run --project librarian/Ingest    # logs a scan tick every 30 s

In the dev compose the apps run too (`ingest` and `api` in `infra/compose.yaml`): the thin dev
image (`src/Dockerfile.dev`) carries no compiled app — the host's build output
(`librarian/<Host>/bin/Debug/net10.0`) is bind-mounted over `/app`, together with the app's own config
files (`appsettings.Development.json` among them), so a host build plus a container restart is the
whole loop, and the restarted ingest re-scans the inbox. Compose sets only the environment name
(Development) — the apps read their config from their files, never from compose. Ingest runs in
host network, so the files' `127.0.0.1` links reach the compose Postgres, docling and bge-m3, and
its dev root is mounted at the same absolute path — ingest is the only app that writes the
library. Api runs on the bridge with `127.0.0.1:5080` published: on the bridge the files'
`127.0.0.1` would point at the app itself, so its listen address and connection string come from
the service's `environment` (env wins over files). Paths are absolute — the app expands
no `~`.

## Build and test

VS Code tasks (`.vscode/tasks.json`) are the only control surface: `dotnet: build`, `dotnet:
test`, the `librarian:evals` tasks, the `infra:` tasks (`up/stop/status/logs/
reset` include the app services), and the app tasks — `app: ingest|api restart` (recreate one
container on the already-fresh mounted output) and `app: ingest|api build+restart` (host build,
then the restart, in one task). Nothing of the Librarian runs on the host day to day: `infra: up`
brings the externals and both apps up, Api on `127.0.0.1:5080`, Ingest with no port (its health is
its log tick). From a shell with cwd `src/`: `dotnet restore --locked-mode`, `dotnet build`,
`dotnet test`.

Search has no tests by design: its quality is the search eval's, measured against the dev
library — compose up, the documents ingested, the cases and runs outside the repo. Refine's
quality is its own leg: the transcripts are the case files' gold queries (count and periods
scored, the text printed for reading). Retrieval is the ask's leg: each case goes through the
whole ask — refine, the agent's tool rounds, submit — and is scored hit/answer/honesty against
the case's expected status, values and quotes; it needs the reader role first (a one-time
`psql ... < infra/postgres/create-reader.sql` plus `\password librarian_reader` for the dev fixture
password, run by hand) and, to prove the span export, it reads the run's spans back from the
collector's file archive (`Evals:Archive` names it in the overlay). From `src/`:

    dotnet run --project librarian/Evals -- search --mode vector|keyword [--limit N]
    dotnet run --project librarian/Evals -- refine
    dotnet run --project librarian/Evals -- retrieval [--cases <file>]

The .NET 10 SDK lives in `~/.dotnet` on the dev machines: it must be on `PATH` with `DOTNET_ROOT`
set for the app hosts.

Migrations: EF Core in Adapters (`Postgres/Migrations/`), run by the app itself — the Ingest
host calls `Database.Migrate()` on start, before its workers begin, as the owner login. Dev
and deploy alike get the schema from the app starting; there is no separate migrate step.
Roles, grants, extensions: SQL in `infra/postgres/` (`vector`, `unaccent` and — for the ask's
`sql` tool — the `librarian_reader` role, read-only with a statement timeout, run by hand after
the first ingest start, since its grants name real tables — they come from there, not from a migration).

The asks row is the ask's record — question, refined queries, the answer — kept 15 days by a
worker in the Api host; failures log at Error and are stored nowhere. Part of the Api host, not
the library: write access to the library stays with Ingest alone, and the reader
role feeds only the ask's `sql` tool. The ask's spans are telemetry, not storage: every host
exports them over OTLP to the collector (dashboard live, file archive 30 days), and each trace
is findable by the `librarian.ask_id` attribute on its root span. A tool that throws is logged
by the SDK's global handling at Error with its stack.

## Branches

Work branches off `develop`, one PR per task, local only until the cutover (see `AGENTS.md`).
CI is `.github/workflows/ci.yml`: PRs build the image and run the unit tests; the Postgres tests
are their own project (`tests/PostgresTests`) and run locally against compose.
A push to `main` publishes the image to GHCR.
