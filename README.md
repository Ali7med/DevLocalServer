# DevServer

A Windows desktop application that installs and runs a local web development environment:
PHP, nginx, Apache, MariaDB, MySQL, PostgreSQL, MongoDB, Garnet (for what uses Redis), phpMyAdmin, Adminer, Mailpit, Meilisearch, RustFS (for what uses Amazon S3), Node.js, Rust, Composer, WP-CLI and Git, several versions side by side, without
administrator rights for the servers.

In **English and Arabic**, with full right-to-left layout.

> **Status: early release.** The installer is on the
> [releases page](https://github.com/Ali7med/DevLocalServer/releases/latest). It is for Windows 10 and 11
> (64-bit), needs no administrator and brings all it needs with it. It is not signed with a Windows certificate yet, so
> Windows may say "unknown publisher": choose *More info*, then *Run anyway*. Where Smart App Control
> of Windows 11 is on, Windows blocks it for the same reason, without a way past. Installed copies offer
> later versions themselves. What comes next is in the [roadmap](22-COMPETITIVE_ROADMAP.md).

---

## What works today

| | |
|---|---|
| Install, update, repair and remove | PHP 7.4 to 8.6, nginx, Apache, MariaDB, MySQL, PostgreSQL, MongoDB, Garnet, phpMyAdmin, Adminer, Mailpit, Meilisearch, RustFS, Node.js, Rust with a C compiler, the Laravel CLI, WP-CLI and Composer. Every download is checked against a digest shipped with the application, and MySQL also against Oracle's signature |
| Run | PHP, the web servers and the databases run under **your own Windows account**. They keep running when the window closes, and end when you stop them or sign out. Closed in the middle of an installation or a restore, DevServer asks first |
| Language and look | Begins in the language of Windows when that is Arabic, and light or dark as Windows is, also after you change it there. Both can be chosen in Settings, and the installer speaks both languages |
| Keyboard | `Ctrl+1` to `Ctrl+9` for the menu, `Ctrl+N` for a new project, `Ctrl+O` to open a folder, `Ctrl+F` to search, `F5` to refresh, and `Enter` or `Ctrl+Enter` on a project for its page or its site. Tooltips say them, and none works while you type |
| Your settings | Anything below the dividing line in `php.ini` or `my.ini` survives a repair and an update |
| Services | Home says in one sentence whether all is well, and shows every server with its port, the projects it is for, and a button to start or stop it. One press stops all of them, and starts the last set again. Services has every installed version in full. A start that fails says why in the server's own words, with its log and, when that is what it complains about, its settings file one press away |
| Fix | Beside a failure is a button that says what would fix it: another port, a repair, starting what is missing, or installing it |
| Problems | One place for errors and logs, for `dump()`, and for a check of everything. It is marked in the menu while something is wrong. The check finds port conflicts, damaged installations, unreadable configuration, stopped services, repairs what it can, and saves a problem report |
| Update | When a newer version is published, a button appears; one click installs it. Settings says which version this is, and looks for a newer one when asked |
| Manage databases | On Services, choose a database and press Open: Adminer for PostgreSQL, MySQL and MariaDB, phpMyAdmin for the last two |
| Bring in a client's dump | On Databases, a `.sql`, `.sql.gz` or `.zip` goes into a new or an existing database, however large. What is there is saved first and put back when the import fails or is stopped. Databases are created, exported and deleted there too |
| Back up databases | Every database once a day, the last seven kept, and restored from the Databases page. A restore keeps what it replaces |
| Rescue databases | When MySQL or MariaDB does not start because its files are damaged, one press reads every database it can into new files and says what is missing. The damaged files are kept |
| Database connections | Databases shows who signs in to each server. The user and password can be changed, and a MySQL, MariaDB, PostgreSQL, MongoDB or SQL Server elsewhere can be added by its address, for backups, restores and imports |
| SQL Server | One that is on the computer already is found by itself. Services and Home start and stop it, for which Windows asks; Databases creates, backs up, restores and imports its databases (`.bak`); and a new Laravel project can use it, with the PHP extension it needs |
| Cache and queues | Garnet, by Microsoft, understands Redis commands and keeps its data. The `redis` and `mongodb` extensions of PHP are switched on in its details, and downloaded then |
| Search and files | Meilisearch gives a site search that forgives typing mistakes. RustFS keeps uploads as Amazon S3 does, on this computer |
| Share a site | One press gives a project a public address through Cloudflare, without an account, until you stop it or close DevServer |
| AI tools | Claude Code, Cursor and others can start a project, open its pages and read their errors and dumps. Settings has the line to copy. They cannot install or delete |
| Dumps | What your code passes to `dump()` and `dd()` appears on a page of DevServer, with its file and line, and the site stays as it is. Works with and without Laravel |
| Test mail | Mailpit catches what your sites send. Once it is installed, Mail in the menu starts it and opens it in the browser. PHP's `mail()` goes there by itself, and nothing reaches a real inbox |
| Set up PHP | A switch for every extension, and one for Xdebug, which is downloaded when you turn it on |
| Read logs | Your projects' own logs come first, such as Laravel's and WordPress's, then errors, requests and starts of every server, on one page with search. A stack trace is one line until you open it. New lines appear by themselves |
| Downloads | One page shows what is being downloaded, with its speed drawn live, and a table of the last 200. Each can be paused, resumed or stopped on its own, and the menu shows how far they are. The files that stayed are listed there too, and the unused ones removed with one press |
| New versions | Read from each provider (nodejs.org, php.net, nginx.org and so on), checked against the checksum or signature it publishes |
| New projects | Laravel, WordPress or Laravel for Rust in one step: its files, a database of its own, its settings and its address. The form says beforehand what will be installed for it, with versions and size, and one question covers all of it. Every page shows how far it is, and it opens when it is ready |
| Move from XAMPP or Laragon | Copies the sites and databases you choose, points Laravel and WordPress at their new database, and changes nothing in the old tool |
| Clone and run | A project from a repository says what it lacks on this computer: libraries, the settings file, its key, its database, or something to install. "Prepare it" brings them with one press, and leaves settings, keys and databases that are there alone. For Laravel, WordPress, PHP with Composer, Laravel for Rust, and Node.js with a lock file |
| Check a site | After a start DevServer asks for the first page once and says "Answers in 120 ms", or what is wrong in one sentence with the file and line. About twenty known reasons have a button beside them: start the database, switch the PHP extension on, prepare the project, make the tables, use another version. It can be turned off in Settings |
| Share an environment | `devserver.json` in the project says what it runs on. On another computer one press installs it, makes the database and prepares the project |
| Projects | Open a folder, or drop one on the window: Laravel, Laravel for Rust, WordPress, PHP, Node.js, Django, Go and static sites are recognised, given an environment made of what you have installed, started and opened. A folder that holds several offers to add them all, and one that is not ready is shown with "Prepare it" first. Name and kind can be changed afterwards. "Open in editor" opens it in VS Code, PhpStorm or Cursor. The icon beside the clock lists the latest five, says when a server ends by itself, and can keep DevServer running when its window is closed (Settings). It can start with Windows too. It opens at `http://name.localhost`, or `https://` once you turn that on in Settings, and at `name.test` too if you want. Projects can run at the same time on different PHP and Node.js versions, and each opens a terminal with its own |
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
| `DevServer.Elevation` | The one program that asks for administrator rights: for the machine-wide `PATH`, for `.test` names in the hosts file, and to start or stop an SQL Server |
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
| [`14`](14-SOLUTION_ARCHITECTURE.md) | How it is built, and every recorded decision (CR numbers), with an index at the top |
| [`15`](15-TASK_BOARD.md) | What is still open |
| [`16`](16-PROGRESS_LOG.md) | What happened and when, since 2026-12-23 |
| [`17`](17-PACKAGE_DECLARATION.md) | The package declaration format |
| [`docs/history`](docs/history/README.md) | `13`, `18` to `21`, the old task board and the older log. Comments in the code still name them |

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
