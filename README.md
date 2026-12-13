# GiteaMirrorBot

<p align="center">
    <a href="https://github.com/MajMcCloud/GiteaMirrorBot/releases/latest"><img src="https://img.shields.io/github/v/tag/MajMcCloud/GiteaMirrorBot?label=release" alt="release"/></a>
    <a href="https://github.com/MajMcCloud/GiteaMirrorBot/actions/workflows/docker-build.yml"><img src="https://img.shields.io/github/actions/workflow/status/MajMcCloud/GiteaMirrorBot/docker-build.yml?branch=main" alt="build"/></a>
    <a href="https://github.com/MajMcCloud/GiteaMirrorBot/pkgs/container/giteamirrorbot"><img src="https://img.shields.io/badge/ghcr.io-container-blue?logo=github" alt="container"/></a>
    <a href="https://github.com/MajMcCloud/GiteaMirrorBot/blob/main/LICENSE"><img src="https://img.shields.io/github/license/MajMcCloud/GiteaMirrorBot" alt="license"/></a>
  </p>

A Telegram bot that detects GitHub links posted in a group and, on demand, backs up a repository
or an organization through the **Gitea sync endpoints**. The application also exposes an HTTP
endpoint that lets Gitea push notifications back into the group (into the matching GitHub topic).

Everything runs in **a single process**: TelegramBotBase (long polling) + ASP.NET Core minimal API (Kestrel).

A **first-start assistant** sets the whole thing up interactively: it validates the bot token,
finds the chats that write to the bot and determines the target group and topic. Unknown chats
are either released by an admin through a button or ignored completely (**stealth mode**).

---

## 1. Setup

### 1.1 Create the Telegram bot
1. Use `/newbot` with **@BotFather** → note down the token.
2. Add the bot to the target group (ideally a **forum / topic group**).
3. So the bot reads **other people's** messages:
   - run `/setprivacy` with BotFather → **Disable**, **and**
   - grant the bot admin rights in the group (more reliable).

### 1.2 First-start assistant

Start the bot with an incomplete configuration – or with a bot token Telegram rejects – and it
opens an assistant that asks for
everything, checks it against the real APIs and writes the result to
`appsettings.local.json` next to the executable:

```bash
dotnet run --project src/GiteaMirrorBot
```

| Step | What happens |
|---|---|
| 1 — Instance name | free label for this installation (e.g. `Floh's repo-archive`); it appears in the welcome, status and approval messages, which matters when several mirror instances share a group |
| 2 — Telegram token | typed masked (`•`), verified live with `getMe`; a wrong or unreachable token can be retried |
| 3 — Chats | the bot listens while you write to it from **every** chat that belongs to it; a live table shows chat id, type, name, first-seen time and the last message |
| 4 — Target chat | the chat the bot posts its questions into. Shortest way: post the displayed **4-digit code** into that group/topic — the bot then knows the chat **and** the forum topic automatically and asks for nothing else. The listener keeps running until the target is chosen, so a code posted **late** still counts (it also answers the topic question). Topics only exist in forum groups: a **private chat**, a **normal group** and the **General topic** all get topic `0` without being asked |
| 5 — Admin chats | private chats that are allowed to approve or decline new chats |
| 6 — Gitea | base URL and API key, verified against the mirror API (`GET /api/github/repositories`) |
| 7 — New chats | ask the admins (default) or stay completely silent (stealth mode) |
| 8 — Summary | everything is listed, and nothing is written until you confirm |
| 9 — Welcome message | after saving, every released chat gets a short "«instance» is ready" note (silent, no notification sound); admins additionally get the approval status. Skippable, and an unreachable chat only shortens the "N of M reached" line |

**First-start assistant** – the chat discovery step, the table updates while you write to the bot:

![First-start assistant](docs/assets/screen-03-setup-assistant.png)

| Switch | Effect |
|---|---|
| `--setup` | always runs the assistant, even with a complete configuration |
| `--no-setup` | never runs it (use this for services and containers); an incomplete configuration or a rejected token ends the start with code `1` |
| no switch | runs only when the configuration is incomplete **or** Telegram rejects the bot token, **and** stdin is a real console |

