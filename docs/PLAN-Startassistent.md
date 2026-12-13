# GiteaMirrorBot – First-start assistant & chat approval (v2, approved)

Status: **IMPLEMENTED** (SA-01 … SA-11). Open questions answered in §7; deviations from the
original plan are listed with each task in §5.

Reference: `PLAN-Aufgabenbeschreibung.md` (TA-01 … TA-13, already implemented).
The tasks below carry the prefix **SA-** (setup assistant).

---

## 1. Goal

On the **first start without a configuration**, an interactive console assistant walks through
the setup:

1. **Ask for the bot token** and **verify it live against Telegram** (`getMe`) – an invalid
   token reports immediately and the value can be entered again.
2. **Instance name:** a free label for this installation (e.g. `Floh's repo-archive`) that
   appears in the welcome, status and approval messages – useful when several mirror instances
   share one group.
3. **Collect chats:** the bot runs in capture mode. The user writes to it privately and/or adds
   it to a group and posts a message there. Every chat reached this way appears **immediately in
   a console table**.
4. **Selection:** from that table the **target chat** and the **admin chats** (private chats that
   may release new chats later) are chosen. The target is identified automatically when the user
   posts the displayed **4-digit code** into the desired group or forum topic – the bot then knows
   chat **and** topic without any guessing.
5. **Ask for the Gitea data** and **verify the API key** (`GET /api/github/repositories` → 401 = wrong).
6. **Choose the approval behaviour** (ask the admins **on** = interactive, **off** = stealth mode).
7. **Save** into `appsettings.local.json` (git-ignored) and continue with the normal start.

On top of the setup the bot gets a **release system for new chats**:

| Setting | Behaviour when an unknown chat contacts the bot |
|---|---|
| Approval **on** | Every admin chat gets a message with ✅/❌ buttons. ❌ or no reaction → nothing. |
| Approval **off** (stealth) | **Nothing** happens – the new chat gets no answer, only a log entry. |

---

## 2. Technology decisions

| Point | Decision | Reason |
|---|---|---|
| Console UI | NuGet **`Spectre.Console`** (0.57.2) | `Panel`, `Table`, `Rule`, `FigletText`, `Status`, `SelectionPrompt`, `MultiSelectionPrompt`, `ConfirmationPrompt` |
| Assistant runs | in `Program.Main` **before** the actual host | no second bot in the same process; afterwards a normal start |
| Capture bot | its own short-lived `BotBase` with `DiscoveryForm` | the token is not part of the host configuration yet |
| Secrets | write target **`appsettings.local.json`** | already git-ignored (`*appsettings.*.json`) and already loaded automatically |
| Release list at runtime | **`appsettings.local.json`** (`Telegram:AllowedChatIds` / `Telegram:DeniedChatIds`) | the bot runs with `NoSerialization()` → form state would not survive a restart |
| Non-interactive | Docker/CI/`--no-setup` → assistant **off**, old behaviour (exit 1 on missing config) | a container must never hang on a console prompt |
| Chat gate | `ChatGuard` stays, a **`ChatAccessPolicy`** layers on top | the existing TA-13 tests stay green |

Notes from the implementation (Spectre 0.57.2 differs from older tutorials):

- there is **no `Live` class** – `AnsiConsole.Live(renderable)` returns a `LiveDisplay`
  (`AutoClear`, `Overflow`), the callback receives a `LiveDisplayContext` with `UpdateTarget`.
- `Box` is called **`BoxBorder`**, `VerticalOverflow` has no `Scroll`, and the prompts use
  **`UseConverter`** instead of `Use`.
- the package has **no `ILoggerProvider`**. That is not needed: the assistant runs before the
  host is built, so no bot logging can disturb the live table.

---

## 3. New configuration

```jsonc
{
  "Instance": {
	// NEW: label for this installation, used in the welcome/status/approval texts
	"Name": "Floh's repo-archive"
  },
  "Telegram": {
	"ApiKey": "123:ABC",
	"GroupId": -1001234567890,
	"TopicId": 0,

	// NEW: private chats that may decide over releases
	"AdminChatIds": [ 123456789 ],

	// NEW: ask about unknown chats; false = stealth mode
	"ApprovalEnabled": true
  },
  "Storage": {
	// NEW: the one writable settings file (also holds the chat ids)
	"LocalConfigFile": "appsettings.local.json"
  }
}
```

