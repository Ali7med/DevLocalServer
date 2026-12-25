# 22 - Competitive Roadmap

Version: 1.0
Status: APPROVED — all four decisions answered by the owner 2026-12-22 (§6)
Date: 2026-12-22

Goal: a developer picks DevServer over XAMPP, Laragon and Herd on Windows, and stays.

This builds on [`21`](docs/history/21-FEATURE_ADOPTION_PLAN.md). The owner's eleven decisions there still
stand and nothing they kept is dropped. What changes is the order, because of what was
tested today.

---

## 1. Where the product really is

Tested on 2026-12-22 on the owner's machine, not taken from the board.

| Check | Result |
|---|---|
| PHP 8.5.9 page through nginx, both as real Windows services | ✅ HTTP 200, two start/stop rounds, clean removal |
| Install and repair of all four PHP and both nginx versions | ✅ |
| Test suite | ✅ 1570 of 1570 |
| Registering any service from the application | 🔧 Was impossible. Wrong path to the service host; fixed today, not committed |
| Downloading PHP | 🔧 All four links returned 404. Moved to `archives/`; fixed today, not committed |
| Account that runs the user's PHP code | 🔧 Was `nt authority\system`. Now the user's own account (CR-49), not committed |
| Installer | ✅ Built, 78 MB. Installing, updating and uninstalling work while DevServer and a service are running, and keep the user's data |
| PHP, nginx and MariaDB together under the user's account | ✅ PHP wrote to the database, and the data was there after a stop and restart |
| Apache, PHP and MySQL together under the user's account | ✅ The same test, the same result |
| The same flow by clicking through the application's screens | ❔ Not tested; the proof used the application's own modules |

**The lesson that shapes this plan:** two defects made the product unusable while every test
passed. The tests faked exactly the two steps that were broken. So a real end-to-end run
comes before any new feature.

---

## 2. How we win

| Competitor | Its weakness | What we offer |
|---|---|---|
| **XAMPP** | Last Windows release found is November 2023, PHP stops at 8.2 | Current PHP, several versions side by side, import your sites |
| **Herd** | Databases and mail need the paid plan | The same services for free |
| **Laragon** | Needs a licence since version 7, no diagnosis or repair | Free, modern, Arabic and English, fixes itself |

Laragon is the real rival. It is fast and simple, so matching its daily workflow comes first.
Repair and reproducible environments are what set us apart, but nobody stays for them if the
first site is hard to run.

**Main measure (owner decision 9):** from starting the installer to a working site on a clean
machine in **under 5 minutes**.

---

## 3. The phases

Size: S small, M medium, L large. A phase closes only when its gate has been run for real.

### Phase 0 — Works every time

*Message: "Install it and it runs."*

| # | Work | Size |
|---|---|---|
| 0.1 | Commit today's two fixes — **done 2026-12-22** | S |
| 0.2 | Keep the end-to-end run in the repository — **done 2026-12-22**, `tests/DevServer.EndToEnd`, 42 checks | M |
| 0.3 | Stop running PHP as `SYSTEM` (D1) — **built 2026-12-22**, see CR-49 | L |
| 0.4 | Second download address per version — **done 2026-12-22**, except Git, whose vendor has only one. `installer/check-links.ps1` checks every link; GitHub runs it every week | S |
| 0.5 | MariaDB for real: start, write data, stop, restart, data still there — **proven 2026-12-22** with 11.8.8 | M |
| 0.6 | PHP extensions real projects need: `mysqli`, `fileinfo`, `gd`, `intl`, `pdo_sqlite`, `exif` — **on since 2026-12-22**. The user's own settings survive a repair and an update — **done** | M |
| 0.6a | PHP could not open any HTTPS address: it ships without a list of trusted certificates — **fixed 2026-12-22**, on all four versions. The list ages, so replacing `Content/Templates/cacert.pem` is a step of every release | S |
| 0.6b | Clean up `.partial` files left by a download that was killed — **done 2026-12-23**. A damaged file in the cache stops the install on purpose, so that nobody replaces it silently; trying again downloads it afresh | S |
| 0.7 | Build the installer — **done 2026-12-23**. Still open: test it on clean Windows 10 and 11 | M |
| 0.8 | Correct `README.md` — **done 2026-12-22** | S |

**Gate:** on a clean machine, using only the screens, a PHP page reads a row from MariaDB in
under 5 minutes, three runs out of three.

### Phase 1 — Good enough to use every day

*Message: "Everything you use Laragon for."*

| # | Work | Size |
|---|---|---|
| 1.1 | One site per project: its own folder and address — **done 2026-12-23** (CR-53) | L |
| 1.2 | Friendly addresses (decision D2) — **`.localhost` done 2026-12-23**, `.test` **done 2026-12-23** (CR-70) | M |
| 1.3 | A PHP version per project (owner decisions 2 and 6) — **done 2026-12-23**, chosen on the project itself (CR-60) | M |
| 1.4 | Several PHP workers per version — **done 2026-12-23**, four | M |
| 1.5 | Recognise Laravel, WordPress and plain PHP folders automatically — **done 2026-12-23** (CR-26), with Node.js and static websites | M |
| 1.6 | New versions without a new release — **done 2026-12-23**, read from each provider (CR-54) instead of a signed list of ours | L |
| 1.7 | Ports 80 and 443, showing who holds them and offering a free one — **done 2026-12-23** (CR-55) | M |
| 1.8 | Local HTTPS — **done 2026-12-23** (CR-55), opened in Edge without a warning. Still open: see the uninstaller remove the trusted certificate | L |
| 1.9 | Database screen in the browser — **done 2026-12-23**, phpMyAdmin and Adminer (CR-56). Mail testing — **done 2026-12-23**, Mailpit (CR-64) | M |
| 1.10 | Open a terminal with the project's PHP, Composer and Node — **done 2026-12-23** (CR-58) | S |

