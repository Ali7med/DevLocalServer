# DevServer

A Windows desktop application that installs and runs a local web development environment:
PHP, nginx, Apache, MariaDB, MySQL, PostgreSQL, MongoDB, Garnet (for what uses Redis), phpMyAdmin, Adminer, Mailpit, Meilisearch, RustFS (for what uses Amazon S3), Node.js, Rust, Composer, WP-CLI and Git, several versions side by side, without
administrator rights for the servers.

In **English and Arabic**, with full right-to-left layout.

> **Status: working preview, not released.** PHP, nginx and MariaDB install, run and talk to
> each other, and each project has its own address. There is no published release yet. What
> comes next is in the
> [roadmap](22-COMPETITIVE_ROADMAP.md).

---

## What works today

| | |
|---|---|
| Install, update, repair and remove | PHP 7.4 to 8.6, nginx, Apache, MariaDB, MySQL, PostgreSQL, MongoDB, Garnet, phpMyAdmin, Adminer, Mailpit, Meilisearch, RustFS, Node.js, Rust with a C compiler, the Laravel CLI, WP-CLI and Composer. Every download is checked against a digest shipped with the application, and MySQL also against Oracle's signature |
| Run | PHP, the web servers and the databases run under **your own Windows account**. They keep running when the window closes, and end when you stop them or sign out. Closed in the middle of an installation or a restore, DevServer asks first |
| Your settings | Anything below the dividing line in `php.ini` or `my.ini` survives a repair and an update |
| Services | Home shows what runs, on which port and for which projects, and starts the last set again with one press. Start and stop each one from there or from the Services page. A start that fails says why, on the service itself |
| Fix | Beside a failure is a button that says what would fix it: another port, a repair, starting what is missing, or installing it |
| Diagnose | Port conflicts, damaged installations, unreadable configuration, stopped services. Two of these can be repaired from the screen |
| Update | When a newer version is published, a button appears; one click installs it |
| Manage databases | On Services, choose a database and press Open: Adminer for PostgreSQL, MySQL and MariaDB, phpMyAdmin for the last two |
| Back up databases | Every database once a day, the last seven kept, and restored from the Databases page. A restore keeps what it replaces |
| Cache and queues | Garnet, by Microsoft, understands Redis commands and keeps its data. The `redis` and `mongodb` extensions of PHP are switched on in its details, and downloaded then |
| Search and files | Meilisearch gives a site search that forgives typing mistakes. RustFS keeps uploads as Amazon S3 does, on this computer |
| Share a site | One press gives a project a public address through Cloudflare, without an account, until you stop it or close DevServer |
| AI tools | Claude Code, Cursor and others can start a project, open its pages and read their errors and dumps. Settings has the line to copy. They cannot install or delete |
| Dumps | What your code passes to `dump()` and `dd()` appears on a page of DevServer, with its file and line, and the site stays as it is. Works with and without Laravel |
| Test mail | Mailpit catches what your sites send and shows it in the browser. PHP's `mail()` goes there by itself, and nothing reaches a real inbox |
| Set up PHP | A switch for every extension, and one for Xdebug, which is downloaded when you turn it on |
| Read logs | Errors, requests and starts of every server on one page, with search. New lines appear by themselves |
| Downloads | One page shows what is being downloaded, with its speed drawn live, and a table of the last 200. Each can be paused, resumed or stopped on its own, and the menu shows how far they are |
| New versions | Read from each provider (nodejs.org, php.net, nginx.org and so on), checked against the checksum or signature it publishes |
| New projects | Laravel, WordPress or Laravel for Rust in one step: its files, a database of its own, its settings and its address. Every page shows how far it is, and it opens when it is ready |
| Move from XAMPP or Laragon | Copies the sites and databases you choose, points Laravel and WordPress at their new database, and changes nothing in the old tool |
| Share an environment | `devserver.json` in the project says what it runs on. On another computer one press installs it, makes the database and prepares the project |
| Projects | Choose a folder: Laravel, Laravel for Rust, WordPress, PHP, Node.js, Django, Go and static sites are recognised, and given an environment made of what you have installed. It opens at `http://name.localhost`, or `https://` once you turn that on in Settings, and at `name.test` too if you want. Projects can run at the same time on different PHP and Node.js versions, and each opens a terminal with its own |
| Runs with a project | A queue worker, the scheduler, Vite or any command of your own starts and stops with its project, is started again after a crash, and has its log here |
| Node.js and other programs | Vite, Express and other Node.js projects, and programs in other languages, answer at an address of their own through nginx or Apache, with HTTPS and live reload. A program you start yourself, as in Docker, only needs its port |

**Git** can be installed but has not been proven the way the others
have. Apache's supplier keeps only its newest build, so that entry needs updating with each
Apache release.

