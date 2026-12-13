# Configuration

[← Back to the README](../README.md)

- [Two ways to configure](#two-ways-to-configure)
- [The setup assistant](#the-setup-assistant)
- [All settings](#all-settings)
- [Settings file example](#settings-file-example)
- [Which value wins](#which-value-wins)
- [What counts as incomplete](#what-counts-as-incomplete)
- [Finding chat and topic IDs by hand](#finding-chat-and-topic-ids-by-hand)

---

## Two ways to configure

| Way | Best for | Result |
|---|---|---|
| **Setup assistant** (recommended) | first installation | asks everything, checks it live and writes `appsettings.local.json` |
| **Environment variables / `.env`** | automated deployments | values are passed in at every start |

Both can be combined: the assistant writes the file, and environment variables can override
single values (see [Which value wins](#which-value-wins)).

---

## The setup assistant

The assistant opens automatically when the configuration is incomplete **or** Telegram rejects
the bot token – as long as the bot was started from a real terminal. You can also start it
explicitly:

| How the bot runs | Command |
|---|---|
| Docker Compose | `docker compose run --rm -it gitea-mirror-bot --setup` |
| Release ZIP | `GiteaMirrorBot --setup` |
| From source | `dotnet run -- --setup` (inside `src/GiteaMirrorBot`) |

### Steps

| Step | What happens |
|---|---|
| 1 — Instance name | a free label such as `Floh's repo-archive`; it appears in the welcome, status and approval messages, which helps when several bots share a group |
| 2 — Telegram token | typed masked, checked live with Telegram (`getMe`); a wrong token can be retried |
| 3 — Chats | the bot listens while you write to it from **every** chat it should know; a live table shows each chat |
| 4 — Target chat | the chat the bot posts into. Easiest: post the shown **4-digit code** into the target group or topic – the bot then knows chat **and** topic. A code posted late still counts |
| 5 — Admin chats | private chats that may approve or decline new chats |
| 6 — Gitea Mirror | URL and API key of [Gitea Mirror](https://github.com/RayLabsHQ/gitea-mirror), checked live against its API |
| 7 — New chats | ask the admins, or stay completely silent towards unknown chats (stealth mode) |
| 8 — Summary | everything is listed; nothing is written until you confirm |
| 9 — Welcome message | optional short "«instance» is ready" note into every released chat |

![First-start assistant – chat discovery](assets/screen-03-setup-assistant.png)

Aborting with Ctrl+C writes nothing.

### Start switches

| Switch | Effect |
|---|---|
| `--setup` | always runs the assistant, even with a complete configuration |
| `--no-setup` | never runs it; an incomplete configuration or a rejected token ends the start with exit code `1` |
| no switch | runs the assistant only when the configuration is incomplete **or** the token is rejected, **and** a terminal is attached |

Every start with a complete configuration checks the bot token once with Telegram. A rejected
token leads to the assistant – or, without a terminal (service, `docker compose up -d`), to a
"Bot token rejected" message and exit code `1`. If Telegram cannot be reached within 15 seconds,
the bot starts anyway and keeps retrying.

---

## All settings

The bot reads the same settings from three places. Use the column that matches how you run it.

| Setting in the file | Environment variable | In `.env` (Compose) | Required | Meaning |
|---|---|---|---|---|
| `Telegram:ApiKey` | `API_KEY` | `API_KEY` | **yes**, secret | bot token from @BotFather |
| `Telegram:GroupId` | `Telegram__GroupId` | `TELEGRAM_GROUP_ID` | **yes** | target chat (groups are negative, usually `-100…`); questions and Gitea Mirror notifications go here |
| `Gitea:BaseUrl` | `GITEA_BASE_URL` | `GITEA_BASE_URL` | **yes** | URL of [Gitea Mirror](https://github.com/RayLabsHQ/gitea-mirror) – not of Gitea itself |
| `Gitea:ApiKey` | `GITEA_API_KEY` | `GITEA_API_KEY` | **yes**, secret | [API key created in Gitea Mirror](https://gitea-mirror.raylabs.io/docs/api/), sent as the `x-api-key` header (`GITEA_TOKEN` is still accepted) |
| `Telegram:TopicId` | `Telegram__TopicId` | `TELEGRAM_TOPIC_ID` | no | forum topic in the target chat, `0` = General topic |
| `Instance:Name` | `INSTANCE_NAME` | `INSTANCE_NAME` | no | label in the bot's messages, default `GiteaMirrorBot` |
| `Telegram:AdminChatIds` | `Telegram__AdminChatIds` | `TELEGRAM_ADMIN_CHAT_IDS` | for approval | private chats that may approve new chats (comma separated) |
| `Telegram:ApprovalEnabled` | `Telegram__ApprovalEnabled` | `TELEGRAM_APPROVAL_ENABLED` | no | `true` asks the admins about unknown chats, `false` (default) ignores them silently |
| `Telegram:AllowedChatIds` | `Telegram__AllowedChatIds` | `TELEGRAM_ALLOWED_CHAT_IDS` | no | chats that may use the bot without being asked about; every approval adds to this list |
| `Telegram:DeniedChatIds` | `Telegram__DeniedChatIds` | – | no | chats an admin declined; `/forget <chat id>` removes them |
| `Http:Urls` | `Http__Urls` | – (fixed in the compose file) | no | listen address, default `http://0.0.0.0:5080` |
| `Storage:LocalConfigFile` | `Storage__LocalConfigFile` | – (the image uses `/data/appsettings.local.json`) | no | the writable settings file, default `appsettings.local.json` next to the program |
| – | – | `IMAGE_TAG` | no | which image to run, default `edge` (see [Docker](docker.md#image-tags)) |

An **empty** environment variable counts as *not set*. Docker Compose passes `${API_KEY:-}` as an
empty string, and that never hides a value stored in the settings file.

The `Gitea:` / `GITEA_` settings keep their names for compatibility, but they always describe
**Gitea Mirror** – the bot never talks to Gitea directly.

---

## Settings file example

Without Docker, copy `appsettings.example.json` to `appsettings.local.json` next to the program
and fill it in. The assistant writes the same file.

```json
{
  "Instance": { "Name": "My repo-archive" },
  "Telegram": {
	"ApiKey": "123456789:AA…",
	"GroupId": -1001234567890,
	"TopicId": 0,
	"AdminChatIds": [123456789],
	"AllowedChatIds": [-1001234567890, 123456789],
	"DeniedChatIds": [],
	"ApprovalEnabled": true
  },
  "Gitea": { "BaseUrl": "https://gitea-mirror.example.com", "ApiKey": "gm_…" },
  "Http": { "Urls": "http://0.0.0.0:5080" }
}
```

`appsettings.local.json` is ignored by Git. Released and declined chats are written into it
(`AllowedChatIds` / `DeniedChatIds`), so approvals survive a restart and can be edited by hand.
The bot never writes `appsettings.json`.

---

## Which value wins

| Setting | Order (strongest first) |
|---|---|
| `API_KEY`, `INSTANCE_NAME`, `GITEA_BASE_URL`, `GITEA_API_KEY` | environment variable → `appsettings.local.json` → `appsettings.json` |
| all other settings | `appsettings.local.json` → environment variable → `appsettings.json` |
| `AdminChatIds`, `AllowedChatIds`, `DeniedChatIds` | values from all places are combined |

So if you run the assistant, leave the token and the Gitea Mirror URL and key **empty** in `.env` (or
skip `.env` entirely) – otherwise the `.env` value replaces what the assistant saved.

---

## What counts as incomplete

The bot refuses to start (or opens the assistant) when:

- `Telegram:ApiKey`, `Gitea:BaseUrl` or `Gitea:ApiKey` is missing or blank,
- `Telegram:GroupId` is `0` or missing,
- `Http:Urls` is explicitly blank,
- `Telegram:ApprovalEnabled` is `true` but no `Telegram:AdminChatIds` are set (nobody could answer),
- the token or the Gitea Mirror key is still the placeholder from `appsettings.example.json`
  (`123456:AAA...`, `0123456789abcdef`).

The message lists every missing key together with its environment variable, and the start ends
with exit code `1`.

---

## Finding chat and topic IDs by hand

The easiest way is the assistant: run it with `--setup` and write to the bot – its live table
lists the ID of every chat, even if you then decide to configure everything by hand. A posted
4-digit code also reveals the topic.

On a running bot the IDs show up in the log:

- **Chat ID** – groups are negative, usually `-100…`. A released chat logs
  `supergroup session opened: -100… (title)`, an unknown one
  `Stealth mode: ignoring contact from chat -100…` (or an approval question with the ID).
- **Topic ID** – post a GitHub link in the topic; the log line
  `Asked for confirmation: … in chat -100… / topic 42` shows it. `0` means the General topic;
  normal groups and private chats always use `0`.