**Gate:** one Laravel and one WordPress site, on different PHP versions, run together over
HTTPS for a full working week with no manual file edits.

### Phase 2 — Easy to switch to

*Message: "Bring your XAMPP or Laragon sites with you."*

| # | Work | Size |
|---|---|---|
| 2.1 | Import sites and databases from XAMPP, then Laragon. Read only: never change the original — **done 2026-12-23** (CR-67). Still open: a real Laragon | L |
| 2.2 | New Laravel or WordPress project in one click, with its database — **done 2026-12-23** (CR-65) | M |
| 2.3 | MySQL — **done 2026-12-22**, checked against Oracle's signature. PostgreSQL — **done 2026-12-23** (CR-56) | M |
| 2.4 | Scheduled database backup and restore — **done 2026-12-23** (CR-66) | M |
| 2.5 | Self-update — **built 2026-12-23**, one click from a GitHub release (CR-52). Still open: a Windows certificate, so that Windows stops saying "unknown publisher" (CR-8) | M |

**Gate:** five people who are not the author move a real project over without help.

### Phase 3 — Better than all of them

*Message: "The one that fixes itself."*

| # | Work | Size |
|---|---|---|
| 3.1 | "Fix this" next to every failure, not on a separate screen — **done 2026-12-23** (CR-68), for six ways to break it | M |
| 3.2 | One file describes a project's environment; a new machine rebuilds it exactly — **done 2026-12-23** (CR-69) | L |
| 3.3 | Xdebug on and off with one switch — **done 2026-12-23**, with every PHP extension (CR-62). One page for all logs — **done 2026-12-23** (CR-63) | S |
| 3.4 | Development profiles (CR-21) | M |
| 3.5 | PHP profiler on Windows | L |

**Gate:** break an environment in ten known ways; at least eight are found and repaired in the
application.

### Later — kept, not dropped

Tunnels (**done 2026-12-23**, CR-73), Python/Go/Ruby, full template system, Windows context menu, portable mode. The owner
kept the first three in decisions 10 and 11, the context menu is in `21` phase 4, and portable
mode is open under decision 4. None of them decides whether someone switches, so none delays Phases 0 to 2. Redis was
answered with Garnet on 2026-12-23 (CR-71). Apache left that list on 2026-12-22 (CR-41).

---

## 4. Working rules until Phase 1 closes

1. **Done means run.** A feature is finished when the end-to-end run covers it.
2. **No new visual redesign.** Fix visual defects only.
3. **Short documents.** Record decisions, not narratives.
4. **One phase at a time.**

---

## 5. Risks

| Risk | Response |
|---|---|
| The scope grows and nothing ships | Release after Phase 1; the gates decide, not the feature count |
| Vendors move or remove files again | 0.4 and 1.6 |
| Running unsigned software worries users | Accepted for early testers; signing before a wide release |
| Local HTTPS leaves a trusted certificate behind | Removal is part of the 1.8 gate |
| Import damages someone's existing setup | Read only, always |

---

## 6. The owner's decisions

**D1 — Who runs PHP, nginx and MariaDB?** — ✅ **Answered 2026-12-22: A, the user's own account** (CR-49 in `14`)

- **A (recommended): normal programs under the user's own account**, started by DevServer, with
  a Windows service as an option. No permission prompts, no `SYSTEM`, and files PHP creates
  belong to the user. Both ways of running worked with the same service host today. Cost: it
  reverses CR-3, and sites stop at sign-out.
- B: keep Windows services under a restricted account. Sites survive sign-out, but every
  project folder needs special permissions and each install still prompts.

**D2 — Which addresses first?** — ✅ **Answered 2026-12-22: A** (CR-50)

- **A (recommended): `myapp.localhost` first, `.test` second.** Common browsers send
  `.localhost` to this machine with no setup. Some non-browser tools may not.
- B: `.test` from the start. It matches Laragon and Herd, but needs administrator rights to
  edit the Windows hosts file.

**D3 — How do we trust the MySQL download (CR-31)?** — ✅ **Answered 2026-12-22: A** (CR-31)

- **A (recommended): check Oracle's own signature.**
- B: leave MySQL out and offer MariaDB only.

**D4 — Amend the locked documents?** — ✅ **Answered 2026-12-22: yes, done** (CR-51). R6 in `13`
ruled out virtual hosts and HTTPS, and `01` and `09` did not list them. `13` and `21` are in [`docs/history`](docs/history/README.md) now.

**Numbering:** `21` reserved CR-43 to CR-53, but CR-43 to CR-48 have since been used for other
questions. D1 took **CR-49**; D2 took CR-50, D4 took CR-51; self-update took CR-52; sites took CR-53; provider versions took CR-54; HTTPS took CR-55 and the database pages took CR-56; automatic environments took CR-57; the terminal took CR-58; the package details took CR-59; the version per project took CR-60; service rows took CR-61; the PHP extensions took CR-62; the logs took CR-63; Mailpit took CR-64; new projects took CR-65; database backups took CR-66; importing took CR-67; fixes beside failures took CR-68; the environment file took CR-69; `.test` took CR-70. Every number since is in the [index of `14`](14-SOLUTION_ARCHITECTURE.md#index-of-the-decisions); a new request takes the next one there.

---

## 7. First steps

1. Commit the two fixes (0.1).
2. Move the end-to-end run into the repository (0.2).
3. MariaDB, extensions, installer (0.5 to 0.7), then run the Phase 0 gate.
