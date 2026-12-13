# GiteaMirrorBot

<p align="center">
	<a href="https://github.com/MajMcCloud/GiteaMirrorBot/releases/latest"><img src="https://img.shields.io/github/v/tag/MajMcCloud/GiteaMirrorBot?label=release" alt="release"/></a>
	<a href="https://github.com/MajMcCloud/GiteaMirrorBot/actions/workflows/docker-build.yml"><img src="https://img.shields.io/github/actions/workflow/status/MajMcCloud/GiteaMirrorBot/docker-build.yml?branch=main" alt="build"/></a>
	<a href="https://github.com/MajMcCloud/GiteaMirrorBot/pkgs/container/giteamirrorbot"><img src="https://img.shields.io/badge/ghcr.io-container-blue?logo=github" alt="container"/></a>
	<a href="https://github.com/MajMcCloud/GiteaMirrorBot/blob/main/LICENSE"><img src="https://img.shields.io/github/license/MajMcCloud/GiteaMirrorBot" alt="license"/></a>
  </p>

**A Telegram bot that backs up GitHub repositories and organizations through
[Gitea Mirror](https://github.com/RayLabsHQ/gitea-mirror).**
Post a GitHub link in your Telegram group, press a button – the bot asks Gitea Mirror to mirror it
into your Gitea and
reports back when it is done.

<p align="center"><img src="docs/assets/screen-01-save-repo.png" alt="The bot asks whether to back up a repository" width="420"/></p>

## Contents

- [What it does](#what-it-does)
- [What you need](#what-you-need)
- [Quick start with Docker](#quick-start-with-docker)
- [Using the bot](#using-the-bot)
- [Configuration](#configuration)
- [Notifications from Gitea Mirror](#notifications-from-gitea-mirror)
- [Updating](#updating)
- [Troubleshooting](#troubleshooting)
- [More documentation](#more-documentation)

---

## What it does

- **Watches your group for GitHub links** – repositories (`github.com/owner/repo`) and whole
  organizations (`github.com/owner`).
- **Asks before it does anything** – a button press starts the backup in Gitea Mirror, and the
  result
  appears in the same topic.
- **Forwards Gitea Mirror notifications** (mirror failed, mirror succeeded, new repositories)
  into the group through a small HTTP endpoint.
- **Only works where you allow it** – unknown chats are either approved by an admin or ignored.
- **Sets itself up** – a setup assistant asks for everything and checks it before saving.

---

## What you need

- **Docker** with the Compose plugin.
- A **Telegram group** (a forum group with topics works too).
- A running **[Gitea Mirror](https://github.com/RayLabsHQ/gitea-mirror)** connected to your Gitea,
  its URL and an [API key](https://gitea-mirror.raylabs.io/docs/api/) created in Gitea Mirror.
  The bot only talks to Gitea Mirror, never to Gitea itself.

---

## Quick start with Docker

### 1. Create the Telegram bot

1. Open **@BotFather** in Telegram, send `/newbot` and keep the token it gives you.
2. Send `/setprivacy` to @BotFather, choose your bot and select **Disable** – otherwise the bot
   cannot see links posted by others.
3. Add the bot to your group and make it an **admin**.

### 2. Prepare a folder

```bash
mkdir gitea-mirror-bot && cd gitea-mirror-bot
curl -fsSLO https://raw.githubusercontent.com/MajMcCloud/GiteaMirrorBot/main/docker-compose.yaml

# the bot keeps its settings here
mkdir giteamirror-state
sudo chown 1654:1654 giteamirror-state   # Linux only – the container runs as user 1654
```

### 3. Run the setup assistant

```bash
docker compose run --rm -it gitea-mirror-bot --setup
```

The assistant asks for an instance name, the bot token and the URL and API key of Gitea Mirror,
and checks
each of them live. While it listens, **write a message to the bot from every chat it should
know**, then post the shown **4-digit code** in the group (or topic) the bot should use.
Everything is saved in `giteamirror-state/`.

![Setup assistant – chat discovery](docs/assets/screen-03-setup-assistant.png)

> The Gitea Mirror URL must be reachable **from inside the container** – `localhost` would be the
> container itself. Use the host name or IP of the machine running Gitea Mirror.

### 4. Start the bot

```bash
docker compose up -d
docker compose logs -f                      # Ctrl+C leaves the log, the bot keeps running
curl --fail http://localhost:5080/health    # {"ok":true,...}
```

Post a GitHub link in your group – the bot should ask whether to back it up. 🎉

Prefer a config file over the assistant? See [Configuration](#configuration).

---

## Using the bot

Post a link such as `https://github.com/owner/repo` and choose **Backup repository** (or
**Backup organization**) or **Cancel**. The bot adds the target to Gitea Mirror, starts the mirror
job and keeps one "⏳ In progress" message up to date until the result is in.

| Command | Who | What it does |
|---|---|---|
| `/help` | everyone allowed | how to use the bot |
| `/status` | everyone allowed | target chat, Gitea Mirror URL, open questions, approval mode |
| `/chats` | admins | released and declined chats |
| `/pending` | admins | open approval questions with their IDs |
| `/approve <id>` / `/deny <id>` | admins | decide an approval question from `/pending` |
| `/forget <chat id>` | admins | remove a chat from both lists so it can ask again |

**Who may use the bot?** The target group, the admin chats and every chat an admin released.
When an unknown chat writes to the bot, it either asks the admins (**Approve** / **Deny**) or –
the default – ignores the chat silently (*stealth mode*). The assistant asks which you prefer.

Details: [How it works](docs/how-it-works.md).

---

## Configuration

The setup assistant is the easiest way. Run it again at any time to change something:

```bash
docker compose run --rm -it gitea-mirror-bot --setup
```

**Without the assistant**, put the settings into a `.env` file next to `docker-compose.yaml`:

```bash
curl -fsSL https://raw.githubusercontent.com/MajMcCloud/GiteaMirrorBot/main/.env.example -o .env
```

| Setting in `.env` | Required | Meaning |
|---|---|---|
| `API_KEY` | **yes** | bot token from @BotFather |
| `TELEGRAM_GROUP_ID` | **yes** | ID of the target group (negative, usually `-100…`) |
| `GITEA_BASE_URL` | **yes** | URL of Gitea Mirror |
| `GITEA_API_KEY` | **yes** | API key created in Gitea Mirror |
| `TELEGRAM_TOPIC_ID` | no | forum topic for the bot, `0` = General |
| `INSTANCE_NAME` | no | name shown in the bot's messages |
| `TELEGRAM_ADMIN_CHAT_IDS` | no | private chats that may approve new chats (comma separated) |
| `TELEGRAM_APPROVAL_ENABLED` | no | `true` = ask the admins about unknown chats, `false` = ignore them |
| `IMAGE_TAG` | no | image version, e.g. `latest` or `v0.5.0` (default `edge`) |

Then start with `docker compose up -d`. If something is missing, the log says exactly what.

> Using the assistant **and** a `.env`? Leave `API_KEY`, `GITEA_BASE_URL` and `GITEA_API_KEY`
> empty in `.env` – values set there replace what the assistant saved.

All settings, environment variable names and the settings file:
[docs/configuration.md](docs/configuration.md).

---

## Notifications from Gitea Mirror

Gitea Mirror can report mirror events (failed, succeeded, new repositories) to the bot, which
posts them into the target group and topic:

1. In Gitea Mirror open **Configuration → Notifications**, enable notifications and choose
   **Webhook**.
2. Set the webhook URL to `http://<your-docker-host>:5080/api/gitea/webhook`.
3. Pick the events you want and send a test notification.

See the [Gitea Mirror notification docs](https://gitea-mirror.raylabs.io/docs/notifications/) for
the available events. Anything else can post the same JSON too:

```
POST http://<your-docker-host>:5080/api/gitea/webhook
Content-Type: application/json

{ "title": "Mirror Failed: acme/website", "message": "Repository acme/website failed to mirror", "type": "sync_error" }
```

Opening `http://<your-docker-host>:5080/` in a browser shows a small status page.

> ⚠️ This endpoint has **no authentication**. Keep port 5080 inside your network and never expose
> it to the internet – see [Security of the HTTP port](docs/docker.md#security-of-the-http-port).

---

## Updating

```bash
docker compose pull
docker compose up -d
```

Settings and approved chats in `giteamirror-state/` are kept. To stay on a specific version, set
`IMAGE_TAG=v0.5.0` (or `latest` for the newest release) in `.env` – the default `edge` follows the
development branch. All tags: [docs/docker.md](docs/docker.md#image-tags).

---

## Troubleshooting

| Problem | Solution |
|---|---|
| The bot ignores links in the group | Privacy mode is still on (`/setprivacy` → **Disable** at @BotFather) or the bot is not an admin. After changing privacy, remove the bot from the group and add it again. |
| The bot does not answer in a new chat | Intended: unknown chats are ignored (stealth mode) or wait for an admin's approval. Check `/pending` in an admin chat. |
| Log says **"Configuration incomplete"** | Run the assistant (`docker compose run --rm -it gitea-mirror-bot --setup`) or fill in `.env`. |
| Log says **"Bot token rejected"** | The token is wrong or was revoked. Get it from @BotFather and run the assistant again. |
| The assistant cannot save (permission denied) | On Linux: `sudo chown 1654:1654 giteamirror-state`. |
| Backups fail with a connection error | `GITEA_BASE_URL` must point to Gitea Mirror and be reachable from the container – not `localhost`. |
| The container keeps restarting | Read the reason with `docker compose logs --tail=50`. |

---

## More documentation

| Topic | Document |
|---|---|
| All settings, the setup assistant, which value wins | [Configuration](docs/configuration.md) |
| Compose details, `docker run`, image tags, security | [Running with Docker](docs/docker.md) |
| Backup flow, approvals, Gitea Mirror API calls, HTTP endpoints | [How it works](docs/how-it-works.md) |
| Running from source, tests, release packages, code layout | [Development](docs/development.md) |

## License

See [LICENSE](LICENSE).
