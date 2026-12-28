# 16 - Progress Log

Version: 1.0
Status: LIVE — append-only

> Entries until 2026-12-22 are in [`docs/history/16-PROGRESS_LOG.md`](docs/history/16-PROGRESS_LOG.md).

---

# Preamble

What actually happened, in order, with the evidence.

`15-TASK_BOARD.md` says what the state **is**. This file says how it **got there** —
which is the part that is impossible to reconstruct later and the part that matters
when a decision is revisited six weeks on.

Rules for this file:

- **Append only.** Entries are never edited to look better in hindsight. A wrong
  turn that was corrected is more useful to the next reader than a clean history
  that never happened.
- **Evidence, not adjectives.** "Build succeeded, 0 warnings, 52 tests passed" is an
  entry. "Everything works" is not.
- **Record what was rejected**, not only what was built. The reason a path was not
  taken is the thing that gets forgotten first and re-litigated most.
- One entry per meaningful unit of work, newest at the bottom.

---

# 2026-12-23 — the installer, and one-click updates

**Decision:** CR-52 · **Suite:** 1570/1570, 0 warnings

**The installer exists.** 78 MB, installs in 10 seconds without administrator rights. Tested for
real on the owner's machine: a first install, an update over a running window and service, and an
uninstallation with both running. Each closed them properly first and left the user's packages,
databases and settings alone.

**DevServer updates itself.** Proven with two real installers and a local server standing in for
GitHub: 0.1.0 showed "Update to 0.2.0", one click and one confirmation later 0.2.0 was running,
17 seconds in all, and the button was gone. Tests cover an installer signed by someone else, one
changed after signing, and an old one offered under a new number: none of them runs.

**Also:** transfers left by a killed download are cleared from the cache.

**Not proven:** a clean machine, and an update from the real GitHub, because no release has been
published yet.

---

# 2026-12-23 — a site for every project

**Decision:** CR-53 · **Suite:** 1614/1614, 0 warnings · **Roadmap:** `22`, 1.1 to 1.4

**Proven with the real programs**, by the new `--sites` run of `tests/DevServer.EndToEnd`, 44 checks:
three projects at their own addresses at once. Two share one nginx and run on PHP 8.5.9 and 8.3.33;
the third is behind Apache. One is served from `public`, one has an Arabic name and folder, one uses
WordPress's `.htaccess`. Changing one project's PHP version left the others alone. `.env`, `.htaccess`
and `.git/config` are not given out. A 20 MB upload arrives through both servers.

**PHP answers four requests at a time** (`PHP_FCGI_CHILDREN`). With three slow pages running, a
fourth answered in 7 ms. The workers share one OPcache, which Windows can refuse them, so the run
restarts PHP five times and sends 24 requests at once each time: all answered.

**Found on the way:** Apache had no `mod_rewrite`, so no WordPress or Laravel page address could have
worked there, and nginx refused uploads over 1 MB while PHP allowed 64.

**Not proven:** the same through the application's window. The Projects screen was only drawn, not
clicked.

---

# 2026-12-23 — new versions from each provider, and tools the user already has

**Decision:** CR-54 · **Suite:** 1667/1667, 0 warnings · **Roadmap:** `22`, 1.6

**Asked the eight real providers:** 16 newer versions found in about 5 seconds, none unread. MySQL had
tagged 8.4.13 without an 8.4.12; both were read correctly.

**Four things the application got wrong, found by using it:**

- Composer installed and then failed with *"php is not recognized"*: nothing had put a PHP on the
  search path. Installing a shared tool now makes what it runs reachable, unless something already
  answers.
- Updating a shared tool put the new version in the packages folder, off the search path: reported as
  updated while the shell went on running the old one.
- Installing any shared tool rewrote the user's `PATH` with every `%VARIABLE%` replaced by its value.
  It is now read and written raw.
- Node and Git that the user had installed themselves were listed as "Not installed". The question was
  only asked when Discover was pressed. It is now asked for every such package, and shown as "On your
  computer". Nothing is adopted (CR-45).

**Not covered:** the machine-wide `PATH`, written by the elevated helper, still has its variables
replaced. An update offers the newest version of all, which can be a new release line.

---

# 2026-12-23 — addresses without a number, and HTTPS

**Decision:** CR-55 · **Suite:** 1688/1688, 0 warnings · **Roadmap:** `22`, 1.7 and 1.8

**`https://shop.localhost/` answers**, on the real ports 80 and 443, without administrator rights.
The `--sites` run now has 56 checks. A client that trusts only the run's own authority gets an
answer through nginx and through Apache, PHP knows the request is HTTPS, the plain address still
works, and a client that does not trust the authority is refused.

**The authority cannot vouch for a real site.** A test signs `example.com` with it, and Windows
refuses the result. Its key cannot be exported, and a refusal in Windows' question leaves nothing.

