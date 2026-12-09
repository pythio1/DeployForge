# DeployForge

DeployForge is a self-hosted CI/CD backend built with .NET 10. It lets authenticated users connect Git repositories, define ordered pipelines, trigger runs manually or from signed GitHub webhooks, follow persisted logs, and execute commands in restricted Docker containers.

The repository is intentionally small enough to study, but its execution path uses production-oriented patterns: project ownership, encrypted repository credentials, transactional outbox delivery, worker leases, retries, cancellation, and a dead-letter queue.

## What is implemented

- Email/password registration and login with PBKDF2-SHA256 password hashing and signed JWT access tokens.
- Per-user project ownership and authorization across projects, pipelines, runs, logs, and credentials.
- Ordered pipelines with per-step execution state and exit codes.
- RabbitMQ-backed asynchronous execution in a separate Runner process.
- Atomic creation of a pipeline run and its outbox message in PostgreSQL.
- Worker leases, heartbeats, expired-lease takeover, bounded message retries, and a dead-letter queue.
- Run cancellation for queued and running jobs.
- Persisted stdout, stderr, and system logs with incremental reads and an SSE endpoint.
- Per-pipeline GitHub push webhooks with HMAC signature verification and delivery deduplication.
- Public and private GitHub repositories; tokens are encrypted with ASP.NET Core Data Protection.
- Separate clone and execution containers so user commands never receive the repository token.
- Resource-limited, unprivileged execution containers.
- Unit and PostgreSQL-backed integration tests in GitHub Actions.

## Architecture

```text
HTTP client / GitHub webhook
    │  JWT / HMAC signature
    ▼
DeployForge.Api ─────────────── PostgreSQL
    │                              │
    │ creates Run + Outbox         │ lease, status, steps, logs
    ▼                              ▼
Outbox dispatcher ── RabbitMQ ── DeployForge.Runner
                                      │
                         ┌────────────┴────────────┐
                         ▼                         ▼
                 trusted clone container    execution container
                   (token available)          (no token)
                         └──── Docker volume ─────┘
```

Projects in the solution:

- `DeployForge.Domain` — entities, statuses, and state transitions.
- `DeployForge.Application` — use cases and dependency abstractions.
- `DeployForge.Infrastructure` — EF Core, PostgreSQL, RabbitMQ, Docker, cryptography, and outbox implementations.
- `DeployForge.Api` — ASP.NET Core Minimal API.
- `DeployForge.Runner` — RabbitMQ consumer and pipeline worker.
- `DeployForge.UnitTests` and `DeployForge.IntegrationTests` — automated tests.

## Stack

- .NET 10, C#, ASP.NET Core Minimal API
- Entity Framework Core 10, PostgreSQL 17
- RabbitMQ 4
- Docker and Docker.DotNet
- xUnit and GitHub Actions

## Prerequisites

