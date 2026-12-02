> **Read the workspace root config first.** This repo is one of ~46 that build together.
> `.claude/CLAUDE.md` in the Claude Code config repo checked out at the **workspace root**
> (the folder containing `HCore/`) carries two things you need: the
> **workspace map** — what each repo is, how they depend on each other, and the OpenAPI
> code-generation workflow — and the **working agreements** that govern how changes are
> made here. Read it before making cross-repo changes.
>
> Note: cross-repo dependencies are **relative `ProjectReference` paths**, so every
> repo must be cloned side by side in the standard layout or this repo will not build.

# HCore

The shared ASP.NET Core foundation both product lines are built on — "an opinionated
collection of projects that help you build great ASP.NET Core projects" (README), MIT
licensed. 20 projects, all `net10.0`, SDK pinned to `10.0.400` by `global.json`.

Two things make this repo different from every other one in the workspace.

## 1. Blast radius: it is consumed as source, not as a package

Consumers reach HCore through **relative `ProjectReference` paths**, not NuGet. There is no
version boundary and no publish step: an edit here is live in `PortalsAPI-B`, `CL-Portal`,
`CLAPI-C`, `IntegrationLayer`, `Portals-FE-Portal`, `Core`, `CL-Core`, `Portals-Core` and the
rest **on their next build**.

There are also **no test projects in this repo**. Nothing here is verified in isolation;
verification comes from the consumers compiling and running. Treat every change as a
cross-workspace change: check who references the project you are touching before editing,
and build at least one consumer afterwards.

`HCore-Identity` and `HCore-Web` are the highest-traffic projects — nearly every service
references them, directly or transitively.

## 2. It hosts the shared codegen toolchain

`OpenAPI/` is not about HCore's own API — it is the tooling **every API repo shells out to**
when regenerating clients and controllers:

| Path | What it is |
|---|---|
| `OpenAPI/openapi-generator-cli.jar` | the generator invoked by the `generate*` scripts |
| `OpenAPI/NSwag` | vendored NSwag 14.7.1 binaries, with `Net80` / `Net90` / `Net100` runners and `nswag.cmd` |
| `OpenAPI/Templates/Server.NETCore` | server controller/model templates |
| `OpenAPI/Templates/TypeScript` | TypeScript client templates |
| `OpenAPI/Templates/CSharp` | C# client templates of NSwag 14.7.1 and NJsonSchema 11.6.1 with three changes: URLs are built from the base class `BaseUrl`, `field` instead of `field_`, and the old property layout |

**Editing a template here changes generated output in every API repo.** It will not show up
until each repo re-runs its generate script.

Two things to know before editing a template here:

- **This may not be the only server template set.** Dependent repos can override it.
- **Templates read standard vendor extensions.** `controller.mustache` honours
  `x-anonymous` (emit no `[Authorize]`), `x-authorize-policy` (override the default policy
  expression), `x-request-size-limit` and `x-disable-request-size-limit`. Those are the
  first place a per-operation difference should go - not a post-generation fix-up. The
  workspace map has the full decision table.

## Internal layering

Dependencies inside the repo run bottom-up. Leaf projects with no internal references:
`HCore-Amqp`, `HCore-Cache`, `HCore-Directory`, `HCore-Metadata`, `HCore-Pusher`,
`HCore-Rest`, `HCore-Scheduling`, `HCore-Segment`, `HCore-Translations`.

| Project | References |
|---|---|
| `HCore-Web` | `-Amqp`, `-Segment`, `-Translations` |
| `HCore-Database` | `-Web` |
| `HCore-Storage` | `-Web` |
| `HCore-Tenants` | `-Database`, `-Directory`, `-Storage`, `-Web` |
| `HCore-Templating` | `-Tenants` |
| `HCore-Emailing` | `-Amqp`, `-Tenants` |
| `HCore-Identity` | `-Amqp`, `-Cache`, `-Database`, `-Directory`, `-Emailing`, `-Rest`, `-Templating`, `-Tenants`, `-Web` |
| `HCore-PagesUI-Classes` | `-Identity` |
| `HCore-PagesUI-Views` | `-Identity`, `-PagesUI-Classes` |
| `HCore-Identity-PagesUI-Classes` | `-Identity`, `-Segment` |
| `HCore-Identity-PagesUI-Views` | `-Identity`, `-Identity-PagesUI-Classes` |