**Corrected:** two tests and CR-13 said a standard user cannot use port 80. Windows allows it.

**Not proven:** Windows' own question and a browser's padlock, because both need the user's trusted
certificates to change; the switch in the application's window; and removal by the uninstaller.

---

# 2026-12-23 — projects are recognised from their folder

**Decision:** CR-26 · **Suite:** 1711/1711, 0 warnings · **Roadmap:** `22`, 1.5

Choosing a folder fills in the project's name and kind: Laravel, WordPress, PHP, Node.js or a static
website. The marks are data, so another kind needs no code.

**Checked on real folders:** five Laravel projects on the owner's machine were recognised, and two
folders that hold no project were not. WordPress's marks were compared with its own repository. No
real WordPress folder was at hand.

**A real defect behind a test that failed now and then.** `A_killed_host_takes_its_child_down_with_it`
failed twice. The first guess was another program's `ping`; measuring it said otherwise. The service
host started its program and put it in the job object a moment later, so a host killed in between
left PHP or a database running with its port held: 10 times in 40 when aimed at. The host now joins
the job before starting anything, and the program is born into it. The test aims at that moment
eight times and recognises its own child by its parent.

---

# 2026-12-23 — adding a project is choosing its folder

**Decision:** CR-57 · **Suite:** 1729/1729, 0 warnings

Registering a project now gives it an environment made of what is installed, or one that already
fits. If something is missing the screen names it, and pressing Start once it is installed finishes
the job.

**Proven with the real programs:** the `--sites` run, 58 checks, registers a folder with Laravel's
marks and does nothing else. It is recognised, given the newest PHP and nginx, started, and answers
at its address.

**Not proven:** the same by clicking in the application's window.

---

# 2026-12-23 — a terminal for each project

**Decision:** CR-58 · **Suite:** 1741/1741, 0 warnings · **Roadmap:** `22`, 1.10

A button on each project opens a terminal in its folder with that project's PHP, Composer and Node.

**Proven with the real programs:** the `--sites` run, 64 checks, types `php` and `composer` in two
projects. One runs on PHP 8.5.9 and the other on 8.3.33, and Composer reports the same versions.

**Found by opening it for real:** no window appeared, because the prompt attached itself to the one
DevServer was started from. It now always gets its own.

**Not proven:** the button in the application's window, and Node, which that run does not install.

---

# 2026-12-23 — the PHP version is chosen on the project

**Decision:** CR-60 · **Suite:** 1746/1746, 0 warnings · **Roadmap:** `22`, 1.3

A list on each project shows the installed versions and moves only that project. Before, it took a
second environment made by hand.

**Proven with the real programs:** the `--sites` run, 65 checks, moves one project from 8.5.9 to
8.3.33 and the project beside it does not change. The list itself was operated in a drawn window,
not in the application's.

---

# 2026-12-23 — PostgreSQL, and databases managed in the browser

**Decision:** CR-56 · **Suite:** 1806/1806, 0 warnings · **Roadmap:** `22`, 1.9 and 2.3

**Proven with the real programs:** PostgreSQL 19.0 installs, keeps Arabic text and still has it after a
stop and a start. Adminer opens signed in on PostgreSQL and on MySQL 8.4.13, and phpMyAdmin on MySQL,
all behind nginx on PHP 8.6.1. The list of databases is not given out. After MySQL's `root` got a
password, both pages asked for it. In the application's window, Open Adminer on MySQL 8.4.11 opened it
signed in, through Apache.

**Found on the way:** PostgreSQL 19 wants a settings file that 18 does not have, so it is started with
its data directory rather than a list of files. phpMyAdmin 5.2.3 prints a notice on PHP 8.6 that stops
its session, so it gets PHP settings of its own that do not show notices. In the application's own
window, a web server installed before sites existed answered with its first page instead of Adminer:
opening now stops and names the web server to repair.

**After the owner tried it.** A download was drawn on whichever package was selected, and its result
would have landed there too. Both now belong to the package they are about; any other one says what it
is waiting for. An installation also read its port from the screen after it had started, so choosing
another package at that moment could have given it that one's: it is now taken when the button is
pressed. Each page has an Open button and its address in Packages, and answers at the web server's own
address too. A web server shows its root folder. Checked behind nginx on PHP 8.5.14 and behind Apache
on PHP 8.6.1.

**An old test that failed once** (`HealthChanged_is_raised_with_the_new_snapshot_when_the_signal_changes`)
looked for the event a moment before it was raised. The test waits for it now.

---

# 2026-12-23 — the details of a package

**Decision:** CR-59 · **Suite:** 1865/1865, 0 warnings

**Checked on running servers:** nginx 1.31.11 and Apache 2.4.72 were given another port, another root
folder and another PHP, and MySQL 8.4.13, MariaDB 11.4.14 and PostgreSQL 19.0 another port. Each
answered on the new port in one to three and a half seconds, the old port was silent, and a line of the
user's own in the settings file still counted.