The released and declined chats are **not** a separate file: they are plain id arrays inside the
same local settings file, written by the assistant and by every approval at runtime (they can also
be set through the environment, e.g. `Telegram__AllowedChatIds=-100…,123…`):

```jsonc
{
  "Telegram": {
    "AllowedChatIds": [ -1001234567890, 123456789 ],
    "DeniedChatIds":  [ 987654321 ]
  }
}
```

**Compatibility:** `ApprovalEnabled` defaults to **`false`** → existing installations behave
exactly like before (foreign chats are ignored). Empty `AdminChatIds` ⇒ releases are impossible
(debug log entry, behaviour stays stealth).

---

## 4. Flow

### 4.1 First start (assistant)

```
dotnet run
   │
   ├─ configuration complete? ──yes──▶ normal start (banner, bot + web)
   │
   └─ no + interactive console
				│
				├─ [1] instance name (default: existing value / GiteaMirrorBot)
				├─ [2] bot token (masked input) ──▶ getMe ──✗──▶ error, ask again
				│                                     ✓ show @bot-name
				├─ [3] CHAT CAPTURE  ───────────────────────────────────────────
				│      explanation: which group/topic should receive the notifications?
				│      → easiest: post the 4-digit code (e.g. 4821) into that group/topic
				│      ┌─────────────────────────────────────────────────────────┐
				│      │ ChatId          Type        Name       First  Last msg  │  ← live table
				│      │ -1001234567890  supergroup  Dev-Team   12:03  …          │
				│      │  123456789      private     Max M.     12:03  …          │
				│      └─────────────────────────────────────────────────────────┘
				│      groups: 1   private chats: 1   (at least 1 chat of any type)
				│      [Enter] continue   [q] abort        ← Enter only once that is met
				│
				├─ [4] target chat: code match is offered for confirmation, otherwise
				│      SelectionPrompt from the list; topic only for groups (code topic / last topic /
				│      ask) – a private target chat never gets a topic
				├─ [5] admin chats (MultiSelectionPrompt from the private chats)
				├─ [6] released chats (MultiSelectionPrompt over every found chat)
				├─ [7] "ask before a new chat may use the bot?" yes/no  (no = stealth)
				├─ [8] Gitea: BaseUrl + ApiKey ──▶ GET /api/github/repositories ──✗──▶ error, ask again
				├─ [9] Http:Urls (default http://0.0.0.0:5080)
				└─ [10] summary (Panel) ──▶ appsettings.local.json (incl. Telegram:AllowedChatIds)
														  ──▶ normal start
```

### 4.2 Runtime – a new chat contacts the bot

```
message from chat X (not the group, not an admin chat, not released)
				│
				├─ ApprovalEnabled = false ─▶ do nothing (STEALTH), only a log entry
				│
				└─ ApprovalEnabled = true
						  ├─ an open request for X exists  ─▶ send nothing new
						  ├─ X was already declined        ─▶ send nothing (cooldown)
						  └─ otherwise: ask ALL admin chats
							   "A new chat wants to use the bot <instance>: Dev-Team (-100…, supergroup)"
							   [ ✅ Approve ]  [ ❌ Deny ]
										│
										├─ ✅ → Telegram:AllowedChatIds in appsettings.local.json, every copy is edited,
										│       the new chat gets a short welcome message (with instance name)
										└─ ❌ → Telegram:DeniedChatIds in appsettings.local.json, every copy is edited,
														the new chat gets NOTHING
```

---

## 5. Tasks

### SA-01 – package & console basis ✅
- `PackageReference Spectre.Console` (0.57.2) in `GiteaMirrorBot.csproj`.
- Startup banner replaced by a Spectre `Panel` (now also shows instance name, topic and
  approval state).
- The planned log redirection is **not needed**: the assistant finishes before the host and its
  loggers are created, so nothing can write into the live table.

### SA-02 – configuration model ✅
- `InstanceSettings.Name` (env `INSTANCE_NAME`), `TelegramSettings.AdminChatIds`,
  `TelegramSettings.ApprovalEnabled` (default `false`), `StorageSettings.LocalConfigFile`.
