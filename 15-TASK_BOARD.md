# 15 - Open Tasks

Version: 2.0
Status: LIVE — holds only what is open

What comes next, and why, is in [`22`](22-COMPETITIVE_ROADMAP.md). What was done is in [`16`](16-PROGRESS_LOG.md). The board with
every finished task is in [`docs/history`](docs/history/15-TASK_BOARD.md); task numbers (T-…) are the same there.

Checked against the code on 2026-12-24.

---

# 1. Waiting for the owner

| Question | Holds | How it is today |
|---|---|---|
| [CR-8](14-SOLUTION_ARCHITECTURE.md#cr-8) — which Windows certificate, or none for the first release | T-604 | The installer is built and unsigned. Windows says "unknown publisher", and where Smart App Control of Windows 11 is on it blocks the installer without a way past (seen on a clean Windows 11, 2026-12-28). Signing is a prepared step of the build |
| [CR-21](14-SOLUTION_ARCHITECTURE.md#cr-21) — what a Development Profile is, and which module has it | T-311 | Nothing is built. `01` still promises it for Version 1 |
| [CR-44](14-SOLUTION_ARCHITECTURE.md#cr-44) — may the Health Manager ask the Project Manager, only to read | T-501 | Diagnostics does not look for a project that lacks a package, and says so |
| [CR-10](14-SOLUTION_ARCHITECTURE.md#cr-10) — an invalid declaration | — | Left out and reported; the other packages work |
| [CR-19](14-SOLUTION_ARCHITECTURE.md#cr-19) — a mapping library for SQLite | — | None is used |
| [CR-27](14-SOLUTION_ARCHITECTURE.md#cr-27) — may the download folder be moved | — | Refused, and the reason is given |
| [CR-38](14-SOLUTION_ARCHITECTURE.md#cr-38) — suggested ports that no document names | — | MySQL is offered 3308, for example |
| [CR-45](14-SOLUTION_ARCHITECTURE.md#cr-45) — may a copy that was found be taken over | — | Never. It is shown, and named before an install |
| Portable mode (decision 4 of [`21`](docs/history/21-FEATURE_ADOPTION_PLAN.md)) | — | Not built |
| How many diagnostic runs are kept | — | 1000, the number chosen for the operation history |

The last seven stop no work.

---

# 2. Before Version 1

| Task | What is left |
|---|---|
| T-311 Development Profiles | All of it, after CR-21. Step 3.4 of `22` |
| T-501 Diagnostics | A project says itself what it lacks (CR-96). In the check of everything the fifth kind of problem, a project that lacks a package, after CR-44. Its reason code still says that there are no projects, and has to be renamed then |
| T-601 Acceptance | One pass over all of `12` |
| T-602 Non-functional review | One pass over `11`: start time, response, memory, messages, input, protection of data |
| T-603 Accessibility | Keys, headings and field borders are done (CR-95). Left: 125% and 150%, moving to another monitor with the window open, a screen reader, and hover, focus and animations under a real mouse. Themes, Arabic and contrast were checked on every page on 2026-12-23 |
| T-604 Signing | After CR-8 |
| T-605 Clean computer | Install and run on a clean Windows 10 and a clean Windows 11, and see the uninstaller remove the trusted certificate. Under five minutes to the first working site |
| T-606 Self-update | Built (CR-52). 0.2.0 is the first release on GitHub. Left: an installed copy that updates itself from the one after it |
| T-607 Documents | Read `00` to `12`, `14` and `17` once more against the code. The history was set apart and the links are tested since 2026-12-24 |
| T-608 Release criteria | The list in `09`, at the end |
| Gates of phases 0 to 3 in `22` | None has been run. They need a clean computer, a week of real use, five other people, and ten ways to break it |
| Step 3.5 of `22` | The PHP profiler |

---

# 3. Known faults and debts

| What | Since |
|---|---|
| An update of a shared tool (Git, Composer and the like) unpacks over the old version, so files that only the old one had stay behind. The new version should be unpacked beside it and then change places ([CR-30](14-SOLUTION_ARCHITECTURE.md#cr-30)) | 2026-08-01 |
| `DevServer.App/Services` keeps contracts and what carries them out in one namespace, which `14` §6.14 rule 3b wants apart. The layer tests check them another way | 2026-07-31 |
| Declining a repair on Diagnostics counts as failed, and declining one on Packages as cancelled | 2026-07-31 |
| When a repair fails, the check after it is written to the history before the old state is put back, so that entry describes a state that is gone | 2026-07-31 |
| Apache's entry has to move with every Apache Lounge release, which deletes the one before ([CR-41](14-SOLUTION_ARCHITECTURE.md#cr-41)) | always |
| An import runs with every right on the server, so a file made to do harm can still do it. An account with rights on one database only would close this ([CR-98](14-SOLUTION_ARCHITECTURE.md#cr-98)) | 2026-12-24 |
| Repairing PHP while a project's own command runs with it fails, and the message names free space and permissions instead of the command ([CR-103](14-SOLUTION_ARCHITECTURE.md#cr-103)) | 2026-12-24 |
| `Content/Templates/cacert.pem` ages, and has to be replaced before every release | always |

---

# 4. Built, but never tried with the real thing

- Git: installed, but not proven the way the other packages are.
- Import from a real Laragon (step 2.1 of `22`).
- Sharing a site through Cloudflare's own servers (CR-73).
- A real AI tool, such as Claude Code or Cursor, connected to DevServer (CR-74).
- Laravel with Garnet as its cache (CR-71), and with Meilisearch and RustFS through Scout and the S3 driver (CR-81).
- Laravel for Rust with MariaDB, with Redis, and with pages rendered on the server (CR-80).
- The change of the Windows hosts file for `.test`, which a person has to allow (CR-70).
- A pause of a download from a provider's own server (CR-87), and the tray icon under a real mouse (CR-86).
- Scheduled backups left alone for days (CR-66).
- Preparing a Node.js project, a whole Laravel application and Laravel for Rust from a clone (CR-96). The run used small stand-ins and had no Node.js.
- Reading a dump into PostgreSQL on Windows, and opening one database in Adminer or phpMyAdmin (CR-98).
- The tray menu, its message, dropping a folder from the File Explorer, and opening an editor, under a real mouse (CR-101, CR-102).
- The Arabic installer, and the build on GitHub (CR-92, CR-95).
- Starting and stopping a real SQL Server, for which a person has to say yes to Windows (CR-107).
- DevServer started by Windows at a real sign-in (CR-105).
- A rescue of large databases, and of files that a real power cut damaged (CR-108).
- A connection to a server on another computer or at a hosting company, any added PostgreSQL server, and an SQL Server at a port or with a shared folder on a network (CR-109). The run adds a server of this computer by its address.
- MongoDB 9.0 and 7.0 on the Databases page, and a server of MongoDB Atlas (CR-110). The run uses 8.0.

---

# 5. Later — kept, not dropped

From `22`: Python, Go and Ruby as packages, a full system of project templates, the Windows context menu, more pages than the first in the check of a site.

---

# 6. How this list is kept

1. A task is done when the build and the tests were read, and when a user can reach what was built. "It should work" is neither.
2. A task that waits for a decision names it, and the decision is in `14`. Nothing is built around an open question.
3. What is open is read from the code, never copied from an older list.
4. A task leaves this list in the same change as the work, and [`16`](16-PROGRESS_LOG.md) says what was done.

The [longer form of these rules](docs/history/15-TASK_BOARD.md#5-working-rules) says what each was learned from.