**Found on the way:** a line added at the end of MySQL's or MariaDB's settings file fell into the
section for clients, where the server ignores it and MariaDB's own client refuses to start.

---

# 2026-12-23 — databases that are already there

**Suite:** 1879/1879, 0 warnings

**A removed database could not be installed again.** A removal keeps the data, and the installation
always created a new database, which all three programs refuse to do over an old one. `invoke` now has
`unless`: the step is not run when the database is already there. Checked with MySQL 8.4.13, MariaDB
11.4.14 and PostgreSQL 19.0: installed, filled, removed and installed again, with no data file changed
by the installation and the old rows still there.

**Two faults of the database pages**, found while the combined version was tried. They were sent to the
newest PHP even when it had never been started: one that is running now comes first, then the default.
After an update both MySQL versions have one port, and phpMyAdmin showed the wrong one: a port is
listed once, under the version that is running.

---

# 2026-12-23 — clicked through for real, and services on their own rows

**Decision:** CR-61 · **Roadmap:** `22`, 1.8

**The project screens were used in the application's window**, with sample projects: recognised,
registered, started, opened in the browser and in a terminal, and moved from PHP 8.5.9 to 8.6.1. Two
ran at once on two versions. **HTTPS was turned on**: Windows asked, the owner agreed, and Edge
opened the page without a warning.

**Found there and fixed:** a project said Running before its site was served, so its address showed
another page. Messages appeared at the top of the page, out of sight of the buttons. The environment
list looked empty although one was assigned. The three form fields had no name for a screen reader.

**The Services page is new, and Home can start and stop each service.** Its buttons used to scroll
away, a failed start lost its reason, and two texts still said that Windows starts the services.

**Tried in the window:** Apache started from Home and answered; MySQL 8.4.11 was refused because its
port was in use, and its row said so. The owner then found that **the Services page did not scroll
with the mouse wheel**. The list took the wheel. Every page with a list had the same fault, and all
are fixed. One turn over the list moved the page 0 before and 48 after.

**The Projects page is new too** (CR-61). On the way: the Remove link beside a configuration value
had never worked, because it looked for its command on the project; and "also delete the files",
ticked for one project, stayed ticked for the next one chosen.

---

# 2026-12-23 — one project stops, the others go on

**Decision:** CR-48 · **Suite:** 1907/1907, 0 warnings

**Stopping a project no longer takes down the ones that share its services.** It says which services
stay and for which project, and the last project stops everything. Checked with real servers, now part
of the end-to-end run (73 checks): three projects on nginx, Apache and two PHP versions were stopped
one after another, and the one still running answered each time.

**A project is running only when it was started.** Starting one used to make every project of the same
environment read as running.

**The Environments page is new** (CR-61): a row for each, with Start and Stop, what is running inside
it and which projects use it. **Found on the way:** an environment that also supplies Composer could
never read as running, because a package without a service counted as a stopped one.

---

# 2026-12-23 — mail that stays on this computer

**Decision:** CR-64 · **Suite:** 1895/1895, 0 warnings · **Roadmap:** `22`, 1.9

**Proven with the real programs:** PHP 8.5.14 sent an Arabic message with `mail()` and Mailpit 1.35.1
showed it unchanged; a sender that signs in was accepted; both ports answer on this computer only; both
ports were changed with the messages kept; removing it left nothing. With Mailpit stopped, PHP says that
it could not send.

**Not proven:** the buttons in the application's own window.

---

# 2026-12-23 — PHP's extensions and Xdebug as switches, and one page for the logs

**Decision:** CR-62, CR-63 · **Suite:** 2006/2006 with Mailpit and CR-48, 0 warnings · **Roadmap:** `22`, 3.3

**Proven with the real programs:**

- PHP 8.5.9 behind nginx: extensions switched on and off reached the website after one restart. Xdebug
  3.5.3 was downloaded and verified, stopped a page at a breakpoint and gave the value of a variable.
- It came along in an update to 8.5.14, with the user's own lines. It loads in 8.2, 8.3 and 8.4 too. 8.6
  has none yet, which is said, and starts without it.
- Every extension that is offered was loaded, alone on all five versions and all together on 8.6.
- With no editor waiting a page takes about 50 ms longer; it was 200 before the limit was lowered.
- PHP's errors with their trace, MySQL's log and PostgreSQL's errors are all found and read. The page
  follows new lines, and stays where the user scrolled to.

**Found on the way:** xdebug.org garbles the request after a file on the same connection, so each file now
has a connection of its own. SNMP creates `C:\usr` when it loads, so it is not offered. The switch style
had never been used and was drawn as an ellipse.

**Not proven:** the switches and the page in the application's own window.

---

# 2026-12-23 — a new project in one step