- `ServiceRegistration.ReadSettings`: reads all keys, `Telegram__AdminChatIds` also works
  comma separated as an environment variable; `appsettings.example.json` and `.env.example`
  extended.
- `AppSettings.TryValidate`: `AdminChatIds` is required when `ApprovalEnabled` is on.

### SA-03 – release storage ✅
- `Services/ChatRegistry.cs`: approved/denied chat ids inside the local settings file, read and
  written through `ConfigWriter.Load`/`Save` (atomic: temp file + `File.Move(overwrite)`); seeded
  from `Telegram:AllowedChatIds` / `Telegram:DeniedChatIds`, and a declined id always wins.
  `IsApproved`, `IsDenied`, `DeniedAt`, `Approve`, `Deny`, `Forget`, `IsConfigured`, `Note`.
- `Telegram/ChatAccessPolicy.cs`: decides `AllowedGroup | AdminChat | ApprovedChat |
  DeniedChat | UnknownChat | NotConfigured | Unknown` – pure logic, easy to test.
- `ChatGuard` unchanged (TA-13), the policy builds on top of it.

### SA-04 – approval requests ✅
- `Services/ChatApprovalStore.cs`: open requests (short id like `PendingRequestStore`),
  dedupe per chat, timeout (30 min), `Prune`.
- `Services/ChatApprovalService.cs`: question to the admin chats via `TopicSender`, callback
  prefixes `chatok:` / `chatno:` (≤ 64 bytes), evaluation, persistence, welcome message after
  an approval.
- Question goes to **all** admin chats, the first reaction wins, the other copies are edited to
  "approved/denied (by admin chat …)".

### SA-05 – Telegram forms ✅
- `Forms/GroupWatchForm.cs` reduced to a thin form; the link logic lives in
  `Services/LinkWatcher.cs` now (used by group, private and admin sessions).
- `Forms/PrivateWatchForm.cs` – watcher for released private chats.
- `Forms/AdminForm.cs` – admin session: watcher **and** the ✅/❌ buttons.
- `Forms/ApprovalCallbacks.cs` – shared callback handling for the approve/deny buttons.
- `Forms/StartForm.cs` rewired: admin chat → `AdminForm`, released/configured chat →
  `PrivateWatchForm` or `GroupWatchForm`, declined → silent, unknown → `ChatApprovalService`
  (or stealth).
- **Pitfall:** TelegramBotBase calls `Load` for every message, and `SplitterForm.Load` is the only
  place that dispatches to `Open`/`OpenGroup`/… – an override of `Load` that does not call
  `base.Load` leaves the whole router dead and every chat in the approval flow. Covered by
  `StartFormRoutingTests`.
- **Pitfall:** the same `Load` also receives button presses and bot commands. `MessageResult.Command`
  is just the message text, so testing it alone drops every ordinary message – released private
  chats were never scanned for links. All forms now share `Forms/FormGuards.IsButtonOrCommand`
  (`IsAction` or `IsBotCommand`), covered by `FormGuardTests`.
- `BotHostedService`: policy/approval services wired in, `/status` shows the approval state,
  new admin commands `/chats`, `/pending`, `/approve`, `/deny`, `/forget`.
- **Deviation:** the capture form is not part of the runtime forms – it lives in `Setup/`
  (see SA-07), so the runtime router never sees the capture mode.

### SA-06 – credential validation ✅
- `Telegram/BotTokenValidator.cs`: formal check (`\d{6,13}:[A-Za-z0-9_-]{30,}`) + `GetMe()`;
  distinguishes 401 (wrong token) from network problems (`IsTransient`).
- `Gitea/GiteaKeyValidator.cs`: `GET {base}/api/github/repositories?limit=1` →
  `200` ok, `401/403` wrong key, `404` plugin/base-URL hint, everything else unreachable.
- **Deviation:** the validator is a separate class instead of `GiteaApiClient.TryValidateAsync`,
  so the API client stays free of setup concerns.

### SA-07 – chat capture ✅
- `Setup/ChatDiscovery.cs`: builds a short-lived bot (`WithStartForm<DiscoveryForm>`,
  `NoProxy(throwPendingUpdates: true)`, no commands, no serialization), collects
  `DiscoveredChat { ChatId, Type, Title, Username, FirstSeenUtc, ThreadId, CodeMatched }`,
  raises `ChatSeen`, then `StopAsync()`.