`HCore-Identity` sits at the top of the graph and is the largest project (67 `.cs`). A change
there is the widest-reaching change you can make in this workspace.

## Conventions worth knowing

- **`-Classes` vs `-Views` split.** The `PagesUI` pairs separate C# from Razor: `-Classes`
  holds the code (`HCore-Identity-PagesUI-Classes`, 19 `.cs`, no `.cshtml`), `-Views` holds
  the markup (`HCore-Identity-PagesUI-Views`, 23 `.cshtml`, no `.cs`). Put code in one and
  markup in the other; don't mix.
- **`HCore-Directory` is an empty project** — a `.csproj` with no source files — yet
  `HCore-Tenants` and `HCore-Identity` both reference it. Leave it in place; removing the
  reference is a consumer-visible change, and the empty state may be deliberate.
- **`ConcatenateTokenFilter/`** holds prebuilt Elasticsearch plugin zips (6.4.0 through
  8.19.3), matching the separate `elasticsearch-concatenate-token-filter` repo, which is
  **out of scope** for this configuration. Binary artifacts — don't try to edit them.
- HCore is written as general-purpose infrastructure, not consumer-specific product code. Keep
  consumer-specific logic out of it; it belongs in `Core`, `Portals-Core` or `CL-Core`.
- **Static files are cached for a year** (`Cache-Control: public, max-age=31536000`), from
  `wwwroot` and the SPA root alike, and they are served before authentication, so they are public.
  That only suits content-hashed file names. A consumer changes the header for its own paths by
  overriding `Startup.PrepareStaticFileResponse`; CL-Portal does this for `/storybook`.
- **HTML include files are read once at process start** (`HtmlTemplateFileIncludesProviderImpl`),
  so a changed include needs a restart.

## AMQP on SQS: FIFO queues and message groups

`SqsMessengerImpl` makes **every queue a FIFO queue**, except the per-host subscription queues of the SNS topics.
A standard SNS topic cannot deliver to a FIFO queue, so topics and their queues stay standard. A standard queue can
hand one message to two hosts at once, and consumers assume a message runs on one host only.

- **Names:** configs list the addresses without a suffix. HCore adds `.fifo` (`SqsNames.GetQueueName(..., isFifo: true)`).
  Moving a queue from standard to FIFO means a new queue, so drain the old one before the switch.
- **Group of a message** (`SqsQueueHost.GetMessageGroupId`):
  - on a session queue it is the session ID, and a send without one throws;
  - on a plain queue it is the `messageGroupId` passed in (`getMessageGroupId` for batches);
  - null or empty gives a new GUID per message, so the message waits for no other;
  - a value over 128 characters, or with characters outside printable ASCII, is hashed with SHA256.
- **`messageGroupId` is a separate parameter from `sessionId`**, because Service Bus rejects a session ID on a
  non-session queue. Service Bus and ActiveMQ ignore it, so ordering and no-overlap guarantees by group exist on SQS
  only.
- **Plain queues receive one message per receive.** Otherwise a slow message holds the visibility of the others in its
  batch. `SqsPlainQueueTests.ListenerReceivesOneMessageAtATime` fails with the old receive of 10. Session queues still
  receive and dispatch batches per group.
- **No per-message delay on FIFO queues.** HCore holds a message until its `HCoreNotBefore` time.
- **Deduplication ID:** a GUID built once per message, before the send retries, with `DeduplicationScope=messageGroup`
  and `ContentBasedDeduplication=false`. SQS deduplicates for 5 minutes only, so a retry that starts later can produce
  a duplicate. That is accepted as rare.