**Decision:** CR-65 · **Suite:** 2079/2079, 0 warnings · **Roadmap:** `22`, 2.2

**Proven with the real programs, from empty folders:** a new Laravel project on MariaDB and on PostgreSQL,
and a new WordPress site on MariaDB. Each answered at its own address, with its tables in its own database
and its mail going to Mailpit. A project stopped in the middle left no folder, no row and no database.
It is now part of the end-to-end run (`--new`).

**Laravel takes about two minutes here.** It took five; most of that was Windows' virus scanner.

**Not proven:** the form in the application's own window.

---

# 2026-12-23 — databases have backups

**Decision:** CR-66 · **Suite:** 2105/2105, 0 warnings · **Roadmap:** `22`, 2.4

**Proven on real servers**, MySQL 8.4, MariaDB 11.8 and PostgreSQL 19, each with 25,000 rows and with
Arabic, quotes and an emoji: every row and letter came back. A backup cut in half was refused and changed
nothing. One the server could not read was undone. A database that had been removed came back. The
schedule made what was missing, once. It is now part of the end-to-end run (`--databases`, 40 checks).

**CR-65 on MySQL too:** a new Laravel and a new WordPress project, 32 checks.

**Not proven:** the page in the application's own window, and a schedule left alone for days.

---

# 2026-12-23 — projects from XAMPP and Laragon

**Decision:** CR-67 · **Suite:** 2129/2129, 0 warnings · **Roadmap:** `22`, 2.1

**Proven with the official XAMPP 8.2.12** and its own MariaDB 10.4: a finished WordPress and a database
with a view, a procedure, an old table type and Arabic text came over in 38 seconds. The site answered at
its new address with its own title, and not one file of XAMPP had changed. It is part of the end-to-end
run (`--import`).

**Laragon was proven with a folder laid out as Laragon lays it out**, around a real MySQL 8.4. The
application itself is an installer and was not run.

**Found on the way:** MariaDB 10.4 ends when somebody connects while it starts.

**Not proven:** the form in the application's own window, and a real Laragon.

---

# 2026-12-23 — "fix this" beside every failure

**Decision:** CR-68 · **Suite:** 2149/2149, 0 warnings · **Roadmap:** `22`, 3.1

**Broken on purpose with real servers, and mended with what was offered:** nothing installed at all, the
port of nginx taken by another program, the port of PHP taken, a file of PHP deleted, and PHP stopped behind
nginx. The project answered after each. It is part of the end-to-end run (`--fixes`, 14 checks, 17 seconds).

**Not proven:** the buttons in the application's own window. The gate of phase 3 asks for ten known ways to
break an environment; this covers six.

---

# 2026-12-23 — a project's environment in one file, and addresses under .test

**Decision:** CR-69, CR-70 · **Suite:** 2181/2181, 0 warnings · **Roadmap:** `22`, 3.2 and 1.2

**`devserver.json` proven with real programs:** a Laravel project on PHP, nginx and MariaDB was described,
everything was removed, and a copy as a repository holds it was set up from the file alone in under four
minutes. It answered under its own name. A PHP version that is no longer offered was replaced by one of
its line, and doing it again changed nothing. It is part of the end-to-end run (`--blueprint`).

**`.test` proven with real servers:** nginx and Apache answer to both names, and an address Windows does
not know is not offered (`--sites`, 76 checks).

**Not proven:** the change of the Windows hosts file itself. It needs a person to agree, so only the rules
of the helper that makes it were tested. The screens in the application's own window were not tried.

---

# 2026-12-23 — MongoDB, and Garnet for what uses Redis

**Decision:** CR-71 · **Suite:** 2253/2253, 0 warnings · **Roadmap:** `22`, competitors' list

**Proven with real programs** (`--data`, 37 checks): Garnet 2.2.15 brought .NET 10.0.16 with it and runs on that
copy. A page on PHP 8.6.1 kept a counter, a queue and documents in Garnet and MongoDB 9.0.9, used a Lua
script, and found everything after a stop and after its servers were killed. `devserver.json` brought both
drivers back with PHP. MongoDB 8.0.40 was installed and started too; 7.0 was not tried.

**Found on the way:** the drivers of December do not load in PHP 8.5.9, which this application ships with, and
PHP starts without them and only writes it to a log. An extension is now compared with the PHP it goes into and
refused with a reason. `devserver.json` did not bring an extension that has to be downloaded; it does now.

**Not proven:** a real Laravel project with Garnet as its cache.

---

# 2026-12-23 — what pages show with dump() is read in DevServer

**Decision:** CR-72 · **Suite:** 2273/2273, 0 warnings

**Proven with real programs** (`--dumps`, 23 checks, and `--new mariadb`): values, labels, Arabic text and bytes
that are no text arrive with their file and line; `dd()` ends the page and says where to look; twenty at once
all arrive; something too large is cut; a stranger on the port is not heard; and with DevServer gone the page
shows its values itself. In a new Laravel project the line named is the user's own for `dump()`, for a
collection and for a query, and `@dump` names the Blade view. WordPress is made and answers while it is on.