- Titles/usernames come from `Message.Chat` / `Message.From`.
- `Setup/DiscoveryForm.cs` only forwards messages to the recorder (no answers, so the chats
  stay quiet).

### SA-07b – 4-digit setup code ✅ (added later)
- `Setup/SetupCode.cs`: random code 1000–9999, `IsMatch(text, code)` looks for a standalone
  4-digit number in the message.
- Shown in the capture step with an explanation of **which group/topic** should receive the
  notifications. The chat that posted the code is offered as the target and its
  `message_thread_id` becomes `Telegram:TopicId` – no manual chat-id/topic-id reading needed.
- A **private chat never gets a topic id** – the topic question only appears for groups. A **normal
  group** and the **General topic** are both `0`, and once the code has been posted nothing is asked
  at all: the topic of the code message is taken (`0` when it was written outside a forum topic).
- Honoured **only while the assistant runs**, never in normal operation.
- The listener stays up **until the target chat has been chosen**, so a code posted late is still
  recognised – in the target question and in the topic question (a short wait loop picks it up
  before falling back to typing the topic id). Enter/`q` leaves the wait, the code itself answers
  immediately.

### SA-08 – console assistant (Spectre.Console) ✅
- `Setup/SetupWizard.cs` – the steps from §4.1, live table via `AnsiConsole.Live`,
  `Status` for the network checks, summary `Panel` before anything is written.
- The assistant also asks which of the found chats may use the bot right away; those ids go into
  `Telegram:AllowedChatIds` (the target chat and the admin chats are always included, ids from an
  earlier run are kept).
- `Setup/SecretPrompt.cs` – masked input (`Console.ReadKey(true)`, fallback to `ReadLine` when
  input is redirected).
- `Setup/ConfigWriter.cs` – merges the values into the existing JSON and writes
  `appsettings.local.json`; **never** overwrites `appsettings.json` (guarded), removes the
  legacy `Gitea:Token` key.
- After the file is written, every released chat gets a **welcome message** ("… is ready", sent
  silently and in HTML through the still-running discovery bot, so no second long-lived poller).
  The step can be skipped, and a chat that cannot be reached only shortens the "N of M reached" line.
- Every step header starts with two empty lines (`WriteRule`) so the sections stay readable.
- Abort (`q` / Ctrl+C) → clean message, nothing half-finished is saved.

### SA-09 – wire up the start ✅
- `Program.Main`: `--setup` (force), `--no-setup` (suppress); auto-detection through
  `Console.IsInputRedirected` plus an incomplete configuration.
- After the assistant the configuration is **reloaded** and validated normally.
- `--selftest` untouched.

### SA-10 – tests (`GiteaMirrorBot.Tests`) ✅
- `ChatAccessPolicyTests`: target group, admin, released, declined, unknown, not configured.
- `ChatRegistryTests`: persistence roundtrip, approve/deny, restart, broken state file.
- `ChatApprovalStoreTests` + `ChatApprovalServiceTests`: dedupe per chat, timeout/prune,
  stealth mode, only admins may decide, second click, expiry.
- `ConfigWriterTests`: roundtrip, existing keys survive, refuses `appsettings.json`.
- `ServiceRegistrationTests`: new keys (array and comma separated), env defaults,
  `ApprovalEnabled` default `false`, DI resolution of the new services.

### SA-11 – documentation ✅
- `README.md`: "First-start assistant", "Which chats may use the bot", "New chats: approval or
  stealth mode", configuration table, command table, project structure.
- `appsettings.example.json`, `.env.example`, `docker-compose.yaml` (+ writable `/data` volume
  in the `Dockerfile` for `appsettings.local.json`).
- All user-facing texts (bot messages **and** documentation) are **English**.

### SA-12 – starting with an empty `.env` (follow-up)
- `docker-compose.yaml` drops the `${VAR:?…}` guards: an empty or missing `.env` lets the container
  start and the bot itself says what is missing (checked with `docker compose config`).