Before deciding, every start with a complete configuration checks the bot token once with
`getMe`. A rejected token leads to the assistant (or, without a console, to a "Bot token
rejected" message and exit code `1`). If Telegram cannot be reached within 15 seconds, the bot
starts anyway – polling retries on its own.

Aborting (Ctrl+C or `q`) writes nothing. The assistant needs a console; with redirected input
it refuses to start so a service can never hang in a prompt. Such a start lists the missing keys
instead and names the command that would fix them (see
[Set everything up interactively](#set-everything-up-interactively-no-env-needed)).

### 1.3 Find the chat ID and topic ID

Only needed when you configure by hand — the assistant determines both on its own.

- The **group chat ID** is negative, usually `-100…`. You can read it in the bot's log
  (`Group session opened: …`) or via `/status`.
- The **topic ID** (`message_thread_id`) of the GitHub topic: also visible in the log
  (`… / topic 42 …`). `0` or omitted = the General topic.

### 1.4 Configuration

`appsettings.json` is **not** part of the repository (it holds credentials). Use one of:

1. the assistant above → `appsettings.local.json`,
2. a copy of `appsettings.example.json`, or
3. environment variables — they always win over the files.

An **empty** environment variable counts as *not set* (docker compose passes `${API_KEY:-}` as an
empty string), so it never hides a value that is already stored in the settings file.

```json
{
  "Instance": { "Name": "My repo-archive" },
  "Telegram": {
    "ApiKey": "123:ABC",
    "GroupId": -1001234567890,
    "TopicId": 0,
    "AdminChatIds": [123456789],
    "AllowedChatIds": [-1001234567890, 123456789],
    "DeniedChatIds": [],
    "ApprovalEnabled": true
  },
  "Gitea":    { "BaseUrl": "https://gitea.example.com", "ApiKey": "…" },
  "Http":     { "Urls": "http://0.0.0.0:5080" },
  "Storage":  { "LocalConfigFile": "appsettings.local.json" }
}
```

| Key | Environment variable | Required | Meaning |
|---|---|---|---|
| `Instance:Name` | `INSTANCE_NAME` | no | label in the welcome, status and approval messages (default `GiteaMirrorBot`) |
| `Telegram:ApiKey` | `API_KEY` | yes, secret | bot token from @BotFather |
| `Telegram:GroupId` | `Telegram__GroupId` | yes | target chat; the bot posts questions and Gitea notifications here |
| `Telegram:TopicId` | `Telegram__TopicId` | no | forum topic inside that chat, `0` = General topic (irrelevant for a private chat) |
| `Telegram:AdminChatIds` | `Telegram__AdminChatIds` | for approval | private chats allowed to decide over new chats (array or comma separated) |
| `Telegram:AllowedChatIds` | `Telegram__AllowedChatIds` | no | chats that may use the bot without an approval question; the assistant and every approval add ids here |
| `Telegram:DeniedChatIds` | `Telegram__DeniedChatIds` | no | chats an admin declined; they stay blocked until `/forget` removes the id |
| `Telegram:ApprovalEnabled` | `Telegram__ApprovalEnabled` | no | `false` (default) = stealth mode, unknown chats get no answer |
| `Gitea:BaseUrl` | `GITEA_BASE_URL` | yes | Gitea instance with the gitea-mirror-api plugin |
| `Gitea:ApiKey` | `GITEA_API_KEY` | yes, secret | sent as the `x-api-key` header (`GITEA_TOKEN` is still accepted) |
| `Http:Urls` | `Http__Urls` | no | Kestrel bind addresses, default `http://0.0.0.0:5080` |
| `Storage:LocalConfigFile` | `Storage__LocalConfigFile` | no | the single writable settings file, default `appsettings.local.json` next to the binary (absolute paths allowed) |

Private overrides without touching `appsettings.json`: `appsettings.local.json`
(loaded automatically when present, ignored by Git). The assistant **and** the approval flow write
into that one file: released and declined chat ids are kept there as `Telegram:AllowedChatIds`
and `Telegram:DeniedChatIds`, so a decision survives a restart and can be edited by hand.

If required values are missing or blank, startup prints all missing settings to standard error
and exits with code `1`, without throwing a validation exception. The message includes the
configuration keys, corresponding environment variables, and the template file location.
Required values are `Telegram:ApiKey`, a nonzero `Telegram:GroupId`, `Gitea:BaseUrl`, and
`Gitea:ApiKey`. `Http:Urls` has a default but must not be explicitly blank.
`Telegram:TopicId` is optional (`0` = General topic) and unused when `Telegram:GroupId` is a
private chat. Enabling `Telegram:ApprovalEnabled`
without any `Telegram:AdminChatIds` also counts as incomplete, because the question could
never be answered. So does an unchanged copy of `appsettings.example.json`: its placeholder keys
(`123456:AAA...`, `0123456789abcdef`) count as not set.

---

## 2. Running the bot

```bash
dotnet run --project src/GiteaMirrorBot
```

Output on startup:

```
╭──────────────────────────── Floh's repo-archive ─────────────────────────────╮
│ Gitea webhook endpoint : http://0.0.0.0:5080/api/gitea/webhook               │
│ Status page            : http://0.0.0.0:5080/                                │
│ Health check           : http://0.0.0.0:5080/health                         │
│ Gitea base URL         : https://gitea.example.com                          │
│ Gitea API key          : set (header x-api-key)                             │
│ Target chat            : -1001234567890 (topic 42)                          │
│ New chats              : on, 2 admin chat(s)                                │
╰─────────────────────────────────────────────────────────────────────────────╯
```

Bot commands:

| Command | Who | Purpose |
|---|---|---|
| `/start` | everyone allowed | short usage description |
| `/help` | everyone allowed | command list, includes the instance name |
| `/status` | everyone allowed | endpoint, chat id, topic, approval state |
| `/chats` | admin | approved and declined chats |
| `/pending` | admin | open approval questions |
| `/approve <chat id>` | admin | release a chat without the button |
| `/deny <chat id>` | admin | block a chat |
| `/forget <chat id>` | admin | drop a chat from both lists, so it can ask again |

---

### 2.1 Docker and GHCR

The repository includes the `Dockerfile`, `.dockerignore`, and
`.github/workflows/docker-build.yml` used by this setup.

The container uses Microsoft's official .NET 10 SDK for building and the
ASP.NET Core 10 runtime for running the bot and its HTTP endpoint.
It runs as a non-root user.

Local `appsettings*.json` files are excluded from the Docker build context.
Configure the container at runtime; never bake credentials into the image.

#### Build and publication

The workflow verifies pull requests without publishing images or logging into GHCR.
Successful builds from `main` and version tags publish images for
`linux/amd64` and `linux/arm64` to:

    ghcr.io/majmccloud/giteamirrorbot

Weekly rebuilds refresh the base images. The workflow can also be triggered
manually on `main`. Trivy reports fixable critical/high vulnerabilities in the
job summary; findings are informational and do not block publication.

| Image tag | Meaning |
|---|---|
| `edge` | Latest build from `main` |
| `sha-<short-sha>` | Build identified by its Git commit |
| `v1.2.3` | Release built from the Git tag `v1.2.3` |
| `latest` | Most recently published stable release, not `main` |
| `v1.2.3-rc.1` | Prerelease; does not update `latest` |

#### GitHub Actions credentials

No custom repository secrets or variables are required.

GitHub automatically supplies `GITHUB_TOKEN`. The publish job requests
`contents: read` and `packages: write`.

Enable GitHub Actions in the repository. If the GHCR package already exists,
grant this repository Actions access in the package settings.

Docker Hub credentials, a personal access token for publishing, and Telegram
or Gitea credentials are not required during the build.

#### Runtime configuration

Create a private `bot.env` file outside the repository:

```dotenv
API_KEY=replace-with-your-BotFather-token
Telegram__GroupId=-1001234567890
Telegram__TopicId=0
INSTANCE_NAME=My repo-archive
Telegram__AdminChatIds=123456789,987654321
Telegram__AllowedChatIds=-1001234567890,123456789
Telegram__ApprovalEnabled=true
GITEA_BASE_URL=https://gitea-mirror.example.com
GITEA_API_KEY=replace-with-your-gitea-mirror-api-key
Http__Urls=http://0.0.0.0:5080
```

| Variable | Required | Description |
|---|---|---|
| `API_KEY` | Yes, secret | Telegram bot token from BotFather |
| `Telegram__GroupId` | Yes | Target group's negative chat ID |
| `GITEA_BASE_URL` | Yes | URL of the Gitea mirror service |
| `GITEA_API_KEY` | Yes, secret | Mirror service API key, sent as `x-api-key` |
| `Telegram__TopicId` | No | Forum topic ID; defaults to `0` (General) |
| `Telegram__AdminChatIds` | No | Comma separated private chat IDs allowed to approve new chats |
| `Telegram__AllowedChatIds` | No | Comma separated chat IDs that may use the bot without being approved |
| `Telegram__ApprovalEnabled` | No | `true` asks the admins, `false` (default) stays silent |
| `INSTANCE_NAME` | No | Label used in the welcome, status and approval messages |
| `Http__Urls` | No | Bind address; defaults to `http://0.0.0.0:5080` |
| `Storage__LocalConfigFile` | No | Writable settings file; the image defaults it to `/data/appsettings.local.json` |

The Gitea API key must belong to the service implementing the `/api/sync/*`
and `/api/job/*` endpoints. It is not a GHCR token.

Do not commit `bot.env` or pass secrets as Docker build arguments.

#### Run the container

```bash
docker run -d --name gitea-mirror-bot --restart unless-stopped \
  --env-file /secure/path/bot.env \
  -p 127.0.0.1:5080:5080 \
  ghcr.io/majmccloud/giteamirrorbot:edge

curl --fail http://127.0.0.1:5080/health
```

The existing webhook has **no authentication**. This example publishes the
HTTP port on host loopback only. If Gitea runs remotely, use a trusted private
network or an access-controlled reverse proxy; do not expose it publicly.

`GITEA_BASE_URL` must be reachable from inside the container.
`localhost` refers to the bot container itself, not the Docker host.

#### Pulling private GHCR images

New GHCR packages are private by default. Either make the package public
in its settings or authenticate the deployment machine:

```bash
printf '%s' "$GHCR_READ_TOKEN" |
  docker login ghcr.io --username YOUR_GITHUB_USERNAME --password-stdin
```

`GHCR_READ_TOKEN` must be a classic personal access token with `read:packages`.
The account must have access to the package. This deployment credential is
separate from the automatically supplied Actions token.

#### Configure and run with Docker Compose

Requires Docker with the Docker Compose plugin.

Copy the example environment file and replace its example values:

```bash
cp .env.example .env
```

`.env` is excluded from Git. Compose reads these values and passes the
application settings to the container. Nothing is enforced by Compose: an empty
value simply counts as *not set*, the container still starts and its log lists
exactly which keys are missing (a value from the settings file is not overwritten
by an empty environment variable):

| Variable | Required | Description |
|---|---|---|
| `API_KEY` | Yes, secret | Telegram bot token from BotFather |
| `TELEGRAM_GROUP_ID` | Yes | Target group's negative chat ID |
| `GITEA_BASE_URL` | Yes | URL of the Gitea mirror service |
| `GITEA_API_KEY` | Yes, secret | Mirror service API key, sent as `x-api-key` |
| `TELEGRAM_TOPIC_ID` | No | Forum topic ID; defaults to `0` (General) |
| `TELEGRAM_ADMIN_CHAT_IDS` | No | Comma separated private chat IDs allowed to approve new chats |
| `TELEGRAM_ALLOWED_CHAT_IDS` | No | Comma separated chat IDs that may use the bot without being approved |
| `TELEGRAM_APPROVAL_ENABLED` | No | `true` asks the admins, `false` (default) stays silent |
| `INSTANCE_NAME` | No | Label used in the welcome, status and approval messages |
| `IMAGE_TAG` | No | Image tag; defaults to `edge` |

Released and declined chats are stored in `/data/appsettings.local.json` and kept in the named
volume `giteamirror-state`, so an approval survives a container restart.

#### Set everything up interactively (no `.env` needed)

The first-start assistant also runs inside the container. It writes its result into the
`giteamirror-state` volume, which the normal service reads on its next start:

```bash
docker compose run --rm -it gitea-mirror-bot --setup
```

Environment variables from `.env` still win over the file, so a value that is set there is
not asked for again.

`docker compose up -d` (and `up` without `-it`) has **no terminal** — nobody could answer a
question, so the assistant deliberately does not start there: the bot only lists the missing
keys and exits. To let the assistant ask inside the main service instead, enable the commented
`stdin_open`/`tty` lines in `docker-compose.yaml` and run `docker compose up` in the foreground.

The Gitea API key must belong to the service implementing the `/api/sync/*`
and `/api/job/*` endpoints. It is not a GHCR token.

Do not commit `.env` or pass secrets as Docker build arguments.

Start the bot and check its health endpoint:

```bash
docker compose pull
docker compose up -d
docker compose logs --tail=100
curl --fail http://127.0.0.1:5080/health
```

Stop the bot with `docker compose down`.

The webhook has **no authentication**. The Compose file publishes port 5080
on host loopback only. For remote access, use a trusted private network or
an access-controlled reverse proxy; do not expose it publicly.

`GITEA_BASE_URL` must be reachable from inside the container.
`localhost` refers to the bot container itself, not the Docker host.

The default image tag is `edge`. Set `IMAGE_TAG` to a published release tag
to deploy a specific version. Private GHCR images require authentication
with `docker login ghcr.io` before pulling.

---

#### Build locally

Build and run the offline self-test without bot credentials:

```bash
docker build -t gitea-mirror-bot .
docker run --rm gitea-mirror-bot --selftest
```

---

## 3. Flow inside the group

1. Someone posts `https://github.com/owner/repo` (paths like `/issues/3`, `/tree/main/…` are recognised too).
2. The bot replies **in the same topic** with the detected type and two buttons:
   `Backup repository` / `Backup organization` and `Cancel`.
3. **Cancel** → the bot's message is deleted, nothing else happens.
4. **Backup** → `POST {Gitea:BaseUrl}/api/sync/repository` or `/api/sync/organization`,
   then the question is deleted and the result is reported in the same topic.

Duplicate questions for the same link in the same group are suppressed while the question is still open.

### Screenshots

> **Note:** the screenshots below currently show a **German UI** – the texts were
> probably machine-translated when the pictures were taken. The current code sends
> English strings: the question is "Back up this Repository/Organization through
> Gitea?" with the buttons "Backup repository" / "Backup organization" and "Cancel".

**Repository** – the bot detected a repository link and asks whether to queue the backup:

![Backup a repository](docs/assets/screen-01-save-repo.png)

**Organization** – the whole organization including all of its repositories
(`/api/sync/organization` followed by `/api/job/mirror-org`):

![Backup an organization](docs/assets/screen-02-save-orga.png)

### Which chats may use the bot

Telegram delivers updates for **every** chat the bot is a member of, so
`src/GiteaMirrorBot.Core/Chats/ChatAccessPolicy.cs` decides at every entry point (`StartForm`, the watcher forms,
the callbacks and the commands) what is allowed:

| Access | How it is reached | Behaviour |
|---|---|---|
| `AdminChat` | listed in `Telegram:AdminChatIds` | full access, receives the approval questions and the admin commands |
| `ApprovedChat` | released by an admin or listed in `Telegram:AllowedChatIds` | full access |
| `AllowedGroup` | equals `Telegram:GroupId` | full access (the classic setup) |
| `DeniedChat` | declined by an admin | silently ignored |
| `UnknownChat` | nothing configured for this chat | the approval flow below decides |
| `NotConfigured` | neither `GroupId` nor `AdminChatIds` set | the bot deliberately does nothing anywhere |

`src/GiteaMirrorBot.Core/Chats/ChatGuard.cs` still guards the configured group itself. In addition, a callback must
come from the same chat the question was posted in – a forwarded question message in another
group therefore never triggers a backup.

### New chats: approval or stealth mode

An unknown chat contacts the bot (any message, not only `/start`):

1. `Telegram:ApprovalEnabled = false` → **stealth mode**: the bot ignores the chat completely,
   no answer, no hint that a bot exists.
2. `Telegram:ApprovalEnabled = true` → every admin chat receives the question *"A new chat
   wants to use the bot …"* with the chat name, type and id, plus **Approve** / **Deny** buttons.
   The unknown chat itself gets **no** answer while the question is open.
3. The **first** admin that clicks decides. All other copies of the question are edited to
   "✅ approved / ⛔ denied (by admin chat …)", so nobody else can answer. A late click on the
   original button is not possible (the buttons are gone); the answer is confirmed in the
   admin chat.
4. After an approval the released chat receives a short welcome message – the only moment it
   notices anything.

| Detail | Value |
|---|---|
| Decisions are stored in | `Telegram:AllowedChatIds` / `Telegram:DeniedChatIds` inside `appsettings.local.json`, so they survive a restart |
| One question per chat | a chatty user cannot flood the admins |
| Unanswered questions | expire after 30 minutes, afterwards the chat may try again |
| Declined chats | stay blocked; `/forget <chat id>` releases them for a new attempt |
| Chat names | only the ids are stored; after a restart `/chats` shows the name again as soon as the chat writes once |
| Admin commands | `/chats`, `/pending`, `/approve`, `/deny`, `/forget` |

### Payload sent to Gitea

Repository → `POST {Gitea:BaseUrl}/api/sync/repository`

```json
{ "owner": "octocat", "repo": "hello-world" }
```

Organization → `POST {Gitea:BaseUrl}/api/sync/organization`

```json
{ "org": "my-org" }
```

The DTOs live in `src/GiteaMirrorBot.Core/Gitea/GiteaSyncRequest.cs` (`RepositorySyncRequest`, `OrganizationSyncRequest`).
Since API v3.45.0 the optional `role` field is no longer sent – Gitea applies its own default.
The API key from `Gitea:ApiKey` is sent with every request in the **`x-api-key`** header
(header name: `GiteaApiClient.ApiKeyHeader`). If the key is missing, startup aborts with a
plain-text error.

### Immediately afterwards: the mirror job

After creating the record, the bot triggers the mirror job itself so the new repository or
organization is not merely present but actually mirrored:

Repository → `POST {Gitea:BaseUrl}/api/job/mirror-repo`

```json
{ "repositoryIds": ["9b2f..."] }
```

Organization → `POST {Gitea:BaseUrl}/api/job/mirror-org`

```json
{ "organizationIds": ["7c1a..."] }
```

The ids are taken **straight from the sync response** – Gitea returns the stored record
(`organization` / `repository` including its `id`) both on `200` and on `409 Conflict`
(`src/GiteaMirrorBot.Core/Gitea/GiteaSyncResponse.cs`, parsed by `GiteaApiClient.ParseSyncResponse`). A `409` therefore
no longer ends the flow: the existing record is simply mirrored again.

Example of a catalog record as returned by `GET {Gitea:BaseUrl}/api/github/repositories`:

```json
{
  "success": true,
  "message": "Repositories fetched successfully",
  "repositories": [
    { "id": "9b2f...", "name": "hello-world", "fullName": "octocat/hello-world",
      "owner": "octocat", "organization": null, "status": "mirrored",
      "mirroredLocation": "github-mirrors/hello-world",
      "lastMirrored": "2026-09-02T08:00:00.000Z", "errorMessage": null,
      "destinationOrg": null, "sourceProvider": "github", "isPrivate": false }
  ]
}
```

Fallback (`src/GiteaMirrorBot.Core/Gitea/GiteaCatalogService.cs`) – used only when the sync response carries no id:

| Link type | Lookup | Job |
|---|---|---|
| Repository | match on `fullName` (fallback: `owner` + `name`, case-insensitive) → `id` | `mirror-repo` |
| Organization | the `organization` id of every repository with that `owner`, must be unambiguous | `mirror-org` |

The catalog is cached for 30 s (`GiteaCatalogService.CacheLifetime`); after every sync the cache
is dropped with `Invalidate()` so a freshly created id is found immediately. If neither path
yields an id (record not in the catalog yet, `id`/`organization` empty, catalog unreachable),
the job is skipped and the answer states the reason – the record itself stays created. Any
`error` / `message` text from Gitea's JSON body is appended to the reply, so a `404` such as
"organization not found" (e.g. a user account posted instead of an org) is readable in the group.

Result in the group: `✅ Backed up`, `⚠️ Created, mirror job pending` (creation ok, job not),
`✅ Already in Gitea – mirrored`, `ℹ️ Already in Gitea, mirror job pending` or
`⚠️ Backup failed`.

### "In progress" status message

The operation consists of three to four HTTP round trips, so it can take anywhere from a few
seconds to several minutes. So the group does not just stare at an unanswered question during
that time, the bot posts a status message right after the click and **keeps editing it** –
exactly one message per operation, not one per step (`src/GiteaMirrorBot.Telegram/Mirroring/BackupProgress.cs`).

```
⏳ In progress
Target: octocat/hello-world
Type: Repository
▶ Sending request to Gitea
running for 3 s
```

When the operation finishes, the same message is replaced by the result while the completed
steps stay visible as a log:

```
⏳ In progress
Target: octocat/hello-world
Type: Repository
✅ created via /api/sync/repository
✅ repository id 9b2f… taken from the sync response
▶ triggering mirror job
running for 41 s
        ↓  (edit)
✅ Backed up
Type: Repository
GitHub: octocat/hello-world
Create (/api/sync/repository): Repository created
Mirror job (/api/job/mirror-repo): Job queued
Requested by: Anna
```

Two constants protect Telegram's edit throttle (`message is not modified`, `too many requests`):

| Constant | Value | Purpose |
|---|---|---|
| `BackupProgress.MinEditInterval` | 1.5 s | edits that follow each other faster are dropped |
| `BackupProgress.HeartbeatInterval` | 5 s | only refreshes the elapsed time when Gitea is slow to answer |

If an edit fails (message deleted, interval too short), the result is sent as a new message
instead. If the operation itself throws, `BackupService` catches it and replaces the status
message as well – otherwise the group would be stuck with a permanent "In progress".
`CancelAsync` also deletes any status message that may still be standing.

---

## 4. Gitea → Telegram (webhook)

```
POST http://<host>:5080/api/gitea/webhook
Content-Type: application/json
```

```json
{
  "title": "Sync completed",
  "message": "Repository owner/repo was mirrored.",
  "type": "repository",
  "timestamp": "2024-05-01T12:34:56Z"
}
```

Response: `200 { "ok": true }`. The notification is forwarded to `Telegram:GroupId` and to the
topic `Telegram:TopicId` (0 = General). No authentication – intended for local execution.

`GET /health` → `{"ok":true,"time":"…"}`.

`GET /` → "Gitea Mirror Bot is running": a small page in the browser (instance name, uptime,
target chat, released chats, approval mode) and the same values as JSON for every other client,
e.g. `curl -H "Accept: application/json" http://127.0.0.1:5080/`.

### Manual API testing with `.http` files

Two request files let you call everything straight from Visual Studio
(> right-click → "Send Request"):

| File | Target |
|---|---|
| `src/GiteaMirrorBot/gitea-mirror-api.http` | the Gitea Mirror API itself – catalog, sync, mirror jobs and the v3.45.0 error cases |
| `src/GiteaMirrorBot/giteamirrorbot-api.http` | the bot's own endpoints (`/`, `/health`, `/api/gitea/webhook`) |

The variables at the top (`@baseUrl`, `@api_key`, `@test_org`, `@test_repo`) are pre-filled with
the public test organization `Dev-DHCIP`; paste the real API key from `appsettings.local.json` –
the key is intentionally not stored in the repository.

---

## 5. Tests

```bash
dotnet test
```

199 tests cover link detection (repository vs. organization, path stubs, reserved owners,
foreign domains, duplicates, links in Telegram messages via `MessageLinks`), the chat guard (`ChatGuard`), the access decision
(`ChatAccessPolicy`), the chat allowlist and its settings file (`ChatRegistry`), the routing entry
point (`StartFormRoutingTests` – released, declined and unknown chats) and the shared form guard
(`FormGuardTests` – button presses, bot commands and ordinary messages), the approval flow
(`ChatApprovalStore`/`ChatApprovalService`, including stealth mode and "only admins may
decide"), the configuration writer (`ConfigWriter`, including the guard for
`appsettings.json`), the environment handling (`SettingsReader.ReadEnv` – a blank variable never overrides a value
from the settings file), the mirror-job payloads, id resolution from the sync response
(`GiteaSyncResponse`), the catalog fallback (`GiteaCatalogService`), the status message
(`BackupProgress`), the chat discovery of the assistant (`ChatDiscovery`), that every form can be
created from the DI container, the startup decision (`StartupDecision` – assistant, failure or
start, including a rejected token and the example placeholders) and every configuration key the
assistant added.

Offline smoke test without Telegram/Gitea:

```bash
dotnet run --project src/GiteaMirrorBot -- --selftest
```

---

## 6. Publishing

`publish.ps1` at the solution root compiles the bot for all platforms and packs
each build as a ZIP archive:

```powershell
.\publish.ps1                                        # asks for version and variant
.\publish.ps1 -Version 1.2.0 -Variant SelfContained  # non-interactive
```

| Aspect | Details |
|---|---|
| Targets | `win-x64`, `win-arm64`, `osx-x64`, `osx-arm64`, `linux-x64`, `linux-arm64` |
| Variants (`-Variant`) | `FrameworkDependent` (~1 MB, requires the .NET runtime on the target), `SelfContained` (~45–50 MB, ships the runtime) or `All` (default) — the interactive prompt also accepts `1`/`2`/`3` |
| Version | prompted if not passed, format `MAJOR.MINOR.PATCH[-PreRelease]`; stamped into the assemblies too |
| Output | `Publish\` at solution level, one ZIP per target + variant: `GiteaMirrorBot-<version>-<rid>-<variant>.zip` |
| Secrets | the real `appsettings.json` is never shipped — each package contains a copy of `appsettings.example.json` instead |

---

## 7. Project structure

The code is split into three projects with a one-way dependency
`GiteaMirrorBot.Core` ← `GiteaMirrorBot.Telegram` ← `GiteaMirrorBot`. Core knows nothing about
Telegram, Spectre.Console or ASP.NET Core; package versions live in `Directory.Packages.props`.

```
src/
├─ GiteaMirrorBot.Core/                 domain logic without Telegram/console/web dependencies
│  ├─ Configuration/AppSettings.cs      configuration + validation
│  ├─ Configuration/SettingsReader.cs   reads appsettings + environment variables (blank = unset)
│  ├─ Configuration/ConfigWriter.cs     merges the assistant result into appsettings.local.json
│  ├─ GitHub/GitHubLinkAnalyzer.cs      link detection in text, repository/organization decision
│  ├─ GitHub/GitHubLink.cs              model (kind, owner, repo, canonical URL)
│  ├─ Gitea/GiteaApiClient.cs           POST /api/sync/…, GET /api/github/repositories, POST /api/job/mirror-…
│  ├─ Gitea/GiteaKeyValidator.cs        assistant check: the API key against the mirror API
│  ├─ Gitea/GiteaSyncRequest.cs         create payloads (owner/repo, org)
│  ├─ Gitea/GiteaSyncResponse.cs        sync response DTOs (record ids on 200 and 409)
│  ├─ Gitea/GiteaJobRequest.cs          mirror-job payloads (repositoryIds, organizationIds)
│  ├─ Gitea/GitHubRepositoryEntry.cs    model for GET /api/github/repositories
│  ├─ Gitea/GiteaCatalogService.cs      GitHub link → ids for the mirror jobs (cached, fallback only)
│  ├─ Gitea/GiteaNotification.cs        webhook payload (title, message, type, timestamp)
│  ├─ Chats/ChatGuard.cs                only reacts in Telegram:GroupId (groups, callbacks, /status)
│  ├─ Chats/ChatAccessPolicy.cs         admin / approved / group / declined / unknown decision
│  ├─ Chats/ChatRegistry.cs             approved/declined chats, kept in the local settings file
│  ├─ Chats/ChatApprovalStore.cs        open approval questions (one per chat)
│  ├─ Mirroring/PendingRequestStore.cs  open backup questions (short callback ids)
│  └─ Common/ValidationResult.cs        valid / invalid / unreachable for both validators
├─ GiteaMirrorBot.Telegram/             everything built on TelegramBotBase
│  ├─ BotHostedService.cs               bot lifecycle (start/stop) + commands; forms are created through DI
│  ├─ TopicSender.cs                    always sends into the right forum topic (+ edit for status)
│  ├─ TelegramChat.cs                   chat and topic id of incoming messages and callbacks
│  ├─ Html.cs                           HTML escaping for Telegram messages
│  ├─ BotTokenValidator.cs              assistant check: getMe against the Telegram API
│  ├─ Forms/StartForm.cs                splitter form: routes every chat to the right form
│  ├─ Forms/GroupWatchForm.cs           watcher for the configured group
│  ├─ Forms/PrivateWatchForm.cs         watcher for approved private chats
│  ├─ Forms/AdminForm.cs                admin chats: watcher + approval buttons
│  ├─ Forms/ApprovalCallbacks.cs        approve/deny callback handling shared by the forms
│  ├─ Forms/HelpForm.cs                 short usage description (private chats)
│  ├─ Mirroring/LinkWatcher.cs          link detection, question and callbacks for all watchers
│  ├─ Mirroring/MessageLinks.cs         collects the links of a message (entities + text)
│  ├─ Mirroring/BackupService.cs        create → mirror job → delete question → report
│  ├─ Mirroring/BackupProgress.cs       "In progress" message kept up to date via edits
│  ├─ Chats/ChatApprovalService.cs      question to the admins, first click wins, stealth mode
│  ├─ Notifications/NotificationRouter.cs  Gitea notification → group/topic
│  ├─ Discovery/ChatDiscovery.cs        temporary bot that records chats while the assistant runs
│  ├─ Discovery/DiscoveryForm.cs        form that only forwards messages to the recorder
│  ├─ Discovery/DiscoveredChat.cs       one chat found during setup
│  └─ Discovery/SetupCode.cs            4-digit code identifying the target chat/topic
└─ GiteaMirrorBot/                      host (executable)
   ├─ Program.cs                        host, first-start assistant trigger, console banner
   ├─ ServiceRegistration.cs            DI wiring
   ├─ SelfTest.cs                       offline smoke test of link detection
   ├─ Setup/SetupWizard.cs              first-start assistant (Spectre.Console)
   ├─ Setup/SecretPrompt.cs             masked console input for tokens and keys
   ├─ Setup/StartupDecision.cs          start, run the assistant or fail (incomplete config / rejected token)
   ├─ Web/GiteaWebhookEndpoint.cs       minimal API endpoints
   ├─ Web/StatusPage.cs                 GET / – "the bot is running" (HTML/JSON)
   ├─ gitea-mirror-api.http             manual test harness for the Gitea Mirror API
   └─ giteamirrorbot-api.http           manual test harness for the bot's own endpoints
tests/
└─ GiteaMirrorBot.Tests/                xUnit tests, grouped into Core/, Telegram/ and Host/
docs/                                   planning documents and screenshots
```

---

## 8. Notes / limitations

- Open **backup** questions live **in memory** and are gone after a restart; the buttons that
  were already sent then answer "This request is no longer open."
- **Approvals are persisted** as chat ids in `appsettings.local.json` (`Telegram:AllowedChatIds`
  / `Telegram:DeniedChatIds`). Open approval questions are not: after a
  restart an unknown chat simply asks again.
- The assistant only writes `appsettings.local.json`; the versioned `appsettings.json` is
  excluded from Git and is never written by the bot.
- `UseSingleThread` preserves the order of the group messages; the Gitea operation deliberately
  runs asynchronously so the group is never blocked.
- The bot ignores **its own** messages (no feedback loop with its own answers).