**Not proven:** the page in the application's own window. It was drawn in both languages and looked at.

---

# 2026-12-23 — a Project's site can be opened to others

**Decision:** CR-73 · **Suite:** 2296/2296, 0 warnings

**Proven with real programs** (`--share`, 29 checks, and `--new mysql`): Cloudflare's program installs, and knows
every option it is given. Through nginx and Apache a visitor under the public name sees that site alone, the
page knows it is visited over https, and after the end the name leads to no Project. A connection that is lost is
noticed. A new Laravel project and a new WordPress site give a visitor links under the public name.

**Found by it:** the name stayed in the web server's settings after sharing ended, because a site served under a
name it no longer has does not count as running. It is now asked before the name is taken away.

**Not proven:** Cloudflare's own servers. A small program stood in for them, because a real run opens this
computer to the internet and accepts Cloudflare's terms, and both are the user's to decide.

---

# 2026-12-23 — AI tools can look after the Projects

**Decision:** CR-74 · **Suite:** 2302/2302, 0 warnings

**Proven with the real program** (`--mcp`, 25 checks): started and spoken to as an AI tool does, it lists a Project
with an Arabic name, starts it, names its PHP, opens a page with its dumps and its new errors, reads a log, lists
databases and stops everything again. A path that leads elsewhere is refused. Published as the installer does it,
it runs without .NET on the computer. The usual run (42) and `--sites` (76) were repeated, because the folders of
the runs moved.

**Not proven:** the program inside a real AI tool. No Claude Code or Cursor was connected to it.

---

# 2026-12-23 — a tour of every page, and what it found

**Suite:** 2304/2304, 0 warnings

The whole window was run off-screen with six real servers and three Projects, in both languages and both themes,
and every page was looked at. Four defects came out of it, and were corrected:

- **Diagnostics reported every healthy server as a port conflict**, with a button that would have moved it to
  another port. A port that a server of this application holds for itself is no conflict.
- **In Arabic "PHP 8.5.9" was drawn as "8.5.9 PHP"**, wherever a name and a version stand together. WPF orders
  digits by the language of the text; the window's is now English in both languages, and dates come as text.
- The severity of a finding was not translated.
- The times of earlier diagnostic runs were in UTC.

Contrast was measured: every text colour has at least 4.5:1 on every surface in both themes, except disabled text.

---

# 2026-12-23 — dumps in the order they were sent, and everything once more

**Suite:** 2305/2305, 0 warnings

All eleven end-to-end runs were repeated on the final code: the usual one, `--sites`, `--databases`, `--import`,
`--fixes`, `--blueprint`, `--data`, `--dumps`, `--share`, `--mcp` and `--new postgresql`. The last one failed once:
two calls of `dump()` right after each other had arrived the wrong way round, because each comes over a connection
of its own and both were read at once. They are now handed on in the order they were sent, and it passes.

---

# 2026-12-23 — projects first, updates within a line, a calmer list

**Decision:** CR-75 · **Suite:** 2317/2317, 0 warnings

**Proven in the real window**, off-screen with six servers and six Projects: Start on Home started a Project
and moved no row; New project opened its form; PHP 8.5.9 was updated to 8.5.14, then 8.6.1 was installed beside
them on a port of its own, and the Projects went on with the version they had. Looked at in both languages and
themes. At the usual size of the window six Packages are in view, where there were not quite four.

**Seen and not changed:** after an update of PHP the Projects stay on the version before it, until the user
chooses the new one in each.

---

# 2026-12-23 — projects go along with an update

**Decision:** CR-75, extended · **Suite:** 2339/2339, 0 warnings

**Proven with real programs** (`--update`): under a running site PHP went from 8.5.9 to 8.5.14, nginx from 1.31.3
to 1.31.11 and MariaDB from 11.8.8 to 11.8.10, one after the other, and the page went on with every row it had. A PHP
that could not start left the site on the old one. A second Project that was not running started on the new
versions.

**Found on the way:** Node.js, Composer, Git and .NET keep one version, so an update left Projects naming a
version that was gone. They now go along. Removing a server that had just stopped could fail on its empty folder,
which Windows still held for a moment; removal now waits up to two seconds for it.

---

# 2026-12-23 — PHP 7.4, 8.0 and 8.1

**Decision:** CR-76 · **Suite:** 2370/2370, 0 warnings

**Proven with real programs** (`--php`): on each of the three a page wrote to MariaDB and read it back, before and
after a repair, with every library sites use. The Dumps page caught `dump()` and `dd()` on 7.4.

**Found on the way:** a value with broken text was shown as nothing on PHP before 8.1, when DevServer was closed.

---

# 2026-12-23 — a Node.js version per project