- **A failing message blocks its group.** It is held for `ErrorHold`, then delivered again, forever when the queue has
  no redrive policy. That matches Service Bus, whose queues are created with `MaxDeliveryCount = int.MaxValue`.
- **Queues created outside HCore** (for example by a customer's operations team) need `FifoQueue=true`,
  `ContentBasedDeduplication=false`, `DeduplicationScope=messageGroup`, `FifoThroughputLimit=perMessageGroupId`,
  `VisibilityTimeout=60`, a retention of 14 days and SSE.
- **Tests:** `HCore.Test/Amqp/Sqs` runs against a fake SQS. `SqsAwsTests` also runs against real AWS when the
  git-ignored `appsettings.Development.local.json` exists. `Identity/IdentityChangeMessageGroupTests` checks that
  identity changes are grouped per user (`InternalsVisibleTo HCore.Test` in `HCore-Identity`).
- **Service Bus duplicate detection:** `QueueClientHost` builds a new `MessageId` on every send attempt. A stable ID
  only helps with `RequiresDuplicateDetection`, which cannot be switched on for an existing queue, so change both
  together when the queues are recreated.

## Database: migrations and timestamps

- **Startup migrations run with a 5 min command timeout.** `UseSqlDatabase`
  (`HCore-Database/Configuration/DatabaseApplicationBuilderExtensions.cs`) sets it on the scoped
  context right before `Migrate()`; regular queries keep Npgsql's 30 s default. Without it a
  `CREATE INDEX CONCURRENTLY` on a large table is cancelled by the client and Postgres keeps an
  **invalid** index behind, which `IF NOT EXISTS` then skips on every later run. Identity
  migrates separately (`IdentityApplicationBuilderExtensions.cs`) and does not get this timeout.
- EF Core 8 takes no migration lock. Several instances starting at once run the same migration
  in parallel, so roll deployments one instance at a time.
- `AddSqlDatabase` sets `Npgsql.EnableLegacyTimestampBehavior`: a C# `DateTime` maps to
  `timestamp without time zone`, a `DateTimeOffset` to `timestamp with time zone`. In LINQ,
  comparing a `DateTime` column with a `DateTimeOffset` value makes the compiler convert the
  **column**, EF emits `"Col"::timestamptz`, and Postgres can no longer use an index on it. That
  turns the query into a full table scan. Compare against `value.UtcDateTime` instead. Consumers
  model almost every date as `DateTimeOffset`, so the problem only appears on the few `DateTime`
  columns.
- All database contexts are configured in the `UseSqlServer`/`UseNpgsql` lambdas
  of `DatabaseServiceCollectionExtensions.AddSqlDatabase`. A global interceptor would have to go
  into each of them.

## CORS: any origin, no credentials

`HCore-Tenants/Providers/Impl/CorsPolicyProviderImpl` (used with `Identity:Tenants:UseCors`) allows any origin, header
and method, and **no credentials**. Any origin together with `Access-Control-Allow-Credentials: true` would let every
web site send a logged-in user's cookies to the API.

- That fits the APIs that authenticate by bearer token only: `PortalsAPI-B` and `CLAPI-C` (JWT schemes, no
  `Identity:UseIdentity`, so no Identity cookie). A token in the `Authorization` header is not a CORS credential.
- Their browser clients must **not** send `fetch(..., { credentials: 'include' })`. With `include` the browser
  rejects every response without `Allow-Credentials: true`, also a bearer call. That is why the TypeScript clients
  of PortalsAPI-B, PortalsAPI-FE and CLAPI-C no longer set it.
- The cookie-authenticated apps, `CL-Portal` and `Portals-FE-Portal`, replace this provider with their own
  `CorsPolicyProviderImpl` (exact origins plus `AllowCredentials()`). Keep it that way.
- Rollout order for a change like this: first the frontends without `include`, then the APIs without
  `AllowCredentials`. The other way round breaks every browser call of the old frontends.
- Check the live result with `curl -i -H "Origin: https://<any-host>" <api-url>`: the origin is echoed in
  `Access-Control-Allow-Origin`, and there is no `Access-Control-Allow-Credentials`.