- [.NET SDK 10](https://dotnet.microsoft.com/download/dotnet/10.0)
- Docker with the Compose plugin
- Git

The Runner needs access to a trusted Docker daemon. By default it connects to `unix:///var/run/docker.sock`.

## Local setup

Clone the repository and prepare local secrets:

```bash
git clone https://github.com/pythio1/DeployForge.git
cd DeployForge
cp .env.example .env
```

Replace every placeholder in `.env`, then start PostgreSQL and RabbitMQ:

```bash
docker compose --env-file .env -f infrastructure/docker-compose.yml up -d
```

Create a persistent Data Protection key ring shared by the API and Runner:

```bash
mkdir -p .data/data-protection-keys
export DEPLOYFORGE_DATAPROTECTION_KEYS_PATH="$(pwd)/.data/data-protection-keys"
```

Configure both processes. The database and RabbitMQ passwords must match `.env`; the JWT signing key must contain at least 32 bytes.

```bash
export ConnectionStrings__DefaultConnection="Host=localhost;Port=5432;Database=deployforge;Username=deployforge;Password=change_me_locally"
export RabbitMQ__HostName=localhost
export RabbitMQ__Port=5672
export RabbitMQ__UserName=deployforge
export RabbitMQ__Password=change_me_locally
export Jwt__Issuer=DeployForge
export Jwt__Audience=DeployForge.Api
export Jwt__SigningKey="replace_with_a_random_secret_of_at_least_32_bytes"
export Jwt__LifetimeMinutes=60
```

Apply migrations:

```bash
dotnet tool install --global dotnet-ef --version 10.0.14
dotnet ef database update \
  --project src/DeployForge.Infrastructure \
  --startup-project src/DeployForge.Api
```

Run the API and Runner in separate terminals with the same database, RabbitMQ, and Data Protection configuration:

```bash
dotnet run --project src/DeployForge.Api
```

```bash
dotnet run --project src/DeployForge.Runner
```

Swagger UI is exposed at `/swagger` in the Development environment. RabbitMQ Management is available at `http://localhost:15672`.

## Authentication

Register, copy the returned `accessToken`, and send it as a Bearer token to every project endpoint:

```bash
curl -X POST http://localhost:5148/api/auth/register \
  -H 'Content-Type: application/json' \
  -d '{"email":"owner@example.com","password":"a-long-local-password"}'

curl http://localhost:5148/api/projects \
  -H 'Authorization: Bearer ACCESS_TOKEN'
```

Passwords must contain at least 12 characters. A user can only list and access their own projects. A missing project returns `404`; an existing project owned by another user returns `403`.

## API overview

Except for registration, login, and the GitHub callback route, every route requires `Authorization: Bearer <token>`.

| Method | Route | Purpose |
|---|---|---|
| `POST` | `/api/auth/register` | Register and issue a JWT |
| `POST` | `/api/auth/login` | Log in and issue a JWT |
| `POST` | `/api/projects` | Create an owned project |
| `GET` | `/api/projects` | List the current user's projects |
| `GET` | `/api/projects/{projectId}` | Get a project |
| `POST` | `/api/projects/{projectId}/pipelines` | Create a pipeline |
| `GET` | `/api/projects/{projectId}/pipelines` | List pipelines |
| `GET` | `/api/projects/{projectId}/pipelines/{pipelineId}` | Get a pipeline |
| `DELETE` | `/api/projects/{projectId}/pipelines/{pipelineId}` | Delete a pipeline |
| `PUT` | `/api/projects/{projectId}/pipelines/{pipelineId}/webhook` | Create or rotate a GitHub webhook secret |
| `GET` | `/api/projects/{projectId}/pipelines/{pipelineId}/webhook` | Get webhook metadata and callback path |
| `DELETE` | `/api/projects/{projectId}/pipelines/{pipelineId}/webhook` | Remove the webhook configuration |
| `POST` | `/api/webhooks/github/{webhookId}` | Receive a signed GitHub event (public callback) |
| `POST` | `/api/projects/{projectId}/pipelines/{pipelineId}/runs` | Queue a run |
| `GET` | `/api/projects/{projectId}/pipelines/{pipelineId}/runs` | List runs |
| `GET` | `/api/projects/{projectId}/pipelines/{pipelineId}/runs/{runId}` | Get run and step states |
| `POST` | `/api/projects/{projectId}/pipelines/{pipelineId}/runs/{runId}/cancel` | Request cancellation |
| `GET` | `/api/projects/{projectId}/pipelines/{pipelineId}/runs/{runId}/logs?afterSequence=0` | Read logs incrementally |
| `GET` | `/api/projects/{projectId}/pipelines/{pipelineId}/runs/{runId}/logs/stream` | Stream logs as SSE |
| `PUT` | `/api/projects/{projectId}/repository-credential` | Add or rotate a GitHub token |
| `GET` | `/api/projects/{projectId}/repository-credential` | Get credential metadata |
| `DELETE` | `/api/projects/{projectId}/repository-credential` | Remove a credential |

Example pipeline:

```bash
curl -X POST http://localhost:5148/api/projects/PROJECT_ID/pipelines \
  -H 'Authorization: Bearer ACCESS_TOKEN' \
  -H 'Content-Type: application/json' \
  -d '{
    "name":"CI",
    "steps":[
      {"name":"Build","order":1,"command":"dotnet build"},
      {"name":"Test","order":2,"command":"dotnet test"}
    ]
  }'
```

Consume the SSE log stream:

```bash
curl -N http://localhost:5148/api/projects/PROJECT_ID/pipelines/PIPELINE_ID/runs/RUN_ID/logs/stream \
  -H 'Authorization: Bearer ACCESS_TOKEN'
```

## GitHub push webhooks

Create a high-entropy secret of at least 16 characters, then configure it for a pipeline:

```bash
curl -X PUT http://localhost:5148/api/projects/PROJECT_ID/pipelines/PIPELINE_ID/webhook \
  -H 'Authorization: Bearer ACCESS_TOKEN' \
  -H 'Content-Type: application/json' \
  -d '{"secret":"replace-with-a-long-random-secret"}'
```

The response contains a `callbackPath`, for example `/api/webhooks/github/WEBHOOK_ID`. In the repository's GitHub **Settings → Webhooks**, create a webhook with:

- the public absolute URL formed from that callback path;
- content type `application/json`;
- the same secret;
- only the push event selected.

The callback verifies `X-Hub-Signature-256` against the exact request bytes, accepts payloads up to 1 MiB, and confirms that `repository.clone_url` matches the project's repository. GitHub delivery IDs are stored with a unique constraint, so a retried delivery queues at most one run. `ping` is acknowledged, while signed non-push events are accepted without creating a run.

## Private repositories and secrets

The only credential provider currently supported is `github`. Prefer a fine-grained personal access token limited to one repository with read-only `Contents` permission.

```bash
curl -X PUT http://localhost:5148/api/projects/PROJECT_ID/repository-credential \
  -H 'Authorization: Bearer ACCESS_TOKEN' \
  -H 'Content-Type: application/json' \
  -d '{"provider":"github","secret":"YOUR_TOKEN"}'
```

The API only returns credential metadata. The plaintext and encrypted token are never returned. API and Runner instances must share the same persistent Data Protection key ring and application name.

Repository URLs must be absolute HTTPS URLs without embedded credentials, query strings, or fragments. The clone container receives the token through `GIT_ASKPASS`; it is destroyed before commands run. Source code is passed through a short-lived named volume to an execution container that receives no token.

## Delivery and recovery semantics

- The API commits `PipelineRun`, step-run snapshots, and an outbox message in one PostgreSQL transaction.
- The outbox dispatcher publishes persistent messages to `pipeline-runs.v2`.
- A Runner acquires a 30-second lease and renews it every 10 seconds.
- An expired lease can be taken over after a worker crash.
- Infrastructure message processing is retried up to three times; exhausted messages go to `pipeline-runs.v2.dead-letter`.
- Queued cancellation is immediate. Running cancellation is observed by the heartbeat monitor and stops the execution token.
- Pipeline command failures are recorded as run failures and are not retried as infrastructure errors.

## Tests

Run all checks:

```bash
dotnet restore DeployForge.sln
dotnet build DeployForge.sln --configuration Release --no-restore
dotnet test tests/DeployForge.UnitTests/DeployForge.UnitTests.csproj --configuration Release --no-build
dotnet test tests/DeployForge.IntegrationTests/DeployForge.IntegrationTests.csproj --configuration Release --no-build
```

Integration tests expect PostgreSQL at `localhost:5432`, database `deployforge_test`, user `deployforge`, password `dev_password`. Override it with `DEPLOYFORGE_TEST_CONNECTION_STRING` when needed.

The current suite contains 53 unit tests and 32 integration tests. GitHub Actions runs the same Release build and both suites for pushes and pull requests targeting `main`.

## Upgrade notes

The `AddAuthenticationLogsAndReliability` migration intentionally leaves `Projects.OwnerId` nullable so databases created before authentication can migrate safely. Legacy projects with a null owner are hidden from authenticated users until an administrator assigns them to a valid user. New projects always have an owner.

The Runner now uses `pipeline-runs.v2`; the previous `pipeline-runs` queue is not consumed and can be removed after confirming that it contains no pending jobs.

## Current limitations

- Only GitHub repository credentials and push webhook triggers are supported; there is no branch filter or additional webhook provider yet.
- There is no web UI, organization/team model, password reset, or refresh token yet.
- Standard output is persisted after the execution container completes; system and terminal-state events are available while following SSE.
- Runner hosts require access to a trusted Docker daemon.
- Data Protection keys and JWT signing keys still require an external production secret-management and rotation policy.

See [`docs/PROJECT_CONTEXT.md`](docs/PROJECT_CONTEXT.md) for implementation details and the next development milestones.
