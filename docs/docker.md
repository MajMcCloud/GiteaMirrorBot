# Running with Docker

[← Back to the README](../README.md)

The [quick start in the README](../README.md#quick-start-with-docker) covers the usual setup.
This page has the details.

- [Docker Compose in detail](#docker-compose-in-detail)
- [Plain `docker run`](#plain-docker-run)
- [Image tags](#image-tags)
- [Private images](#private-images)
- [Security of the HTTP port](#security-of-the-http-port)
- [Building the image yourself](#building-the-image-yourself)
- [How images are published](#how-images-are-published)

---

## Docker Compose in detail

The [`docker-compose.yaml`](../docker-compose.yaml) runs the image
`ghcr.io/majmccloud/giteamirrorbot` with:

| What | Value |
|---|---|
| Restart policy | `unless-stopped` |
| Port | `5080` on all interfaces of the host (`0.0.0.0:5080:5080`) |
| Settings and approvals | `./giteamirror-state` next to the compose file, mounted as `/data` |
| Settings from `.env` | optional, see [all settings](configuration.md#all-settings) |

### The state folder

The bot stores its settings file (`appsettings.local.json`) – including released and declined
chats – in `./giteamirror-state`. It survives updates and `docker compose down`.

The container runs as the unprivileged user **1654**. On Linux the folder must be writable for
that user, otherwise the assistant cannot save:

```bash
mkdir -p giteamirror-state
sudo chown 1654:1654 giteamirror-state
```

Docker Desktop on Windows and macOS does not need this step.

### Setup assistant inside the container

```bash
docker compose run --rm -it gitea-mirror-bot --setup
```

`docker compose up -d` has **no terminal**, so the assistant never starts there: the bot lists the
missing settings in its log and exits. To let the assistant ask inside the normal service
instead, enable the commented `stdin_open: true` and `tty: true` lines in `docker-compose.yaml`
and run `docker compose up` in the foreground once.

### Configuring through `.env` instead

```bash
curl -fsSL https://raw.githubusercontent.com/MajMcCloud/GiteaMirrorBot/main/.env.example -o .env
```

Fill in at least `API_KEY`, `TELEGRAM_GROUP_ID`, `GITEA_BASE_URL` and `GITEA_API_KEY`. Empty
values count as *not set*; the bot then starts and lists in its log what is missing. Never commit
`.env`.

### Useful commands

```bash
docker compose up -d            # start in the background
docker compose logs -f          # follow the log
docker compose pull && docker compose up -d   # update
docker compose down             # stop
curl --fail http://localhost:5080/health      # health check
```

### Reaching Gitea Mirror

`GITEA_BASE_URL` is the URL of [Gitea Mirror](https://github.com/RayLabsHQ/gitea-mirror) and must
be reachable **from inside the container**. `localhost` there is the
container itself, not your server – use the host name or IP of the machine running Gitea Mirror.
If both run in the same Compose project, the service name works as host name.

---

## Plain `docker run`

Without Compose, put the settings into a private file such as `bot.env` (outside any Git
repository). Plain `docker run` uses the environment variable names directly:

```dotenv
API_KEY=replace-with-your-BotFather-token
Telegram__GroupId=-1001234567890
Telegram__TopicId=0
INSTANCE_NAME=My repo-archive
Telegram__AdminChatIds=123456789
Telegram__ApprovalEnabled=true
GITEA_BASE_URL=https://gitea-mirror.example.com
GITEA_API_KEY=replace-with-your-gitea-mirror-api-key
```

```bash
mkdir -p giteamirror-state && sudo chown 1654:1654 giteamirror-state

docker run -d --name gitea-mirror-bot --restart unless-stopped \
  --env-file /secure/path/bot.env \
  -v "$PWD/giteamirror-state:/data" \
  -p 127.0.0.1:5080:5080 \
  ghcr.io/majmccloud/giteamirrorbot:latest

curl --fail http://127.0.0.1:5080/health
```

Without the `-v` mount, approvals are lost whenever the container is recreated. The assistant
works the same way: `docker run --rm -it -v "$PWD/giteamirror-state:/data" ghcr.io/majmccloud/giteamirrorbot:latest --setup`.

---

## Image tags

| Tag | Meaning |
|---|---|
| `latest` | most recent stable release – recommended |
| `v0.5.0` | a specific release, never changes |
| `edge` | latest build from `main` (the compose default) |
| `sha-<short-sha>` | the build of one Git commit |
| `v1.2.3-rc.1` | prerelease; does not move `latest` |

With Compose, choose the tag in `.env`, e.g. `IMAGE_TAG=latest`. Images exist for `linux/amd64`
and `linux/arm64`.

---

## Private images

New GHCR packages are private by default. Either make the package public in its settings or log
in on the deployment machine with a classic personal access token that has `read:packages`:

```bash
printf '%s' "$GHCR_READ_TOKEN" |
  docker login ghcr.io --username YOUR_GITHUB_USERNAME --password-stdin
```

---

## Security of the HTTP port

The webhook endpoint `POST /api/gitea/webhook` has **no authentication** – anyone who can reach
port 5080 can post messages into your group through the bot.

- The compose file publishes the port on **all** interfaces so Gitea Mirror elsewhere in your
  network can deliver its notifications. If Gitea Mirror runs on the same host, change it to `"127.0.0.1:5080:5080"`.
- Never expose the port to the internet. For remote access use a private network, a firewall rule
  or an access-controlled reverse proxy.

---

## Building the image yourself

From a clone of the repository:

```bash
docker build -t gitea-mirror-bot .
docker run --rm gitea-mirror-bot --selftest   # offline check, needs no credentials
```

The image is built with the official .NET 10 SDK and runs on the ASP.NET Core 10 runtime as a
non-root user. Local `appsettings*.json` files are excluded from the build context – configure the
container at runtime and never bake credentials into an image or pass them as build arguments.

---

## How images are published

The workflow [`.github/workflows/docker-build.yml`](../.github/workflows/docker-build.yml):

- builds pull requests and runs the self-test inside the image, without publishing,
- publishes builds of `main` and of version tags (`v*`) to `ghcr.io/majmccloud/giteamirrorbot`,
- rebuilds weekly to pick up base image updates and can be started manually,
- adds a Trivy vulnerability report to the job summary (informational, it does not block).

No repository secrets are needed: the workflow uses the automatic `GITHUB_TOKEN` with
`contents: read` and `packages: write`. If the GHCR package already exists, grant this repository
Actions access in the package settings.