**Decision:** CR-77 · **Suite:** 2386/2386, 0 warnings

**Proven with real programs** (`--apps`): 22.23.2 and 24.18.1 side by side. A project with `v22` in `.nvmrc` ran on the
first, one that says nothing on the second, and after a change its terminal and npm followed.

---

# 2026-12-23 — what runs with a project, and addresses for Node.js and other programs

**Decisions:** CR-78, CR-79 · **Suite:** 2429/2429, 0 warnings

**Proven with real programs** (`--apps`), through nginx and through Apache: a Node.js program with a worker beside it
started with its project, answered at its address over HTTP and HTTPS, kept a live connection, sent a stream bit by bit,
was started again after a crash, and ended when asked in about a second. A command with a mistake was named with its
reason while the rest ran. A Vite project ran as it comes, and an open page heard of a change.

**Found on the way:** a program on `::1` cost two seconds at each request through nginx. A language in a project's
environment was reported as having no service at every start.

---

# 2026-12-23 — Laravel for Rust

**Decision:** CR-80 · **Suite:** 2517/2517, 0 warnings

**Proven with real programs** (`--rust`), with its data in a file, in MySQL and in PostgreSQL: DevServer installed Rust, the
C compiler and the Laravel CLI on a computer that had none of them, nor the C++ tools of Visual Studio, made a project in about six
minutes with the libraries already downloaded, made its tables, and answered at its address seven seconds after the start. A change to its code was
compiled and served by itself in 18 to 40 seconds. After the stop nothing of it ran.

**Found on the way:** the small C compiler lacks a library Rust asks for by name, and gets a stand-in of one line that
leads to the one it has. A database server that moved to another port was not followed by projects that keep server, port and
database in one address. Some programs write a terminal's colours into their log, which are now left out.

**Not proven:** MariaDB with it, Redis, and server-side rendering.

---

# 2026-12-23 — Active services are the active ones

**Decision:** CR-82 · **Suite:** 2537/2537, 0 warnings

On the owner's remark that this list could be smarter. Checked by tests and by drawing the page in both languages and
themes, and not yet by hand in the running window.

---

# 2026-12-23 — one card for each application, and a real minimum size

**Decision:** CR-83 · **Suite:** 2540/2540, 0 warnings

Checked in a real window of 960 by 640, on a copy with four versions of PHP and two each of MySQL, nginx and Node.js: all
twelve pages were visited in English and in Arabic, and every text, button and field was measured. The first pass found the
drop-downs of an open project cut off, and by eye the edge of the package panel, which no text shows. Both now fit.

---

# 2026-12-23 — search, file storage, and the command line of WordPress

**Decision:** CR-81 · **Suite:** 2582/2582, 0 warnings

**Proven with real programs** (`--storage`): a PHP page found a word typed wrong and an Arabic word in Meilisearch, and put a file with an
Arabic name into RustFS and read it back. Without a key, and with a wrong one, RustFS refused. All of it was there after a stop and after both
were killed. Both listened on this computer only, and their pages opened. WordPress was downloaded, set up, installed and read with
`wp` alone, in a folder with an Arabic name and a space. By hand, Meilisearch 1.60.2 took over the data of 1.59.0.

**Found on the way:** RustFS did not start when the path of its data had a space in it, which no stand-in would have shown. It
is now started in that folder.

WP-CLI has the same fault in `wp db`, already mended by its makers for the next release.

**Not proven:** Laravel Scout and Laravel's S3 driver themselves, uploading in the page of RustFS by hand, and the three in the running window.

---

# 2026-12-23 — the button beside a failure could stay grey

**Decision:** none, a fault in CR-68 · **Suite:** 2586/2586, 0 warnings

**Reported by the owner:** on the form for a new Laravel for Rust project, "Install Rust, ..." could not be pressed. The fix was found while the form was
still at work, and nothing told the button when that was over. The form for importing, a database server that did not start, and a
project whose fix had failed once had the same fault. The commands are now ready whenever their page is, and the button is hidden
when there is nothing to fix, as before.

The tests of CR-68 asked the command, which gave the right answer all along. The new ones know only what a button knows.
**Not proven:** pressing it in the running window.

---

# 2026-12-23 — a key for the search, and two ports that were one

**Decision:** CR-84 · **Suite:** 2599/2599, 0 warnings

CR-81 was read and run again. Everything it claims was true, and two things it did not say were found by trying them.

**Proven with real programs:** a request in the name of another website read the documents of Meilisearch 1.60.2 without a key. It
is now refused with 401, and a site that sends the key finds everything as before (`--storage`). RustFS installed by one press after two versions of PHP
had the port 9002 twice, and now has 9002 and 9003 and runs. A Meilisearch without a key was still listed, and got one when its settings were saved.

**Found on the way:** a value that only the environment of a service names was never asked for or suggested. This package is the first
to have one.

---