---

## Build and run

Needs Windows 10 or 11 and the **.NET 11 SDK**.

```powershell
dotnet build
```

```powershell
dotnet test
```

```powershell
dotnet run --project src/DevServer.App
```

A clean build has **zero warnings**. GitHub builds and tests every push and pull request the same way
(`.github/workflows/build.yml`). If the build cannot copy `ServiceHost` files, a service
is still running from the last build; stop everything with:

```powershell
& "src\DevServer.App\bin\Debug\net11.0-windows\DevServer.exe" --shutdown
```

**The unit tests are not enough on their own.** They once passed while no service could start
and PHP could not be downloaded. [`tests/DevServer.EndToEnd`](tests/DevServer.EndToEnd/README.md)
installs the real programs and loads a real page. Run it before calling any change to packages
or services finished.

The installer is built from [`installer/`](installer/README.md).

---

## How it is organised

| Project | Responsibility |
|---|---|
| `DevServer.Core` | Concepts, module contracts and workflows. Depends on nothing and names no specific tool |
| `DevServer.Packages` | Reads the package declarations and turns them into generic steps. No I/O |
| `DevServer.Infrastructure` | Everything outside the process: files, SQLite, downloads, processes |
| `DevServer.App` | The WPF screens, and the only place that wires the parts together |
| `DevServer.ServiceHost` | Runs one server program, watches it and stops it properly |
| `DevServer.Mcp` | What AI tools start to look after the projects |
| `DevServer.Elevation` | The one program that asks for administrator rights, for the machine-wide `PATH` only |
| `DevServer.Tests` | Unit and architecture tests |
| `DevServer.EndToEnd` | The real run described above |

Dependencies point inward only, and tests enforce it. **Supporting a new tool is a JSON file**
in `src/DevServer.App/Content/Declarations`, not a code change; the format is
[`17`](17-PACKAGE_DECLARATION.md).

---

## Where your data lives

| What | Location |
|---|---|
| Application settings | `%APPDATA%\DevServer\settings.json` |
| Installed packages | `%LOCALAPPDATA%\DevServer\packages\` |
| Databases | `%LOCALAPPDATA%\DevServer\data\` |
| Service registrations | `%LOCALAPPDATA%\DevServer\services\` |
| Logs, with one per service under `services\` | `%LOCALAPPDATA%\DevServer\logs\` |
| Downloads | `%LOCALAPPDATA%\DevServer\cache\` |

Uninstalling DevServer leaves all of this in place. The databases' `root` user has no password and
accepts connections from this computer only: right for development, never for a public server.

---

## Documents

`00` to `12` are the specification, and [`00`](00-ARCHITECTURE_RULES.md) wins over everything.
The ones used most:

| | |
|---|---|
| [`22`](22-COMPETITIVE_ROADMAP.md) | What to build next, and why |
| [`14`](14-SOLUTION_ARCHITECTURE.md) | How it is built, and every recorded decision (CR numbers) |
| [`15`](15-TASK_BOARD.md) | Task board |
| [`16`](16-PROGRESS_LOG.md) | What happened and when |
| [`17`](17-PACKAGE_DECLARATION.md) | The package declaration format |

---

## Development rules

These are not style preferences. Each traces to
[`00-ARCHITECTURE_RULES.md`](00-ARCHITECTURE_RULES.md) or a specification document.

**Architecture**
- The Core never learns about a specific development tool. Support for a new tool must be
  a *data* addition, not a code change. A per-tool branch in shared code is a defect.
- Modules communicate only through contracts, and only along the edges
  [`02-SYSTEM_ARCHITECTURE.md`](02-SYSTEM_ARCHITECTURE.md) permits. A new edge is an
  architecture change and needs the document updated first.
- Dependencies point inward. No circular references at any level.

**Storage**
- Operational data in SQLite; human-editable configuration in JSON. Never both, never
  duplicated. Each datum has exactly one authoritative location.

**Presentation**
- MVVM. Code-behind wires the view and nothing else; view models reference no UI type.
- No hardcoded colours, font sizes, spacing or radii in views — every visual value comes
  from the design system. Spacing sits on a 4px grid.
- Both themes work, and the layout mirrors correctly in Arabic.
- Long operations are asynchronous, cancellable, and never block the UI thread.

**Failure handling**
- Expected outcomes travel as results; exceptions are for defects.
- No empty `catch`. A tolerable failure is logged with the reason it is tolerated.
- Users see localized messages. Paths, stack traces and internals go to the log only.
- A state-modifying operation can always describe how far it got.

**Before declaring work finished**
- `dotnet build` passes with zero warnings, and `dotnet test` passes — checked, not assumed.
