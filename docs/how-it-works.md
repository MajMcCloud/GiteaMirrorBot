# How it works

[← Back to the README](../README.md)

- [Backing up a link](#backing-up-a-link)
- [Which chats may use the bot](#which-chats-may-use-the-bot)
- [New chats: approval or stealth mode](#new-chats-approval-or-stealth-mode)
- [What the bot sends to Gitea Mirror](#what-the-bot-sends-to-gitea-mirror)
- [The "In progress" message](#the-in-progress-message)
- [HTTP endpoints](#http-endpoints)
- [Limitations](#limitations)

---

## Backing up a link

1. Someone posts a GitHub link, e.g. `https://github.com/owner/repo`. Deeper links such as
   `/issues/3` or `/tree/main/…` are recognised too; `https://github.com/owner` means the whole
   organization or account.
2. The bot answers **in the same topic** with the detected target and two buttons:
   **Backup repository** / **Backup organization** and **Cancel**.
3. **Cancel** deletes the question, nothing else happens.
4. **Backup** adds the target to Gitea Mirror, starts the mirror job right away (Gitea Mirror then
   mirrors it into your Gitea), deletes the question
   and reports the result in the same topic.

While a question for a link is open, posting the same link again in that chat asks nothing new.
The bot never reacts to its own messages.

**Repository:**

![Backup a repository](assets/screen-01-save-repo.png)

**Organization** – the organization including all of its repositories:

![Backup an organization](assets/screen-02-save-orga.png)

Possible results: `✅ Backed up`, `⚠️ Created, mirror job pending`,
`✅ Already in Gitea Mirror – mirrored`, `ℹ️ Already in Gitea Mirror, mirror job pending` or `⚠️ Backup failed`.
Error texts from Gitea Mirror (e.g. "organization not found" when a user account was posted) are
included in the answer.

---

## Which chats may use the bot

Telegram delivers updates from **every** chat the bot is a member of. The bot decides for each
message, button and command:

| Chat | How it gets there | Behaviour |
|---|---|---|
| Admin chat | listed in `Telegram:AdminChatIds` | full access, receives approval questions and the admin commands |
| Released chat | approved by an admin or listed in `Telegram:AllowedChatIds` | full access |
| Target group | equals `Telegram:GroupId` | full access |
| Declined chat | declined by an admin | silently ignored |
| Unknown chat | nothing configured | approval or stealth mode decides (below) |

If neither a target group nor admin chats are configured, the bot does nothing anywhere.

A button only works in the chat its question was posted in – a forwarded question in another
group never triggers a backup.

---

## New chats: approval or stealth mode

An unknown chat writes to the bot (any message, not only `/start`):

- **Stealth mode** (`Telegram:ApprovalEnabled = false`, the default): the bot ignores the chat
  completely – no answer, no hint that a bot exists.
- **Approval** (`Telegram:ApprovalEnabled = true`): every admin chat receives
  *"A new chat wants to use the bot …"* with name, type and ID and the buttons **Approve** /
  **Deny**. The unknown chat gets no answer while the question is open.
  - The **first** admin to click decides; all other copies are updated so nobody answers twice.
  - An approved chat receives a short welcome message.

| Detail | Behaviour |
|---|---|
| Where decisions are stored | `AllowedChatIds` / `DeniedChatIds` in `appsettings.local.json` – they survive restarts |
| Questions per chat | one at a time, so a chatty user cannot flood the admins |
| Unanswered questions | expire after 30 minutes; the chat may then ask again |
| Declined chats | stay blocked until `/forget <chat id>` |
| Without buttons | `/pending` lists open questions, `/approve <id>` and `/deny <id>` decide them |

---

## What the bot sends to Gitea Mirror

The bot uses the [Gitea Mirror API](https://gitea-mirror.raylabs.io/docs/api/); it never talks to
Gitea directly. `{Gitea:BaseUrl}` below is the URL of Gitea Mirror. Every request carries the API
key in the `x-api-key` header.

### 1. Create the record

| Link | Request | Body |
|---|---|---|
| Repository | `POST {Gitea:BaseUrl}/api/sync/repository` | `{ "owner": "octocat", "repo": "hello-world" }` |
| Organization | `POST {Gitea:BaseUrl}/api/sync/organization` | `{ "org": "my-org" }` |

### 2. Start the mirror job

| Link | Request | Body |
|---|---|---|
| Repository | `POST {Gitea:BaseUrl}/api/job/mirror-repo` | `{ "repositoryIds": ["9b2f..."] }` |
| Organization | `POST {Gitea:BaseUrl}/api/job/mirror-org` | `{ "organizationIds": ["7c1a..."] }` |

The ID comes straight from the answer of step 1. Gitea Mirror returns it on `200` and on
`409 Conflict`, so a target that already exists is simply mirrored again.

**Fallback:** if the answer contains no ID, the bot looks it up in the catalog
(`GET {Gitea:BaseUrl}/api/github/repositories`, cached for 30 seconds):

| Link | Lookup |
|---|---|
| Repository | entry whose `fullName` matches (else `owner` + `name`, case-insensitive) |
| Organization | the `organization` ID of the repositories with that `owner`; must be unambiguous |

If no ID can be found, the mirror job is skipped and the answer says why – the created record
stays.

---

## The "In progress" message

A backup takes several HTTP calls and can run from seconds to minutes. Right after the click the
bot posts **one** status message and keeps editing it:

```
⏳ In progress
Target: octocat/hello-world
Type: Repository
✅ created via /api/sync/repository
✅ repository id 9b2f… taken from the sync response
▶ triggering mirror job
running for 41 s
```

At the end the same message becomes the result:

```
✅ Backed up
Type: Repository
GitHub: octocat/hello-world
Create (/api/sync/repository): Repository created
Mirror job (/api/job/mirror-repo): Job queued
Requested by: Anna
```

Edits are sent at most every 1.5 seconds and refresh the elapsed time every 5 seconds, which
keeps the bot within Telegram's limits. If the message cannot be edited, the result is sent as a
new message.

---

## HTTP endpoints

The bot listens on port `5080`.

| Endpoint | Purpose |
|---|---|
| `POST /api/gitea/webhook` | Gitea Mirror notification → message into the target chat and topic |
| `GET /` | status page in the browser; JSON with `Accept: application/json` |
| `GET /health` | health check, `{"ok":true,"time":"…"}` |

Gitea Mirror sends these through its **Webhook** notification provider (**Configuration →
Notifications**, URL `http://<bot-host>:5080/api/gitea/webhook`); see the
[Gitea Mirror notification docs](https://gitea-mirror.raylabs.io/docs/notifications/).

Webhook body:

```json
{
  "title": "Mirror Failed: acme/website",
  "message": "Repository acme/website failed to mirror",
  "type": "sync_error",
  "timestamp": "2026-08-03T14:22:31.004Z"
}
```

Answer: `200 { "ok": true }`. The endpoint has **no authentication** – see
[Security of the HTTP port](docker.md#security-of-the-http-port).

---

## Limitations

- Open **backup** questions are kept in memory. After a restart their buttons answer
  "This request is no longer open."
- Open **approval** questions are kept in memory too; after a restart the chat simply asks again.
  Decisions that were already made are stored and survive.
- Only chat IDs are stored. After a restart `/chats` shows a chat's name again once it writes.
- Messages are processed one at a time so their order is kept; the Gitea Mirror calls run in the
  background, so the group is never blocked.
