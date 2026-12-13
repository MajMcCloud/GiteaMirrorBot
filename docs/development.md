# Development

[← Back to the README](../README.md)

- [Running from source](#running-from-source)
- [Tests](#tests)
- [Trying the HTTP endpoints](#trying-the-http-endpoints)
- [Release packages](#release-packages)
- [Project structure](#project-structure)

---

## Running from source

Requires the **.NET 10 SDK**.

```bash
cd src/GiteaMirrorBot
dotnet run                  # starts the assistant on its own if the configuration is incomplete
dotnet run -- --setup       # always start the assistant
dotnet run -- --selftest    # offline check of the link detection, needs no credentials
```

Start from `src/GiteaMirrorBot` (Visual Studio does this too): the settings files
(`appsettings.json`, `appsettings.local.json`) are looked up relative to the current folder.
Configuration details: [configuration.md](configuration.md).

---

## Tests

```bash
dotnet test
```

The xUnit tests in `tests/GiteaMirrorBot.Tests` are grouped into `Core/`, `Telegram/` and `Host/`.
They cover link detection, chat access and approval, the settings reader and writer, the Gitea
Mirror payloads and responses, the status message, the setup assistant's chat discovery, the startup
decision and that every Telegram form can be created from the DI container. Nothing in them talks
to Telegram or Gitea Mirror.

The CI workflow [`build-dotnet.yml`](../.github/workflows/build-dotnet.yml) builds and tests every
push and pull request to `main`.

---

## Trying the HTTP endpoints

Two request files can be sent straight from Visual Studio (right-click → "Send Request"):

| File | Target |
|---|---|
| `src/GiteaMirrorBot/gitea-mirror-api.http` | the [Gitea Mirror API](https://gitea-mirror.raylabs.io/docs/api/) – catalog, sync and mirror jobs |
| `src/GiteaMirrorBot/giteamirrorbot-api.http` | the bot's own endpoints (`/`, `/health`, `/api/gitea/webhook`) |

Paste your real API key into the variables at the top; it is deliberately not stored in the
repository.

---

## Release packages

`publish.ps1` builds the bot for all platforms and packs every build as a ZIP:

```powershell
.\publish.ps1                                        # asks for version and variant
.\publish.ps1 -Version 1.2.0 -Variant SelfContained  # non-interactive
```

| Aspect | Details |
|---|---|
| Targets | `win-x64`, `win-arm64`, `osx-x64`, `osx-arm64`, `linux-x64`, `linux-arm64` |
| Variants | `FrameworkDependent` (~1 MB, needs the .NET runtime), `SelfContained` (~45–50 MB) or `All` (default) |
| Version | format `MAJOR.MINOR.PATCH[-PreRelease]`, stamped into the assemblies |
| Output | `Publish\GiteaMirrorBot-<version>-<rid>-<variant>.zip` |
| Secrets | the real `appsettings.json` is never packed; each ZIP contains `appsettings.example.json` |

---

## Project structure

Three projects with a one-way dependency
`GiteaMirrorBot.Core` ← `GiteaMirrorBot.Telegram` ← `GiteaMirrorBot`. Core knows nothing about
Telegram, the console or ASP.NET Core. Package versions live in `Directory.Packages.props`,
shared project settings in `Directory.Build.props`.

```
src/
├─ GiteaMirrorBot.Core/                 domain logic without Telegram/console/web dependencies
│  ├─ Configuration/                    AppSettings (+ validation), SettingsReader, ConfigWriter
│  ├─ GitHub/                           GitHubLinkAnalyzer, GitHubLink
│  ├─ Gitea/                            Gitea Mirror client, catalog fallback, request/response DTOs,
│  │                                    key validator, GiteaNotification (webhook payload)
│  ├─ Chats/                            ChatGuard, ChatAccessPolicy, ChatRegistry, ChatApprovalStore
│  ├─ Mirroring/PendingRequestStore.cs  open backup questions (short callback ids)
│  └─ Common/ValidationResult.cs        valid / invalid / unreachable for the validators
├─ GiteaMirrorBot.Telegram/             everything built on TelegramBotBase
│  ├─ BotHostedService.cs               bot lifecycle and commands; forms are created through DI
│  ├─ TopicSender.cs, TelegramChat.cs   sending into the right topic, chat/topic ids of updates
│  ├─ BotTokenValidator.cs, Html.cs     getMe check, HTML escaping
│  ├─ Forms/                            StartForm (routing), group/private/admin watchers, HelpForm
│  ├─ Mirroring/                        LinkWatcher, MessageLinks, BackupService, BackupProgress
│  ├─ Chats/ChatApprovalService.cs      approval questions to the admins, first click wins
│  ├─ Notifications/NotificationRouter.cs  Gitea Mirror notification → target chat/topic
│  └─ Discovery/                        temporary bot that records chats for the assistant
└─ GiteaMirrorBot/                      host (the executable)
   ├─ Program.cs                        startup, token check, console banner
   ├─ ServiceRegistration.cs            DI wiring
   ├─ SelfTest.cs                       offline smoke test (--selftest)
   ├─ Setup/                            SetupWizard (Spectre.Console), SecretPrompt, StartupDecision
   ├─ Web/                              webhook endpoint, status page
   └─ *.http                            request files for manual testing
tests/GiteaMirrorBot.Tests/             xUnit tests (Core/, Telegram/, Host/)
docs/                                   this documentation, screenshots and planning notes
```