# 2026-12-23 — a page for the downloads

**Decision:** CR-85 · **Suite:** 2622/2622, 0 warnings

**Proven** with the real downloader, tracker, store and page over a connection held at 1 MB/s: two at once were shown at 1 MB/s each in every second,
one was stopped and the other went on, and both were in the table afterwards. A copy of the owner's records went from schema 8 to
9 with all 12 packages. The page was drawn in both languages and themes, also at 700 wide, and with the pointer on the chart.

**Found on the way:** an install whose download was cancelled was reported as failed, without a reason. It is reported as cancelled now. Drawing the
chart found a fault that would have ended the application, so a test draws it from now on.

**Not proven:** the page in the running window, and a download from the internet on it.

---

# 2026-12-23 — what is on the computer already, and the tray icon

**Decision:** CR-86 · **Suite:** 2632/2632, 0 warnings

**Proven** on this computer: the look found Git, Node.js, .NET, Composer, PHP and nginx with their versions and folders, 20 packages in 3.6 seconds. With the
messages Windows sends for clicks, a minimized window came back, the menu opened with both entries, Quit closed the window, and the icon was
put back after the message of a new taskbar.

**Found on the way:** Cloudflare Tunnel, which the owner thought was there, is on neither drive.

**Not proven:** the icon under a real mouse, and the question before an install, in the running window.

---

# 2026-12-24 — running work seen on every page, and downloads that pause

**Decision:** CR-87 · **Suite:** 2651/2651, 0 warnings

**Proven** over a real encrypted connection that led to another address, as a release on GitHub does: a download was paused after a third, asked for the rest
only, and was the published file at the end. The same with a server that only sends whole files, one that could not be reached, one whose file had been
replaced, and one that sent another part than asked. Home, Packages, the catalog, Services and Downloads were drawn in the whole window
with two installs running, in both languages and themes.

**Found on the way:** with both marks beside it the word Downloads did not fit in the menu, so the marks are narrower.

**Not proven:** all of it in the running window, and a pause with a provider's own server.
---

# 2026-12-24 — a project that is still being made, and the Projects page

**Decision:** CR-88 · **Suite:** 2890/2890, 0 warnings

**Proven** with the real PHP and nginx, by the new `--making` run of `tests/DevServer.EndToEnd` (23 checks, 25 seconds): a project was refused while its
program was at work, also by a second DevServer over the same data, and answered once it was finished. One that was stopped from outside left no
folder, no row and no process. nginx was looked at 283 times while two sites were added, 93 of them while it was away, and was called crashed in none.
The six old faults were put back in a copy, and the tests noticed each. The page was drawn in all its states, in both languages and themes, also at 960 wide.

The real window was then driven off the screen over the real programs: a project was made, the page left and opened again, the project started and opened once
by itself, its web server stopped by somebody else, and a second project stopped from its page.

**Found on the way:** that run showed that no page of DevServer ever stopped listening after it was left. All eight do now. Deleting a project's files failed where Git had left read-only ones. The owner's project had been finished by then, and was
running behind the message that it would not start.

**Not proven:** the page under a real mouse, and a new Laravel for Rust project from the beginning with it.

---

# 2026-12-24 — everything the review of the same day proposed

**Decisions:** CR-89 to CR-103 · **Suite:** 3702/3702, 0 warnings

The whole application was reviewed (faults, code, features and use), and the owner asked for all of it. Each part was built in a copy of its own, attacked by somebody who had not built
it, and then joined.

**Proven** with real programs, without the internet: the usual run, `--share`, `--mcp`, `--fixes`, `--check`, `--database-files` on MySQL and MariaDB, `--prepare` but for Node.js, and `--window`, in
which the real window was used from the first start to Quit in English and Arabic. Data made with the version before (9197c31) was opened with this one, behind nginx and behind Apache, and with the old one again.

**Found on the way, by the second look:** a stopped installation could delete the files another one had just made. Removing a tool followed links into the user's own folders. A prepared `.sql` file could
start programs on PostgreSQL, and reach other databases on MySQL and MariaDB. Going back to the version before would have lost all settings. PHP 8.5 without its library took the one of PHP 8.6.

**Not proven:** what [`15`](15-TASK_BOARD.md) lists in its section 4, and an installer built from this.

---

# 2026-12-25 — Home as a dashboard, and a menu with a foot

**Decision:** CR-104 · **Suite:** 3725/3725, 0 warnings

The owner used the menu of CR-99 for a day and could not find several versions, the services and the environments. They were there, one or two presses further away.

**Proven** in the real window, off the visible screen, with real programs: Home says that all is well, a server stopped there makes it say what is missing, and all eight entries open their page while
something is installed. Every page was drawn in both languages and both themes, at the least size of the window with all ten entries and the offer of an update.

**Not proven:** the page under a real mouse on the owner's own data.

---