- `ServiceRegistration.ReadEnv`: an **empty** environment variable counts as "not set". Compose
  passes `${API_KEY:-}` as an empty string, which used to hide the token that the assistant had
  written into `appsettings.local.json`.
- `Program.WriteConfigurationFailure`: without a console (service or `docker compose up`) a panel
  lists the missing keys and the two ways forward – `docker compose run --rm -it gitea-mirror-bot
  --setup` (the assistant writes into the `giteamirror-state` volume) or a filled-in `.env` /
  `appsettings.local.json`. The container wording is selected through `DOTNET_RUNNING_IN_CONTAINER`.
- **Why the assistant does not simply ask there:** `up -d` has no terminal, a prompt would hang
  forever, so `ShouldRunSetup` still requires a real console. The panel now says exactly that, and
  `docker-compose.yaml` carries commented `stdin_open`/`tty` lines for a foreground first start.
- Tests: `ReadEnv_Treats_Blank_Values_As_Unset`,
  `An_Empty_Environment_Variable_Keeps_The_Value_From_The_Settings_File`.

---

## 6. Order

1. SA-01/02 (package, configuration model) → build green
2. SA-03/04 (policy + approval, pure logic, testable)
3. SA-05 (forms/routing) → the bot behaves correctly
4. SA-06 (validation)
5. SA-07/07b/08 (capture + console UI)
6. SA-09 (wire up the start)
7. SA-10/11 (tests, documentation)

---

## 7. Decisions (answered)

| # | Question | Decision |
|---|---|---|
| **SA-O-1** | "enough chats" = which minimum? | **at least 1 chat of any type** – after that `[Enter]` is free |
| **SA-O-2** | assistant despite an existing configuration? | **no** – only with an incomplete configuration; `--setup` forces it |
| **SA-O-3** | where does the assistant save? | `appsettings.local.json` (git-ignored); `appsettings.json` stays a template |
| **SA-O-4** | default of `ApprovalEnabled` for existing installations? | **false** = stealth = today's behaviour |
| **SA-O-5** | may the new chat notice anything at all? | **only on approval**, a short welcome message; never on denial/stealth |
| **SA-O-6** | ask all admin chats or only the first? | **all**, first reaction wins, the other copies are edited to "decided" |
| **SA-O-7** | how long does a request stay open? | 30 min, afterwards it can be asked again (declined chats stay blocked until `/forget`) |
| **SA-O-8** | `appsettings.json` contained **real secrets** and was tracked | **resolved:** the file is removed from Git and ignored; the tokens in the history still have to be **rotated** |
| **SA-O-9** | instance name (added later) | `Instance:Name` / `INSTANCE_NAME`, shown in welcome, status, help and approval texts |
| **SA-O-10** | how does the user point out the target group? (added later) | post the **4-digit code** into the group/topic; chat and topic are taken from that message, with a manual fallback |

---

## 8. Acceptance criteria

Automated (build + 150 tests):

- [x] `dotnet build` and `dotnet test` without errors.
- [x] `docker compose up` without a configuration → **no** assistant, exit 1 with the known
	  message (verified with redirected stdin: the assistant refuses and nothing is written).
- [x] Access decision, allowlist persistence, approval flow (including stealth and "only admins
	  may decide") and every new configuration key are covered by tests.
- [x] The assistant never writes `appsettings.json` (guarded in `ConfigWriter`).

Manual check with a real bot token still pending:

- [ ] Wrong bot token → clear message, no exception, input can be repeated.
- [ ] Correct bot token → the bot name (`@…`) is shown.
- [ ] Private message + group message → both appear in the console table within ~2 s without
	  restarting the assistant.
- [ ] Posting the 4-digit code in a forum topic sets chat **and** topic correctly.
- [ ] `[Enter]` only works once at least one chat was captured.
- [ ] After the assistant `appsettings.local.json` holds all values and the start runs through.
- [ ] Wrong Gitea API key → the assistant reports 401/invalid and asks again.
- [ ] Approval **on**: a new private chat → admins get the ✅/❌ message; after ✅ the chat works,
	  after ❌ it does not; both survive a restart (`appsettings.local.json`).
- [ ] Approval **off**: the new chat gets **no** answer, admins get **no** request, log entry exists.
- [ ] Existing TA-13 separation unchanged: foreign groups trigger no question.