# 2026-12-25 — SQL Server, damaged databases, and what was asked for on the way

**Decisions:** CR-105 to CR-108 · **Suite:** 3788/3788, 0 warnings

**Proven** with real programs. SQL Server: an instance of the run's own is found, started, and its databases made, saved, restored, moved in a `.bak` and deleted, 28 checks; and a new Laravel project on it, with
Microsoft's extension in PHP 8.6.1 and 8.5.14, whose first page writes into it. Damaged files: MySQL in two ways and MariaDB in three, and all came back but one table that was broken on purpose, 56 checks.
Again: the usual run, `--share`, `--mcp`, `--fixes`, `--check`, `--database-files` and `--window`.

**Found by the runs, and by nothing else:** Laravel puts the address of the server between brackets, so what was written behind it to accept its certificate became a part of its name. PHP 8.5.9 is too old for
the extension, and nothing on its page says so. A new MariaDB has a database called `test`, which stood in the way of the one that was rescued.

**Rejected:** copying the files of a new installation over the damaged ones, as is advised for XAMPP. On MySQL 8 every table is gone after it.

**Not proven:** starting and stopping an SQL Server that Windows runs, because Windows asks a person.

---

# 2026-12-25 — Connections: another user and password, and servers somewhere else

**Decision:** CR-109 · **Suite:** 3844/3844, 0 warnings

**Proven** with real programs. MySQL and MariaDB, 30 checks each: the account is given a password with quotes, spaces and signs in it, DevServer is refused, is told the password and goes on; the same server
is added by its address with three accounts, one of which may only read. SQL Server: an account of its own, 29 checks. Rescues of a server whose account has a password, 63 checks. Again: `--window`,
`--database-files`, `--mcp`, `--check`, `--fixes`, `--sql-server-laravel` and the usual run.

**Found by the runs:** `localhost` made every command two seconds slower, because the programs try `::1` first, so it is saved as `127.0.0.1`. An account of a hosting company may not make a backup with the usual
arguments, so tablespaces and statistics are left out for it. MySQL reads a password with letters outside English in the character set of Windows.

**Rejected:** SQL Server at an address. It writes its backup on its own disk.

**Not proven:** a server on another computer, and an added PostgreSQL server.

---

# 2026-12-25 — Connections: every kind of server in the list

**Decision:** CR-109, extended · **Suite:** 3862/3862, 0 warnings

**The owner saw only MySQL in "Add connection"**, because a kind was left out until it was installed. The entry above rejected SQL Server at an address as well. Both were wrong: every kind is in the list now, one without programs is installed
from the form, and SQL Server goes through a folder both computers can open.

**Proven** with an SQL Server of the run's own, 36 checks: added by its name with the user of Windows and with an account, saved and restored through both kinds of folder, and a wrong password and a wrong name each told as what they are.

**Not proven:** a real network folder, SQL Server at a port, PostgreSQL. MongoDB and Garnet have no place on the page yet.

---

# 2026-12-25 — MongoDB on the Databases page

**Decision:** CR-110 · **Suite:** 3894/3894, 0 warnings

**Proven** with a real MongoDB 8.0.40, 60 checks: listed, saved, restored with its index and its view, taken out and into another database as `.archive` and `.archive.gz`, and deleted; the same with an account, by its address, and on a server that
wants encryption with a certificate of its own. Both ways to sign in (SCRAM-SHA-256 and SCRAM-SHA-1). A damaged file puts the database back. Again: the usual run, `--connections`, `--sql-server`, `--database-files`, `--window`, `--mcp`, `--fixes`.

**Found by the runs:** MongoDB takes no password that has Arabic beside Latin letters. A server that wants encryption hangs up without a word, so the page says what that can mean.

**Rejected:** MongoDB's shell and its driver, for four short commands. An empty new database: MongoDB has none.

**Not proven:** MongoDB 9.0 and 7.0, and MongoDB Atlas, whose `mongodb+srv` addresses are not understood.

---

# 2026-12-28 — 0.2.0, the first release

**Version:** 0.1.0 to 0.2.0, the first one published on GitHub. The installer is signed for updates and not with a Windows certificate ([CR-8](14-SOLUTION_ARCHITECTURE.md#cr-8)).

**The list of certificate authorities for PHP** is Mozilla's of 2026-12-03, as every release asks. Seven that Mozilla dropped are gone: two of Buypass, two of QuoVadis, Certigna and two of emSign. None was missing.

**Not proven:** an installed copy that updates itself from GitHub, which needs a release after this one, and a clean computer (T-605).

**Found on a clean Windows 11** (Windows Sandbox): Smart App Control was on and refused the installer, 0.1.0 as well, because it has no certificate. "Run anyway" is not offered there. Only a certificate changes that, so CR-8 weighs more than
it did. On a computer without it the installer puts all 799 files in place unchanged. The uninstaller and an installation over 0.1.0 were not tried.
