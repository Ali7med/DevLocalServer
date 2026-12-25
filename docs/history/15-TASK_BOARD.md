> **Not current.** The board as it was until 2026-12-24, kept because comments in the code name its tasks. What is open now is in [`15`](../../15-TASK_BOARD.md).

# 15 - Task Board

Version: 1.0
Status: LIVE — updated as work completes

---

# Preamble

This is the **working board**. It does not define anything.

- **What** must be built: `00`–`12`.
- **Where** it lives: `14-SOLUTION_ARCHITECTURE.md`.
- **In what order and in what slices**: `13-IMPLEMENTATION_PLAN.md`.
- **What is done right now**: this file.
- **What happened and when**: `16-PROGRESS_LOG.md`.

Every task here traces to a slice in `13`. This file adds no work of its own; if a
task appears here without a slice, either `13` is missing it or the task is scope
creep, and both are defects. A task is never marked done on the strength of "it
should work" — `dotnet build` and `dotnet test` are read, not predicted.

---

# 1. How to Read This Board

**Waves** group work by what unblocks it, not by convenience. Wave 0 is decisions;
Waves 1–6 map one-to-one onto the six phases of `09-IMPLEMENTATION_ROADMAP.md`.
Waves are sequential, but within a wave the categories are largely parallel.

**Categories** say which part of the solution a task touches:

| Tag | Category | Project |
|---|---|---|
| `BLD` | Build, solution structure, conformance checks | solution, `DevServer.Tests` |
| `CRS` | Cross-cutting: logging, error handling, results | `Core`, `Infrastructure` |
| `DOM` | Domain and module workflows | `DevServer.Core` |
| `PKG` | Package declaration and interpretation | `DevServer.Packages` |
| `INF` | Platform adapters: storage, files, processes, transport | `DevServer.Infrastructure` |
| `PRS` | Presentation: shell, design system, views, ViewModels | `DevServer.App` |
| `VER` | Verification: acceptance, non-functional, review | `DevServer.Tests`, manual |
| `DEC` | A decision that must be made by the product owner | — |

**Status**

| Mark | Meaning |
|---|---|
| ✅ | Done — built, and the build and tests were read |
| 🔄 | In progress |
| ⛔ | Blocked — the gate in the Gate column is unanswered |
| ⬜ | Not started, not blocked — can begin today |

**Gate** names the clarification request from `14` §21 that must be answered before
the task starts. A gate here must match `14` §21 exactly; if it does not, §21 is
corrected first (`13` §16).

---

# 2. Status Summary

| Wave | Phase | Done | Partial | Open | Blocked | Total |
|---|---|---|---|---|---|---|
| 0 | Decisions | **42** | — | 6 | 4 | 52 |
| 1 | Foundation | **16** | 0 | 0 | 0 | 16 |
| 2 | Package Management | **15** | 0 | 0 | 0 | 15 |
| 3 | Project Management | **9** | 1 | 0 | 1 | 11 |
| 4 | Repository | **5** | 0 | 0 | 0 | 5 |
| 5 | Diagnostics and Repair | **2** | 1 | 0 | 0 | 3 |
| 6 | Stabilization | 0 | 1 | 4 | 3 | 8 |

**Build clean at 0 warnings (`--no-incremental`), 1477 tests passing** — 2026-08-13, read again
on 2026-08-14 after the probe-test fix below with the same two numbers, and again on
2026-08-15 and 2026-08-27 either side of the presentation rebuild recorded under Wave 1.
**The count is identical because that work added no test and removed none** — it is a
presentation change, and this solution's suite does not reach the presentation layer, which
is the whole reason the rebuild's own verification had to be something other than the suite.
Read, not predicted; a plain `dotnet build` skips up-to-date projects and has hidden warnings on
this solution before, and the suite was until recently capable of failing at random (see
the flake note under Wave 5).

**~~Until recently~~ — one test failed twice on 2026-08-13 and it is named here rather than
re-run until it agreed.** `EnvironmentProbeTests.A_probe_that_exceeds_its_timeout_is_reported_not_thrown`
was denied access to the `tool.exe` it had just copied out of `System32`, on two consecutive
full runs inside a window where the same build went from 11 seconds to 8m50s; it passed before,
passed after, and passed three times for three in isolation. Nothing in that day's work touches
the probe. ~~**The count above stands and the suite is not hermetic** — both are true, and `16`
carries the reasoning and what would fix it.~~

**Fixed 2026-08-14.** The copy of a `System32` executable now happens **once per test class**
rather than once per test — two a run instead of eight — and retries with a backoff, failing
with a sentence that names the machine instead of an exception that reads like a product defect.
Build `--no-incremental` **0 warnings, 0 errors**; suite **1477/1477**, count unchanged because
nothing was added or removed. **What is claimed is narrow:** an intermittent failure is not
proven gone by one green run. The step that failed happens a quarter as often and now reports
whose fault it is — and it ran green inside the same slow window that produced the failures.
`16` carries the reasoning and the stronger fix that is still not taken.

**The output-directory problem is resolved and the current build has been launched.** The
earlier run went to an isolated artifacts path because a running `DevServer.exe` held
`bin`; the process is now closed before every build. The Packages screen has been opened
on the current build with a clean startup log — settings, store at schema 6, six
declarations, catalog loaded, integrity index read, **zero `WRN` and zero `ERR`**.

**The limit of that claim, stated rather than implied:** WPF binding failures go to the
debug trace and not to Serilog, so "no error logged" is not "every binding resolved".

**⛔ Found at runtime and fixed: changing the display language threw.**
`ApplicationSettingsService` raises `Changed` from the continuation of its own
asynchronous write, and `App.OnSettingsChanged` touched the theme dictionary and
`Application.MainWindow` from that thread. The setting was written, persisted and logged
as successful while the *shell rebuild* failed — so the interface kept the old language
until the next launch, where it looked correct. Marshalled onto the dispatcher. This is
the class of defect the log catches and the suite cannot.

**Scroll bars were never themed.** The design system covered everything the application
draws and nothing the framework draws for it, so WPF's default light chrome appeared in
both themes. An implicit `ScrollBar` style now covers it, `DynamicResource` throughout so
a runtime theme switch reaches it.

**The first capability view exists.** `Views/PackagesView.xaml` and
`ViewModels/PackagesViewModel.cs` put the package list, each Package's state, its
installed and resolved versions, its declared versions and whether an update can be
taken in front of the user — the observable half of **2.8, 2.11, 2.12 and 4.3**.

**It is no longer read-only.** Install, update, remove and repair run from it with
approval, progress and cancellation; the installation path of the selected version is
shown; a version can be made the one the user's shell resolves; and the catalog can be
filtered to the Packages the user cares about. **The actions are shown by state rather
than always** — install hides when the chosen version is the installed one, update
appears only when there is a verifiable newer one, and the removal actions appear only
against an installed selection.

**~~What still holds these rows at 🟡 is retrieval, not the screen.~~ Corrected 2026-08-02 —
retrieval is proven.** All **thirteen** declared artifacts were fetched from their declared
locations, in full, and hashed: **twelve match**, and each of the twelve also matches the
vendor's own current checksum document, so the index agrees with the vendor and not merely
with the bytes. The thirteenth is MySQL, which refuses by design (CR-31). Git's cross-host
redirect — the specific doubt this paragraph recorded — resolves and stays on HTTPS.

**~~What is still unproven…~~ Corrected 2026-08-02 — an installation has now completed end to
end through the application's own path**, and this paragraph was false for less than a day.
Three shapes were installed, repaired and removed through the production composition —
`HttpArtifactSource` over the real network, the shipped index, the planner, step resolution
and the executor: **nginx** (archive, `strip 1`, rendered `nginx.conf`, `defineService`),
**php** (`strip 0`, rendered `php.ini`) and **composer** (`placeArtifact`, rendered `.bat`,
`Shared`). Verified by looking, not by return codes: `php.exe -v` reported 8.2.33 and `php -m`
listed the extensions, **which proves the rendered `extension_dir` actually resolved**;
`nginx -v` reported 1.31.3; `composer.bat --version` ran on the installed PHP. Removal deleted
every root, forgot every record and deregistered every service; a reinstall came back
`FromCache=true`, so the cache-hit branch is exercised too. Git's cross-host redirect follows
and verifies. MySQL refuses **before downloading a byte** — CR-31 holds.

**And it found what the suite could not.** The rendered `nginx.conf` was **mangled**: nginx
reads a backslash inside a quoted string as an escape, so `\r` in `\root` became a carriage
return and `\n` in `\nginx` became a newline. This Package's versioned root **always** contains
`\nginx`, so **nginx could never have started, on any machine, for any user**. The same class
hits Apache's `ServerRoot`/`DocumentRoot` and MariaDB's `datadir` — the new offline test fails
for **10 of the 16 shipped versions** without the fix. Nothing could see it: planning and
resolution produce strings and never render, the existing render test proves which *names*
resolve and says nothing about what they resolve *to*, and **no test had ever asked an
installed program to read what was written for it**.

**What genuinely remains unproven, listed so it is not confused with the above:** service
registration and start (the registry was faked, so the elevated helper and the generic host
never ran, and no page has been served) · real `PATH` registration · **`runInstaller` — `git`
is the only shipped shape whose install step has never executed** · `update` and CR-25's
configuration carry-forward · and the rollback path, because every operation succeeded and no
restore point was ever restored.

**And one defect this proves the suite could not see.** `php.ini.template` wrote a word in
braces inside its own header comment; the renderer cannot tell a comment from a directive, so
**PHP could not be installed or repaired at all**. Nothing caught it because planning and
resolution never render — the defect was reachable only by executing an installation, and no
test executed one. Found by a new test that pushes every shipped template through the
production renderer.

---

## ⚠️ Eighteen rows were marked ✅ against a completion test they do not meet

`13` §5.1 divides slices into **capability (C)**, **foundation (F)** and
**verification (V)** precisely because "done" means different things, and §5.3 gives
each its own test. For a capability slice, rule 5 is one sentence:

> **5. The capability is reachable and observable in the running application.**

`13` §1.4 principle 4 says the same thing twice more — *"a capability that is
implemented in the Core but not reachable by the user is not counted as complete"*
and *"every capability slice carries its own view. No phase has a separate 'views
and ViewModels' item."*

**`Views/` contains three files: Home, Settings and the shell.** Every capability
slice from 2.8 onwards was marked ✅ with its Core half built, tested and registered,
and **no view at all**. That is eighteen rows: T-208 through T-214, T-302, T-304
through T-307, T-310, T-402 through T-405, and T-503. All are now 🟡, and what is
built for each is described in its wave below.

**Nothing was lost and nothing was overstated about the code** — the persistence,
the module logic and the tests are real and are what the 🟡 records. What was wrong
was the mark, and it was wrong in the direction this board is least able to survive:
a plan whose own numbering says a phase is finished when the user can use it, and a
board reporting three finished phases the user cannot open.

**This was not inherited. It was repeated** — T-307 was marked ✅ against slice 3.7,
a **C** slice, on the day this note was written. The rule that follows is Working
Rule 8.

**What this does not change:** foundation slices are unaffected. Wave 1 is sixteen
`F`/`BLD`/`PRS` slices and stands; T-200 through T-207, T-301 and T-401 are `F` and
stand. Their test is §5.3 rules 7–8 — an automated test and a named consumer — and
they meet it.

**Wave 2 is complete — 15 of 15.** Every request that gated it was answered on 2026-07-31
and recorded in `14` §21 **before** any code was written against it (Rule 15): CR-12,
CR-14 and CR-23 first, then CR-5, CR-6 and CR-22.

**No task in this wave is gated, and none is open.** One new request was raised while
answering another — **CR-25**, whether an update carries the previous version's
configuration forward — and it gates the *update* slice, which is Phase 2's remaining
scope rather than a task on this board. A second was raised while closing this wave's
last two 🟡 rows — **CR-45**, whether a discovered installation can be registered — and
it gates nothing: Discover stands as a complete, honest, read-only answer either way.

**Two shipped Packages are now demonstrable; three are still not.** The two
shipped-content gaps were never code defects, and on 2026-08-01 they were closed for the
two Packages added that day and deliberately left open for the three that were already
here:

| Package | `versions[].source` | Integrity entry | Can be retrieved |
|---|---|---|---|
| `node` | ✅ absolute HTTPS at nodejs.org | ✅ published, from `SHASUMS256.txt` | ✅ |
| `composer` | ✅ absolute HTTPS at getcomposer.org | ✅ published, from `composer.phar.sha256sum` | ✅ |
| `php` | ✅ absolute HTTPS at downloads.php.net | ✅ published, from `sha256sum.txt` — 8.3.33 and 8.2.33 | ✅ |
| `mariadb` | ✅ absolute HTTPS at archive.mariadb.org | ✅ published, from `sha256sums.txt` — 11.8.8 and 11.4.4 | ✅ |
| `git` | ✅ absolute HTTPS at github.com | ✅ published, from the release page | ✅ |
| `mysql` | ✅ absolute HTTPS at cdn.mysql.com | ⛔ placeholder — Oracle publishes MD5 only (**CR-31**) | ⛔ refuses |

**Six Packages, nine integrity entries, one placeholder.** Five are retrievable and
`mysql` is not, deliberately — see CR-31. **None of the five has actually been
downloaded yet:** two of the locations redirect across hosts (`downloads.php.net` is
itself the target of `windows.php.net`'s 302, and GitHub's release download goes to
`objects.githubusercontent.com`), and whether `HttpArtifactSource` follows a cross-host
redirect is untested. That is the next thing to find out.

**The three ⛔ rows were not fixed and must not be fixed by guessing.** Publishing an
entry means reading the digest from the vendor's own checksum document for that exact
file; anything else — a hash computed locally, a hash from the same origin as the
download — makes the trust chain decorative (C45). An installation path that appears to
work while verifying nothing is the one outcome worse than one that refuses.

**Both halves are load-bearing together**, and the planning suite now asserts the pair:
every version whose index entry is published must also carry an `https://` location.
A digest published against a bare file name would verify a file no retrieval can reach.

**Gate status** (`14` §20.1): G14 ✅ · G12 ✅ for Wave 1 · G1, G6, G7, G13 still
fail, each on an open decision rather than on missing work.

---

# Wave 0 — Decisions

**2026-12-23 — CR-26 is answered** and no longer blocks anything.

**2026-12-22 — four answers:** CR-31, CR-49, CR-50 and CR-51. CR-52 followed on 2026-12-23.
That makes 42 of 52 answered, four blocking (CR-8, CR-21, CR-26, CR-44) and six not. **CR-41 was reopened the same day**: `apache`
and `mysql` both install now. The counts and the Apache and MySQL text below predate this.

`DEC` · Not code. These are the questions `14` §21 records, ordered by the wave they
release. **Thirty-seven of the forty-eight are answered, and every one of the eleven that remain
is here** — five blocking and six not. Counted from the table, not carried forward. **CR-40 was answered and built on 2026-08-02**, and
**CR-33 was answered the same day**; **CR-42 joined this list out of the CR-40 work**, blocked
nothing, and was answered and built the same day it was raised. **CR-46 joined it on 2026-08-13**
and did not add a gap — it named one that had been standing since 2026-08-01 under an answered
request's number (see T-309). **CR-43 and CR-46 were both answered by the owner on 2026-08-13**,
which is what took the blocking count from seven to five.

**The total moved from forty-six to forty-seven the same day, and no new question was asked.**
Two different requests had been raised under the number 43 — this board's CR-43 on 2026-08-06,
and the Session 0 service-host defect on 2026-08-02, in a concurrent line of work. `16` recorded
the collision when it appeared and left it as a loose end. It is resolved here: the Session 0
defect is **CR-47**, it has the register row it never had, and it is answered and built. The
count grew because a request that always existed is now counted.

The five blocking, and what each holds: **CR-21** holds T-311; **CR-26** holds automatic
project-type identification; **CR-8** holds T-604 to T-606 — **and now also the service host,
which is a binary this project signs rather than verifies** (the deliverable and signing posture
are decided; only which certificate remains); **CR-31** holds MySQL's installability; **CR-44**
holds T-501's fifth health category, Missing Project Dependency, which stays `NotAssessed`
until the Health Manager has an edge into the Project Manager. ~~**CR-43** and **CR-46**
together hold T-308's Project half, and CR-46 alone holds T-309.~~ **Both were answered on
2026-08-13** — CR-43 as a Category A capability contract that grants the Project Manager no new
edge, CR-46 as dependency-derived order with failure contained to the failing service's
dependency closure. ~~**T-308's Project half and T-309 are no longer blocked on a decision; they
are unbuilt**, which is a different row mark and a different kind of work.~~ **Both were built
later the same day and both rows are ✅** — see T-308 and T-309. The six that block nothing are
CR-10, CR-19, CR-27, **CR-38**, CR-45 and **CR-48**, the last raised out of building CR-43's and
CR-46's answers: a Project's Stop takes down services a Project sharing its Environment is still
using, and whether that should be warned about or reference-counted is a product answer.

**CR-36, CR-37, CR-39 and CR-42 were answered and built on 2026-08-02**, leaving six
not-blocking decisions where there were ten. **A round of this file withdrew that claim as
"stale" and it was the withdrawal that was wrong** — `14` §21 records all four as *ANSWERED by
the owner 2026-08-02*, `16` logs the build at `1288 → 1313 passing`, and the code carries each
answer: `JobObject.cs`, `InstallRootAccess.cs`, `defineService`'s `environment` map in
`php.json`, `DeclaredRuntimeAddressSource.cs`. What was actually stale were **the four rows
below**, which still read "not blocking — raised" months after the answers shipped — the same
"rows behind itself" defect this section warns about, and the reason a narrative must never be
reconciled *downward* to a row it contradicts. Both are corrected here, in the direction the
code supports. CR-38 remains the only *invented* value still open: no other not-blocking
decision is a default an implementation chose in a document's silence.

**Not one blocking decision now stands between this project and buildable work.** CR-21 and
CR-26 gate features nobody has started; CR-8 gates delivery; CR-31 gates one catalog entry
that already refuses honestly; CR-44 gates one health category that already reports
`NotAssessed` rather than guessing. Everything else that remains is code.

**Deferred is not open, and the two are not interchangeable.** Redis (CR-33) and Apache
(CR-41) are *answered* — the answer was "not now". MySQL's installability (CR-31) is not: it is
still open, with three ways out on the table and no named condition that reopens it, which is
why it is counted among the blocking five above rather than here. A deferral carries a reason
and a **named condition that reopens it**, and §4 holds the two that qualify, because the way
a deferral becomes a silent cancellation is by living nowhere anyone reads.

**This table was three rows behind itself when that was noticed** — CR-39, CR-40 and CR-41
existed in `14` §21 and in the code, and none of them was here. The sentence below has warned
about exactly this twice; the failure this time was not the count but the rows, which is worse,
because a missing row is invisible while a stale number is merely wrong.

**The three that blocked nothing were all from one day, and none of them was cosmetic.** CR-36
was a privileged service running an image a standard user can replace. CR-37 was a screen that
would be truthful and misleading at the same time. CR-38 is a port number an implementation
chose because no document had. They blocked nothing because the code refused, reported, or
worked either way — not because they did not matter, and **two of the three were answered and
built on 2026-08-02**, which is what "not blocking" is supposed to lead to rather than replace.
CR-38 is the one still open.

**The Service Manager is no longer blocked by anything.** CR-3, CR-16 and CR-34 all closed
on 2026-08-01, in that order and each because the one before it moved.

**Three left this list on 2026-08-01, and one joined it answered.** CR-3 — registered
Windows services, once CR-13 revision 2 removed the constraint its previous answer rested
on. **CR-16** — the user starts a service, and the wiring is a rendered configuration file.
**CR-32** — the owner chose to write the machine block rather than only report the shadowing,
which is what CR-13 revision 2 exists to do; its row said "open" for a round after the code
that answers it shipped. And **CR-35** was raised and answered in the same round: PHP is
bound to a web server by a configuration file, the way XAMPP does it.

**Counted rather than remembered.** Three rounds running, this sentence has been a round
behind the table — nineteen of twenty-seven, then twenty-two of thirty-one, then thirty-four of
forty-two, each stale when written. The table below is the authority; this sentence is derived from it and is re-derived
every time it changes. **CR-27 appeared twice in that table with two framings and two waves; it
is now reconciled to the single Wave 2 row below** — the fuller framing, which also carries what the
removed Wave 4 row said (that the question is which of several named directories a download goes into).

| # | Decision | Releases | Status |
|---|---|---|---|
| CR-7 | Language scope and right-to-left | Wave 1 | ✅ Arabic + English, full RTL |
| CR-9 | Automated test project | Wave 1 | ✅ Authorized |
| CR-11 | Logging library | Wave 1 | ✅ Serilog, named in two places only |
| CR-20 | Platform toolchain | Wave 1 | ✅ .NET SDK 10.0.302 confirmed |
| **CR-4** | Services on application exit | Wave 1 + 3 | ✅ Stop what the application started, and only that. No prompt, bounded. **Revision 2, 2026-08-01:** unchanged for child processes; a **registered** Windows service is left alone on exit — the application installed it, Windows owns its lifetime, and stopping it because the user closed a window would overrule a start type the operating system records as theirs |
| **CR-13** | Elevation and machine-modification boundary | Wave 1 | ✅ Standard user, never elevated. User-scoped boundary — see `14` §21 |
| **CR-18** | Single instance | Wave 1 | ✅ One per user; a second launch activates the first and exits |
| **CR-1** | Package declaration format | Wave 2 | ✅ `17-PACKAGE_DECLARATION.md` — **seven** step kinds, demonstrated on **four** shapes. The seventh (`placeArtifact`) was added 2026-08-01 for a tool distributed as one already-runnable file, which is the reviewed code change CR-1's answer always said such a tool would cost |
| **CR-17** | Existing-installation detection | Wave 2 | ✅ Two-stage: locate read-only from three sources, then confirm by probe |
| **CR-6** | Definition of the Official Repository | Wave 2 | ✅ Answered |
| **CR-12** | Operation History versus the log | Wave 2 | ✅ Answered |
| **CR-14** | Package removal semantics | Wave 2 | ✅ Answered — retention wins over the install boundary |
| **CR-22** | Package source during Wave 2 | Wave 2 | ✅ Answered |
| **CR-23** | Restore-point policy | Wave 2 | ✅ Answered — repair and remove only; update installs into a new root |
| **CR-25** | Update carries configuration forward | Wave 2 | ✅ Answered — carried forward, unaccepted keys reported |
| **CR-2** | Environment System ownership | Wave 3 | ✅ A tenth module, `14` §6.10 |
| **CR-5** | Store for Project and Package configuration | Wave 2 + 3 | ✅ JSON — Package inside the versioned root, Project outside the source tree |
| **CR-15** | Environment compatibility criterion | Wave 3 | ✅ Answered |
| **CR-24** | Environment-to-Project cardinality | Wave 3 | ✅ Answered by deletion — no back-reference |
| **CR-3** | **Service control mechanism** | Wave 3 | ✅ **Answered 2026-08-01 — registered Windows services, through the elevated helper.** The earlier "child processes" answer rested on CR-13's refusal of elevation; CR-13 revision 2 removed that premise, so the answer was **retaken rather than reused**. A service is registered with the Service Control Manager, may start at boot, and survives the application closing; registration and deregistration are two new closed verbs on the helper. **Three consequences to build:** removal must deregister (or Windows retries a broken entry every boot) · a failed registration must be undone in-operation (Rule 13) · `defineService` cannot express a service name, display name, start type, account or registration method — **CR-34** |
| **CR-34** | **How a service gets registered** | Wave 3 | ✅ **Answered 2026-08-01 — one generic service host, from the start.** Raised with CR-3 and answered the same day. Not every executable can be a Windows service: SCM kills a program that does not answer its protocol, which is why hosts exist. The rejected alternative — registration fields plus a kind in the declaration — **does not solve the problem**: Apache and MySQL register themselves, nginx and `php-cgi` never will, so it ends with *both* mechanisms and the difference between tools in a code path. **To build:** `defineService` gains service name, display name, start type and account — **and no `kind`**, an absence a conformance test should protect · the service name is **derived** by the application, not declared, so two packages cannot collide and a stranded entry is identifiable · two more closed verbs on the elevated helper · crash detection reported, not assumed. **Price, kept visible:** a binary this project produces has no vendor digest and never will — it is not an artifact, is never retrieved or cached, and its provenance is the application's own, which makes it **CR-8's** problem and not §12.6's |
| **CR-33** | **Redis has no official Windows build** | Wave 4 | ✅ **Answered 2026-08-02 — deferred *pending a solution*, not dropped.** The owner's wording is part of the answer: *defer until we see a solution, keep it on the list of deferred things, return to it after the updates.* So it stays owned. **Three obligations follow from "deferred" rather than "rejected":** the catalog carries **one visible line** saying why, because a developer who finds nothing concludes the application is unfinished while one who finds a sentence has learned something true · it lives on the **Deferred register (§4)**, not in a task that quietly ages · and the condition that reopens it is **specific** — an official native Windows build, or this project adopting WSL/containers as a supported shape. "When someone has time" is how a deferral becomes a silent cancellation. Original request follows. ⛔ **Was: open — raised 2026-08-01, verified against the vendor.** Redis is not officially supported on Windows and the documentation directs users to WSL2, so any entry ships something else: the abandoned Microsoft port, a compatible product such as Memurai (which must then be named as itself, not as Redis), or deferral until WSL/containers are supported. **Recommended: defer, with a visible line saying why.** Gates task #18 |
| **CR-16** | **Meaning of "start required components"** | Wave 3 | ✅ **Answered 2026-08-01 — the user starts a service, and the wiring is a rendered configuration file.** (a) Web-server configuration **is** written, and by `renderTemplate` like every other configuration this solution produces — no workflow learns what a web server is. (b) The `hosts` file is **not** touched in Version 1; that half needed no decision, because declining to write a machine-wide file outside CR-13's boundary is the answer that requires no permission. A Project is reached at `http://localhost:{port}`. **Nothing starts implicitly** — not on opening, selecting or registering a Project; the Service Manager records who asked, which is the fact CR-4 needs at shutdown |
| **CR-35** | **How PHP is bound to a web server** | Wave 3 | ✅ **Raised and answered 2026-08-01 — a configuration file, as XAMPP does it.** Task #17 had recorded this coupling as unraised and refused to invent it. The binding is **data, not code**: a template beside the declaration (L2), rendered into the web server's own configuration, consuming `{port}` and the document root over CR-29(b)'s supplied-value channel. It belongs to the **web server's** declaration — that package owns the file, PHP is what it points at. **One half open:** whether a template may name another package's installed path, which `fastcgi_pass` needs and which is a fact about an installation, not a constant |
| CR-21 | Development Profiles — owner and definition | Wave 3 | ⛔ Open — gates T-311 |
| **CR-26** | **Project type identification — markers and catalog** | Wave 3 | ✅ **Answered by the owner 2026-12-23 and built.** Five kinds, as shipped data. See `14` CR-26 |
| **CR-44** | **Health Manager has no edge into the Project Manager** | Wave 5 | ⛔ **Open — raised 2026-08-09 while building T-501's fifth category.** Unlike Unavailable Service (closed the same day — the edge was already granted, only unused), no edge licenses the Health Manager to ask the Project Manager anything, so Missing Project Dependency stays `NotAssessed` by design rather than by oversight. Wave 3's `VerifyRequirementsAsync` now supplies exactly the fact this category needs. **Recommended:** a narrow, read-only query edge, same shape as the one just drawn for Service Manager. Full reasoning in `14` §21 CR-44 |
| **CR-29** | **Two facts an operation plan asks for that nothing can establish** | Wave 2 | ✅ **Answered and built 2026-08-01.** (a) `IDeclaredRequirementSource` (L2 projection) + `IVersionManager.DependantsAsync`; the screen's standing "cannot list what this breaks" notice is gone, replaced by the real answer. (b) `IAppPaths.PackageDataDirectory` + `IVersionManager.DataRoot`, keyed by Package and never by version. **One half still open:** the planner member reporting which placeholders an operation requires — until it exists an install needing `{port}` fails during resolution rather than being refused before approval |
| **CR-30** | **Package placement — `shared` versus `managed`** | Wave 2 + 3 | ✅ **Answered and built 2026-08-01; the CR-13 refusal was confirmed by the owner.** Declared field on `17` §3.1, closed to two values. `node`, `composer`, `git` are `Shared`: one user-scope program directory (`%LOCALAPPDATA%\Programs\DevServer`), no version component in the path, previous version forgotten only after the new one is in place, registered on the user's `PATH` under `HKCU` only. `Managed` is unchanged and `03`'s isolation still holds for it. **⛔ An install under `C:\Program Files\…` is reported, never modified and never duplicated** — writing there needs elevation. **Not built:** `Shared` update extracts over the old directory rather than installing to a temporary root and swapping, so files only the old version had survive |
| **CR-32** | **The user's `PATH` loses to a machine-wide installation** | Wave 2 | ✅ **Answered and built 2026-08-01 — raised from a user report, and it contradicted CR-30.** Windows composes the search path as the machine block *then* the user block, so an entry this application writes can never outrank `C:\Program Files\…` or `C:\ProgramData\…`. CR-30 claimed the registered version "is the one that resolves"; that holds only where no machine-wide copy exists. Verified on the reporting machine. **Two of the three ways out were taken together, and the owner chose the second:** the shadowing is reported on the package panel, *and* CR-13 was reopened — revision 2 ships an elevated helper that writes the machine block, which is what `TakePrecedenceCommand` calls. The claim was not withdrawn; it was made true. Two smaller defects found with it were **fixed**: a removal no longer leaves its `PATH` entry behind, and `composer` still needs a rendered `.bat` because a bare `.phar` is not runnable by name |
| **CR-31** | **MySQL has no digest this build can use** | Wave 2 | ✅ **Answered by the owner 2026-12-22 — verify Oracle's own PGP signature. Built the same day; `mysql` installs.** Original request follows. Oracle publishes MD5 on the download page and no SHA-256 anywhere readable; retrieval implements SHA-256 and refuses every other algorithm by name; a locally computed digest is same-origin and verifies nothing (C45). So `mysql` is declared, appears in the catalog, and **refuses at retrieval by design**. Three ways out: implement MD5, implement signature verification against Oracle's published key, or leave it declarable and uninstallable |
| **CR-28** | **Does repairing a Package retrieve its artifact?** | Wave 2 | ✅ **Answered 2026-08-01 — yes, by the same path an installation uses, under one approval that names the retrieval.** Raised because **no shipped Package was repairable**: all three declare a repair step that acts on the artifact (`extractArchive` ×2, `runInstaller` ×1) and repair retrieved nothing. Cache-first and verification are inherited from Rule 6 rather than re-decided; a second consent prompt was rejected under C23 |
| **CR-36** | **A privileged service running an image the user can replace** | Wave 3 | ✅ **Answered and built 2026-08-02 — the third way out: the elevated helper tightens the access control on the installed root at registration** (`InstallRootAccess.cs`; `service-register` removes the interactive user's write on the root and `service-deregister` puts it back, so an unelevated removal still works). It changes neither CR-5 nor CR-13, and is confined to the verb that already runs elevated. Full reasoning in `14` §21 CR-36. Original request follows. ⬜ **Was: not blocking — raised 2026-08-01 while building T-308.** CR-3 registers a Windows service, CR-34 makes it one generic host image, and CR-5 and CR-13 put that image, the tool it launches and the data directory under the user's own profile. A `LocalSystem` service running out of a directory its own user can write is a local elevation of privilege at the next start or the next boot. **No mitigation is free:** `LocalService` and `NetworkService` cannot read the data directory, a named account needs a password this application will not handle, and moving the root under `C:\Program Files` reopens CR-13. Shipped with `localSystem` and the exposure written down. **Recommended:** have the elevated helper tighten the access control on the installed root at registration — the only option that changes neither CR-5 nor CR-13 |
| **CR-8** | **Distribution, signing, self-update** | Wave 6 | ⛔ **Open — narrowed 2026-08-02, still the owner's to decide.** The deliverable is an **installer** (MSIX eliminated for this app); there is **no free trusted signing path** because the project is **closed source** (owner, 2026-08-02), so SignPath Foundation is out — leaving a paid OV certificate or shipping unsigned now; **self-update is deferred from V1**. Which paid route, or ship unsigned, is the owner's call. Full reasoning in `14` §21 CR-8. Still gates T-604, T-605, T-606 |
| **CR-41** | **Who is the vendor for Apache on Windows** | Wave 3 | ✅ **Reopened by the owner 2026-12-22: Apache Lounge, and `apache` installs.** The entry must move with each Apache Lounge release, which deletes the one before. The earlier answer follows. **Answered 2026-08-01 — deferred, by the owner's own test rather than by a vote.** Asked to choose, the owner set a test instead: *find where XAMPP gets its Apache, take that or newer — if there is a problem, defer.* **XAMPP does not compile Apache on Windows**; `ApacheFriends/xampp-build` downloads Apache Lounge's prebuilt zip, and its other path is a 302 to the same host — so the test converged on the vendor `apache.json` already declares, and strengthened it (the builder is an ASF committer). Then the second half fired, and **the decisive fact was mechanical, not governance**: Apache Lounge does not retain prior builds — the exact artifact XAMPP 8.2.12 was built from is gone, and so is the version its build repo currently targets, so **XAMPP's own build system could not rebuild XAMPP today**. For a catalog that pins versions that means entries rot on someone else's schedule; a missing file there answers **HTTP 200 with HTML**, so the rot would surface as a digest mismatch that reads like tampering. Also: XAMPP is ten releases and 52 CVEs behind, and the PGP signature is over SHA-1. **Nothing had to be undone — what shipped already was the deferred state**: Apache appears, configures, declares its service and refuses to install |
| **CR-40** | **Nothing starts `php-cgi`, so both web servers answer 502** | Wave 3 | ✅ **Answered 2026-08-02 and built the same day — PHP declares its own `php-cgi` service, and every boundary stays where it was.** **Built:** the step is in `php.json`'s three operations with a suggested port; the bind switch was read from PHP's own manual rather than recalled; consequence 1 is `service.requirement_not_running` on `ServiceReport`, answered only by the batch status member because the fact is about two installations at once, shown as a warning-coloured `Impaired` light and a sentence above the fold on both screens; consequence 4 is a theory over every shipped declaration that declares a service; consequence 2 is asserted over the catalog and **CR-39 was not closed to get there**. `1216 → 1234 passing, 0 warnings`. **CR-42 was raised out of it** — the tool reads an environment variable this format cannot express. One PHP process serves every web server. **What decided it was not elegance:** the two alternatives each bought one start button and each paid by making PHP *invisible* — not on the Services screen, not startable, not diagnosable when a page fails — and one of them reproduced a defect this project knows by name, a service defined by nginx **inside PHP's folder** surviving PHP's removal and retried by Windows every boot. **Five consequences:** two services must be started, so the screen must say when a server is running without PHP — 502 is the tool's answer, not this application's · the port must agree across two packages, which makes **CR-39** load-bearing · one `php-cgi` means one PHP version for every site · removing PHP removes its service, which CR-3(a) already required · PHP becomes a package that *runs*, usable without any web server. **Recorded so it is never fixed in the wrong place:** Windows has no PHP-FPM, `php-cgi` serves one request at a time per process, and if that is ever solved it is solved in a declaration, never by teaching the Core what a worker pool is. Original request follows. ⛔ **Was: open — raised 2026-08-01 while declaring the web servers, and it is the first thing a real user meets.** `17` §3.5 rule 1 confines `defineService` to the declaring package's own root, so a web server cannot register a service for PHP — and `php.json` declares no service of its own. Both servers therefore start, serve static files, and fail every dynamic page. Three ways out, each touching something already decided: **PHP declares its own `php-cgi` service** (the standard deployment — one process serves both servers — but the address must then agree across two packages, which is CR-39) · a declaration may define a service in **another package's root** (weakens the boundary rule) · the **host runs `php-cgi` as a second child** (the host supervises exactly one child by design, and a second would reintroduce per-tool variation). **Recommended: the first.** Gates task #22 |
| **CR-42** | **A service configured by an environment variable, which `defineService` cannot carry** | Wave 3 | ✅ **Answered and built 2026-08-02 — the first way out, not the cheapest: `defineService` gains an `environment` map** and `php.json` declares `PHP_FCGI_MAX_REQUESTS=0` on all three operations (`DefineServiceStep.Environment`, `ServiceEnvironmentTests`). The third option — establishing the built-in value and calling it acceptable — was rejected because it documents the symptom instead of removing it. Full reasoning in `14` §21 CR-42. Original request follows. ⬜ **Was: not blocking — raised 2026-08-02 while building CR-40's answer, and raised rather than settled inside it.** `php-cgi` decides how many requests one process serves before it exits from an **environment variable** — PHP's own IIS instructions set it explicitly rather than trusting the built-in value, and `ini.core` documents two `fastcgi.*` directives and nothing that substitutes for it. `defineService` carries an executable, arguments, a readiness probe and CR-34's four registration fields, and **`17` cannot express an environment variable for a service**; the generic host passes on its own environment and no declaration reaches it. A user would meet a listener that stops on its own after some number of requests, the host following its child out, and `service.terminated_unexpectedly` beside a `Stopped` row — correct, and pointing at nothing they can act on. **Three ways out:** an `environment` map on `defineService`, reviewed on the seventh-step-kind terms · declared variables passed as host arguments, which is the same field in a different file · **or establish what the built-in value actually is on the shipped builds and decide it is acceptable** — the only free one, and the one nobody has done because it needs a machine rather than a document. **Not blocking:** before CR-40 there was no service at all |
| **CR-43** | **Which module resolves a Project's supplied Packages into startable services** | Wave 3 | ✅ **Answered by the owner 2026-08-13 — the third option, the one the request recommended: a Category A capability contract belonging to no module.** `IProjectServiceResolver` answers a Project's `ServiceSubject` list; `ModuleEdgeTests.PermittedEdges["ProjectManager"]` stays at its three entries and §6.11 gains no line. The two rejected options were rejected for their cost: two more edges makes the module `02` scoped narrowest into one of the widest, and a Package Manager member resolving both facts puts Configuration Manager knowledge inside the Package Manager to avoid drawing a line on a diagram. Recorded in `14` §21. ~~**Answered is not built** — T-308's Project half is unblocked, not done.~~ **Built the same day**: `IProjectServiceResolver` and `ProjectServiceResolver` exist, `ProjectStarter` uses them, T-308 is ✅, and the permitted-edge list is unchanged — which is the decision, held by the conformance test. Original request follows. ⛔ **Was: Blocking — raised 2026-08-06 while closing T-304's gap, and raised rather than worked around.** *(Mark corrected 2026-08-13: this row read ⬜ while its own last sentence and `14` §21's blocking column — "Yes — Phase 3 (slice 3.8, Project half)" — both said it gates work. A row cannot gate a slice and block nothing.)* `ProjectEnvironmentAssigner` (CR-24) now stores which Environment a Project needs — the field `14` §6.10 named as "a gap in `13`, not a decision" — but starting one of that Environment's supplied Packages needs an `InstallationRecord` (Version Manager) and resolved configuration (Configuration Manager) to build the `ServiceSubject` `IServiceOperations.StartAsync` already accepts, and §6.11 grants the Project Manager neither edge: only Package Manager, Service Manager and now Environment Manager. `ServicesViewModel.ReadSubjectsAsync` proves the shape works today from the presentation layer, where both are reachable — this is a module-boundary question, not a missing feature. **Three ways out:** two more Project Manager edges · a Package Manager member that resolves both facts at once, the shape T-307's own edge already takes · **or** a Category-A capability contract belonging to no module, the shape `IDeclaredServiceSource` already uses. **Recommended: the third.** Gates T-308's Project half |
| **CR-39** | **A supplied value the application could offer and does not** | Wave 3 | ✅ **Answered and built 2026-08-02 — the first option: a member answers an installed Package's service address, and the configuration screen proposes it** (`DeclaredRuntimeAddressSource`, `DeclaredRuntimeAddressTests`); the invented `runtimeAddress` defaults were removed with it, leaving the supplied placeholder alone. The alternative — declaring that a cross-package value is typed by hand — was rejected under Rule 12, which exists for the application asking the user for something it already knows. Full reasoning in `14` §21 CR-39. Original request follows. ⬜ **Was: not blocking — raised 2026-08-01, and it is CR-35's open half made concrete.** A web server's `fastcgi_pass` must point at where PHP actually is, which is a fact about an installation and not a constant. It is correctly **supplied** and never hard-coded — but it is not **offered**: no contract answers "where is package X installed" for a *different* package, so the developer types a fact the application already holds and can get wrong. Not blocking because a typed value works; worth answering because a value the user must supply from knowledge the application has is a defect wearing a text box |
| **CR-37** | **A killed host orphans its child** | Wave 3 | ✅ **Answered and built 2026-08-02 — the Job Object.** The service host creates one with `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE` and assigns its child to it (`JobObject.cs`, driven by a real kill test), so a host that is *killed* rather than stopped takes its child down instead of orphaning a process that keeps the port — the orphan becomes impossible rather than merely reported, which neither other option could reach. The two diagnosability gaps were fixed alongside it. Full reasoning in `14` §21 CR-37. Original request follows. ⬜ **Was: not blocking — raised 2026-08-01 while wiring the service host.** No Job Object, so a host *terminated* rather than stopped leaves the child holding its port. The screen then says `Stopped` and `TerminatedUnexpectedly` — **both true, and together misleading**: silent about the orphan, and the next start succeeds at the SCM while the child fails to bind. Two gaps make that undiagnosable and are worth fixing either way: a port already in use is indistinguishable from a slow start, and nothing relates "port held" to "no service of ours running". **Recommended: the Job Object** (~60 lines of interop in a privileged image, which is why it is asked rather than added) |
| **CR-38** | **A suggested default no document states** | Wave 2 | ⬜ **Not blocking — raised 2026-08-01, and recorded because an implementation decided it.** The `defaults` map itself is a *correction*: `17` §4.2 already says MariaDB's default port is 3307 and the format could not express what the document stated. What does not stand on its own is **`mysql` being given `3308`** — no document names that value; it was chosen because two declarations may not suggest the same port and 3307 was taken. One line of JSON either way |
| **CR-45** | **A discovered installation cannot be registered** | Wave 2 | ⬜ **Not blocking — raised 2026-08-09 while wiring T-208's Discover command.** CR-17 answers how an existing installation is found; this is what its answer does next. `InstallationRecord` requires `DeclarationRevision`, `InstalledAt` and `CreatedPaths` — none of which a pre-existing installation this application did not perform can honestly supply, so inventing them to register the find would misrepresent what this application did (Rule 16, C26). **Recommended:** discovery stays a pure query; a user who wants it managed runs Repair or Install deliberately, which already carries a real record. Full reasoning in `14` §21 CR-45 |
| **CR-46** | **What activating an Environment means — order, failure, rollback** | Wave 3 | ✅ **Answered by the owner 2026-08-13, in three parts.** **(a) Order is derived, not declared** — topological order over the declared dependencies `IDeclaredDependencySource` already reports (built for T-210), with the `Supplies` list order settling ties; `SuppliedPackage` gains no rank field, and deactivation is the reverse. **(b) A failure stops the failing service and its dependency closure; everything else continues** — not a rollback, which would discard correct work, and not a blind continue, which would start a web server against a database that is not there. **(c) A partly activated Environment reports `Stopped`, and no new state is needed** — checked against the code, not assumed: `EnvironmentValidator.Observe` already decides a partial observation reports `Stopped`, deliberately, because *"the answer whose next action (activate) is the right one"*. So activating again retries what failed and leaves what runs alone. Recorded in `14` §21. ~~**Answered is not built** — `ActivateAsync` still refuses under `environment.activation_unavailable` until the workflow exists.~~ **Built the same day**: `EnvironmentActivator` and `ServiceSweep` implement all three parts, `StartOrder` is the derived order, `environment.activation_unavailable` and the test asserting it are gone, and T-309 is ✅. Building (b) added a fifth outcome the answer did not have a word for — a take-down that is *refused* is not a take-down, and is reported as `environment.activation_stranded` rather than as reversed. Original request follows. ⛔ **Was: Blocking — raised 2026-08-13 while auditing Wave 3's remaining rows.** T-309's refusal had named **CR-3** as its reason since 2026-08-01, the day CR-3 was answered. A service *is* decided — a registered Windows service the Service Manager can start. What is not is that an Environment supplies **several** Packages: nothing states the start order (`SuppliedPackage` carries no rank), what an activation reports when the third of four fails (`05`'s five states are closed and none says "partly running"), or whether the two that started are stopped again. **Not CR-43 restated** — CR-43 asks which module may obtain a `ServiceSubject`'s facts, this asks what the workflow does with them; both gate T-309 and neither answers the other. Full reasoning in `14` §21 CR-46 |
| **CR-47** | **The service host never starts on a real machine: `AllocConsole` hangs in Session 0** | Wave 1 | ✅ **Answered and built — and it is on this board for the first time on 2026-08-13, because until then it had no number of its own.** Found 2026-08-02 by the first real service registration ever attempted on a machine, in a concurrent line of work, and raised there **as CR-43** — colliding with this board's CR-43, raised 2026-08-06. `16` recorded the collision the day it appeared and left it as *"a loose end for whoever reconciles the two"*; this is that reconciliation, and **the Session 0 defect is what moved**, because the register held the other request and `15`, `ProjectStatus` and §6.10 all cite it by number. The defect: `AllocConsole()` ran inside the hosted service's `StartAsync`, the generic host reports `SERVICE_RUNNING` only after every `StartAsync` returns, and Session 0 has no interactive window station — so the call blocked, the SCM waited its full 30 s (event 7009) and killed the process. **No registered service could start, on any machine, for any tool.** Answered as the recommended option and built: `ChildProcessSupervisor.ConsoleAllocationTimeout` is 3 s, the attempt runs on a pooled thread and is abandoned at the bound, and the stop relay degrades to the CR-37 Job Object's termination. Verified by reading the code 2026-08-13, not recalled |
| **CR-48** | **A Project's Stop leaves the services another running Project needs** | Wave 5a | ✅ **Answered by the owner 2026-12-23 and built.** See `14` CR-48 |
| **CR-49** | **Which account services run under** | Wave 3 | ✅ **Answered by the owner 2026-12-22 — the user's own account, not `LocalSystem`.** Supersedes CR-3. Same service host, registration is a file, no elevation. See `14` CR-49 |
| **CR-50** | **Local addresses** | Wave 5a | ✅ **Answered by the owner 2026-12-22 — `.localhost` first, `.test` second.** See `14` CR-50 |
| **CR-51** | **Local Sites and Local HTTPS in Version 1** | Wave 5a | ✅ **Answered by the owner 2026-12-22 — yes.** `01` and `09` amended to 1.1, R6 narrowed. See `14` CR-51 |
| **CR-52** | **Self-update from GitHub releases** | Wave 6 | ✅ **Answered by the owner 2026-12-23 and built.** A button in the rail, a signed installer, one click. See `14` CR-52 |
| **CR-53** | **One site per Project** | Wave 5a | ✅ **Built 2026-12-23**, carrying out CR-50 and CR-51. See `14` CR-53 |
| **CR-54** | **New versions from each provider** | Wave 5a | ✅ **Built 2026-12-23** on the owner's instruction. See `14` CR-54 |
| **CR-55** | **Ports 80 and 443, and local HTTPS** | Wave 5a | ✅ **Built 2026-12-23**, carrying out CR-51. See `14` CR-55 |
| **CR-56** | **PostgreSQL, phpMyAdmin and Adminer** | Wave 5a | ✅ **Built 2026-12-23** on the owner's instruction. See `14` CR-56 |
| **CR-57** | **A Project is given its Environment** | Wave 5a | ✅ **Answered by the owner 2026-12-23 and built.** See `14` CR-57 |
| **CR-58** | **A terminal with the Project's own tools** | Wave 5a | ✅ **Built 2026-12-23.** See `14` CR-58 |
| **CR-60** | **The runtime version is chosen on the Project** | Wave 5a | ✅ **Built 2026-12-23.** See `14` CR-60 |
| **CR-61** | **A service is controlled on its own row** | Wave 5a | ✅ **Answered by the owner 2026-12-23 and built.** See `14` CR-61 |
| **CR-65** | **A new Laravel or WordPress project in one step** | Wave 5a | ✅ **Built 2026-12-23** on the owner's instruction. See `14` CR-65 |
| **CR-66** | **Databases are backed up on a schedule and restored** | Wave 5a | ✅ **Built 2026-12-23** on the owner's instruction. See `14` CR-66 |
| **CR-67** | **Sites and databases are brought over from XAMPP and Laragon** | Wave 5a | ✅ **Built 2026-12-23** on the owner's instruction. See `14` CR-67 |
| **CR-68** | **What would fix a failure is a button beside it** | Wave 5a | ✅ **Built 2026-12-23** on the owner's instruction. See `14` CR-68 |
| **CR-69** | **One file describes what a Project runs on** | Wave 5a | ✅ **Built 2026-12-23** on the owner's instruction. See `14` CR-69 |
| **CR-70** | **Projects also answer at .test** | Wave 5a | ✅ **Built 2026-12-23** on the owner's instruction. See `14` CR-70 |
| **CR-71** | **MongoDB, and Garnet for what uses Redis** | Wave 5a | ✅ **Built 2026-12-23** on the owner's instruction. See `14` CR-71 |
| **CR-72** | **What pages show with dump() is read in DevServer** | Wave 5a | ✅ **Built 2026-12-23** on the owner's instruction. See `14` CR-72 |
| **CR-73** | **A Project's site can be opened to others for a while** | Wave 5a | ✅ **Built 2026-12-23** on the owner's instruction. See `14` CR-73 |
| **CR-74** | **AI tools can look after the Projects** | Wave 5a | ✅ **Built 2026-12-23** on the owner's instruction. See `14` CR-74 |
| **CR-75** | **Projects first, updates within a line, and a list that can be scanned** | Wave 5a | ✅ **Built 2026-12-23** on the owner's instruction. See `14` CR-75 |
| **CR-76** | **PHP 7.4, 8.0 and 8.1 for old projects** | Wave 5a | ✅ **Built 2026-12-23** on the owner's instruction. See `14` CR-76 |
| **CR-77** | **A Node.js version per Project** | Wave 5a | ✅ **Built 2026-12-23** on the owner's instruction. See `14` CR-77 |
| **CR-78** | **Commands that run with a Project** | Wave 5a | ✅ **Built 2026-12-23** on the owner's instruction. See `14` CR-78 |
| **CR-79** | **Node.js and other programs have an address** | Wave 5a | ✅ **Built 2026-12-23** on the owner's instruction. See `14` CR-79 |
| **CR-80** | **Laravel for Rust** | Wave 5a | ✅ **Built 2026-12-23** on the owner's instruction. See `14` CR-80 |
| **CR-81** | **Search, file storage, and the command line of WordPress** | Wave 5a | ✅ **Built 2026-12-23** on the owner's instruction. See `14` CR-81 |
| **CR-82** | **Active services are the active ones** | Wave 5a | ✅ **Built 2026-12-23** on the owner's instruction. See `14` CR-82 |
| **CR-83** | **One card for each application, whatever versions it has** | Wave 5a | ✅ **Built 2026-12-23** on the owner's instruction. See `14` CR-83 |
| **CR-84** | **A key of its own for a server every web page can reach** | Wave 5a | ✅ **Built 2026-12-23** on the owner's instruction. See `14` CR-84 |
| **CR-85** | **Everything that is downloaded, on one page** | Wave 5a | ✅ **Built 2026-12-23** on the owner's instruction. See `14` CR-85 |
| **CR-86** | **What is on the computer already, and a tray icon that answers** | Wave 5a | ✅ **Built 2026-12-23** on the owner's instruction. See `14` CR-86 |
| **CR-87** | **What is running is seen everywhere, and a download can be paused** | Wave 5a | ✅ **Built 2026-12-24** on the owner's instruction. See `14` CR-87 |
| **CR-88** | **A project that is being made says so, and the Projects page shows one thing at a time** | Wave 5a | ✅ **Built 2026-12-24** on the owner's instruction. See `14` CR-88 |
| **CR-64** | **Mailpit: the mail a site sends stays on this computer** | Wave 5a | ✅ **Built 2026-12-23** on the owner's instruction. See `14` CR-64 |
| **CR-62** | **PHP's extensions and Xdebug are switches** | Wave 5a | ✅ **Built 2026-12-23** on the owner's instruction. See `14` CR-62 |
| **CR-63** | **One page for the logs** | Wave 5a | ✅ **Built 2026-12-23** on the owner's instruction. See `14` CR-63 |
| **CR-59** | **The details of a Package, and settings that take effect** | Wave 5a | ✅ **Built 2026-12-23** on the owner's instruction. See `14` CR-59 |
| CR-10 | Invalid declaration policy at startup | Wave 2 | ⬜ Not blocking |
| CR-19 | Data-access approach | Wave 2 | ⬜ Not blocking |
| **CR-27** | **Is the Local Cache Repository's folder relocatable by the user?** | Wave 2 | ⬜ **Not blocking — raised 2026-08-01 while fixing the cache directory.** CR-6 defines the cache as "the application's own download directory", singular; the definitions file carries a per-repository `directory` a user edits. Version 1 takes CR-6 at its word and **reports** the other reading: a `LocalCache` naming any other folder is refused rather than accepted and ignored. The open question is whether relocation is permitted, and which of several named directories a download goes into. Default configuration unaffected |

---

# Wave 1 — Foundation

**Phase 1.** Exit: the application launches, logs, opens its store, and the user can
change language and theme and see both survive a restart — in both languages, with
the layout mirrored in Arabic.

| ID | Task | Cat | Slice | Gate | Status |
|---|---|---|---|---|---|
| T-101 | Solution, five projects, dependency graph enforced by the build | `BLD` | 1.1 | — | ✅ |
| T-102 | Global error handling on all three channels | `CRS` | 1.2 | — | ✅ |
| T-103 | Structured logging, rolling files, under local app data | `CRS` | 1.3 | — | ✅ |
| T-104 | Composition root: registrations, lifetimes, startup stages 1–6 | `BLD` | 1.4 | — | ✅ |
| T-105 | Architecture conformance checks | `BLD` | 1.5 | — | ✅ |
| T-106 | Application Configuration: load, validate, persist | `CRS` | 1.6 | — | ✅ |
| T-107 | Operational storage: location, creation, schema versioning | `INF` | 1.7 | — | ✅ |
| T-108 | Localization: per-culture resources, culture at shell root | `PRS` | 1.8 | — | ✅ |
| T-109 | Per-monitor DPI awareness in the application manifest | `PRS` | 1.9 | — | ✅ |
| T-110 | Design system: tokens, typography, spacing, control styles | `PRS` | 1.10 | — | ✅ |
| T-111 | Light and Dark themes, switchable at runtime | `PRS` | 1.11 | — | ✅ |
| T-112 | Shell window and navigation | `PRS` | 1.12 | — | ✅ |
| T-113 | Settings screen — first capability slice | `PRS` | 1.13 | — | ✅ |
| T-114 | Shutdown sequence per §15.2, bounded and idempotent | `CRS` | 1.14 | CR-4 ✅ | ✅ |
| T-115 | Elevation posture and single-instance behavior | `BLD` | 1.15 | CR-13, CR-18 ✅ | ✅ |
| T-116 | Reconcile existing code with the corrected documents | `BLD` | 1.0 | — | ✅ |

**Wave 1 is complete.** All sixteen tasks done, all three gates answered, build clean
at 0 warnings, 59 tests passing. G14 passes. The phase closes under the rule in `13`
Approval item 4: gates answered, exit condition demonstrated, every slice complete,
G14 green.

**T-105 detail** — what the conformance checks now enforce, and why each exists:

| Check | Constraint | Catches |
|---|---|---|
| Forbidden project references | C2 | A storage or logging package added to the Core |
| Tool names in `Core` **and `Packages`** | Rule 3, C3 | `if (id == "php")` — the way Rule 3 dies |
| Module edges match `02` | C6 | Repair Manager calling Repository Manager directly |
| Cross-module reach past the published contract | C7 | A type promoted one namespace level to dodge the rule |
| Nine module namespaces only | C8 | A tenth module invented in code |
| Domain vocabulary outside module namespaces | §6.14 rule 3a | `Package` inside Package Manager, which would make every use of it an edge |
| **ViewModels touch no user-interface type** | C9, §7.2 rule 5 | `MessageBox.Show` in a ViewModel — read from method bodies, not signatures |
| Presentation contracts expose no UI type | §6.12 | A contract handing a `Window` back to its caller |
| ViewModels do not reach Infrastructure | §5.3 | A ViewModel opening a connection |

Module-edge checks find nothing today because Wave 1 has no modules. They engage on
the first module namespace Wave 2 creates, without anyone enabling anything.

**T-110, T-111 and T-112 were rebuilt on 2026-08-15 and extended on 2026-08-27, and all
three stay ✅.** Slices 1.10, 1.11 and 1.12 were satisfied before and are satisfied now; what
changed is what satisfies them. The rows are not re-opened, because nothing they claim became
false — but a re-execution this large is not a detail, and a board that records only the mark
would leave the next reader wondering why nine views no longer look like the ones the earlier
entries describe.

**One dictionary became ten.** `Resources/Controls.xaml`, 645 lines holding every style in the
application, is gone; in its place are ten dictionaries named for the role they carry — Tokens,
Icons, Typography, Surfaces, Buttons, Inputs, Selection, Navigation, Menus, Pages — merged by
`App.xaml` in **dependency order**, since a `StaticResource` inside a merged dictionary resolves
only against what is already above it. With `PackageIcons` and `StatusIcons`, which were already
there, `App.xaml` now merges twelve. `Themes/Dark.xaml` and `Themes/Light.xaml` came out of the
rebuild declaring **35 identical keys each** — the count is what matters less than the *identical*:
seven surface levels on warm charcoal, a four-step text ramp, accent
states, semantic and muted pairs, two line weights, and an overlay pair that gives every control
one hover/pressed mechanism instead of one per control.

**The measurable part: 253 literal margins across the nine views, now none.** `git grep` finds a
hard-coded `Margin` on 252 lines before the rebuild and on zero after; spacing comes from a
ranked ladder (tight 4, stack 8, item 12, block 16, group 24, section 32) and from named
page-composition roles — `PageStack`, `SectionCard`, `ListRow`, `ActionRow`, `EmptyState` and the
rest — so a screen now names what a thing *is* rather than how far it sits from the last one.
Toggle switch, combo box, check box, radio button, search field, context menu, menu item,
tooltip, dialog, toast and tabs got Fluent templates; the navigation rail was rebuilt as icon
plus label at 40px with a selected surface and an accent indicator; and `WindowTitleBar` applies
the theme to the window caption through `DwmSetWindowAttribute`, which is the one part of a
window no resource dictionary can reach.

**Three defects fell out of the rebuild, and they are the reason it is recorded here rather than
described as cosmetic.** `DiagnosticsView`'s "Not assessed" and "Recent runs" sections could
**never** appear: both styles defaulted to `Collapsed` and their only trigger set `Collapsed`
again, so the screen T-501 and T-502 are marked against was withholding two of its sections from
every user who ever opened it. Cards shrink-wrapped instead of filling the reading column,
because the page panel carried `HorizontalAlignment="Left"` under its `MaxWidth`. And
`Dark.xaml`'s muted chip fills sat at `0x33` alpha, putting Success text on its own fill over
`SurfaceAltBrush` at **4.35:1** against `11`'s 4.5:1 floor — all four moved to `0x22`, matching
`Light.xaml`, and recompute to **4.99:1**. **That third one overlaps T-603's entry below, which
reports different figures for what looks like the same fix**; the note there resolves it — the two
were computed against two different palettes, and only these describe the one that shipped.

*(The figure first recorded here was 4.1:1, which was wrong in the direction that flatters the
decision: it made the defect look worse than it was and so the fix look more necessary. Recomputed
2026-08-27 and corrected to 4.35:1. Still under the floor, so the fix stands — but a number nobody
re-derives is a number that only has to be plausible.)*

**One deliberate deviation from the design brief, recorded rather than buried.** The dark accent
stays a light blue (`#4CC2FF`) instead of the deep Windows blue the brief asked for. Windows
itself inverts its accent for dark, and `#0078D4` does not clear `11`'s contrast floor against
these surfaces at body size. Following the brief here would have meant failing a numbered
requirement to match a colour.

**2026-08-27 finished the controls and removed the last unthemed surface.** Buttons carry
glyphs through a `Glyph.Data` attached property the template reads — a view names a picture, the
template owns its size, gap and colour, and **46 buttons across the nine views carry one** (link
buttons deliberately do not). `ProgressBar` was still on WPF's stock template, whose bordered
track and glassy gradient no brush setter can reach, and now has its own. One raw
`<Style TargetType="CheckBox">` with no `BasedOn` in `PackagesView` was drawing the system's blue
box and is now based on `FluentCheckBox`. Forms were given one field width; `TextInput` was split
from `ValueInput` so a user-authored name follows the shell's direction while machine values stay
pinned left-to-right — **an Arabic project name was rendering backwards**, which is CR-29b's rule
being right and its application being incomplete.

**And every `MessageBox` in the application is gone**, replaced by a themed `DialogWindow`:
frameless, 12px radius, design-system buttons, the confirming button drawn destructive or primary
by what is being asked. **Cancel is the default and holds initial focus**, so Enter pressed out
of habit over an unread dialog cannot approve destroying something — C23, silence is a refusal.
The folder picker deliberately stays the operating system's own: it carries the user's pinned
places, recent folders and search, and an imitation would be a worse file browser in the right
colours. A **theme floor** is merged as the first act of `OnStartup`, because every colour is a
`DynamicResource` that resolves to nothing until a theme exists and `ThemeService` merges one only
after several stages that can fail — which is exactly why fatal startup errors had used
`MessageBox` in the first place. `ThemeService` replaces that dictionary rather than adding to it,
so the stored choice still wins and is still the first theme seen.

**How this was verified, and it is not the suite.** Build `--no-incremental`: 0 warnings, 0
errors, repeatedly. Suite: 1477/1477, unchanged, and unchanged is the point — **no test in this
solution reaches the presentation layer**, so a green suite is evidence that nothing else broke
and evidence of nothing about the screens. In its place: every view's XAML was loaded against the
real merged dictionaries in **both themes** with a throwaway WPF harness, because a
`StaticResource` no dictionary declares compiles cleanly and throws only when the screen is
opened. **That caught a real one** — the `Icon.Nav.Projects` → `Icon.Folder` rename left a stale
reference in `ShellWindow`, which would have taken the shell down at launch. Pages and the dialog
were then rendered to PNG from the real view XAML with stand-in data contexts, in both themes.

**What none of that covers, and it is the same list T-603 carries.** Hover, pressed, focus and
every animation — the renders are static. Scaling at 125% and 150%, and a monitor change while
the window is open. Full RTL in Arabic on every screen. Runtime theme switching, and the themed
caption bar on a real window. **Nothing here was seen by a person on a screen**, which is why
these rows stay ✅ on the foundation test they are actually held to (`13` §5.3 rules 7–8) while
the watching that would close the rest stays open under **T-603**, unmoved and still 🟡.

---

# Wave 2 — Package Management

**Phase 2.** Open. CR-1 and CR-17 are answered; the format specification is
`17-PACKAGE_DECLARATION.md`. Nine tasks are available, five wait on decisions.

**Depends on** is dependency order within the wave — a task with no gate can still
be waiting for the task it builds on. Gate and dependency are different things and
the board keeps them apart: a gate needs a person, a dependency needs a day's work.

| ID | Task | Cat | Slice | Gate | Depends on | Status |
|---|---|---|---|---|---|---|
| T-200 | Declaration format demonstrated on four dissimilar tools | `PKG` | 2.0 | CR-1, CR-17 ✅ | — | ✅ |
| T-201 | Declaration model, validation, catalog loading | `PKG` | 2.1 | — | T-200 | ✅ |
| T-202 | Five declarations authored as shipped content | `PKG` | 2.2 | — | T-201 | ✅ |
| T-203 | Package identity, types, states, installation record | `DOM` | 2.3 | — | — | ✅ |
| T-204 | Operation History store | `INF` | 2.4 | CR-12 ✅ | T-203 | ✅ |
| T-205 | Approval contract in `Core`, realized at the view boundary | `DOM` | 2.5 | — | — | ✅ |
| T-206 | Restore-point capture and restore | `INF` | 2.6 | CR-23 ✅ | — | ✅ |
| T-207 | Rule 6 operation pipeline | `DOM` | 2.7 | — | T-203, T-205 | ✅ |
| T-208 | Discovery of already-installed tools | `DOM` | 2.8 | CR-17 ✅ | T-201, T-202 | ✅ |
| T-209 | Installation with trust chain and version isolation | `DOM` | 2.9 | CR-5 ✅, CR-6 ✅, CR-22 ✅ | T-207 | ✅ |
| T-210 | Dependency and compatibility verification | `DOM` | 2.10 | — | T-203 | ✅ |
| T-211 | Version Manager: enumerate, isolate, select | `DOM` | 2.11 | — | T-203 | ✅ |
| T-212 | Package status reporting | `DOM` | 2.12 | — | T-203, T-208 | ✅ |
| T-213 | Package repair | `DOM` | 2.13 | CR-23 ✅ | T-207, T-206 | ✅ |
| T-214 | Removal driven by the installation record | `DOM` | 2.14 | CR-14 ✅ | T-207 | ✅ |

**One task remains, and it is the one the phase closes on.** T-209 is held by CR-5, CR-6
and CR-22 — where Package Configuration lives, what the Official Repository is, and what
Phase 2 installs from. Nothing else in the wave is waiting on anything.

**⚠️⚠️ No shipped Package can be installed, and the reason is in a published contract.**
Found on 2026-08-01 while starting the operations slice, and it is the deepest instance of
this project's recurring failure rather than a new kind:

1. **Nothing in `src` composes an operation request.** `new InstallRequest` appears exactly
   once in the whole solution — in a test. `InstallAsync` takes one, `InstallationWorkflow`
   consumes one, **nothing produces one.**
2. **The contract's shape makes it impossible to produce.** `InstallRequest.Steps` is
   already-resolved steps, but `extractArchive` and `runInstaller` cannot resolve without
   `StepResolutionContext.ArtifactPath` — and the artifact is retrieved **inside** the
   workflow, after approval. The caller cannot know it. Those two kinds are what **all three
   shipped declarations** use.
3. **`InstallRequest.PackagesRoot` is required and `IAppPaths` has no member for it.**
   Nothing knows where installed packages live.

**The suite is arranged not to see it.** `InstallationTests` builds `Step("extract")` by
hand — a synthetic `ResolvedStep` with no artifact path — so every installation test passes
over a request no caller could construct.

The correction is forced rather than chosen. Having the caller retrieve first would break a
property the suite already asserts (approval precedes retrieval, so a declined install
downloads nothing), which leaves one shape: the request carries the **declared plan**, and
the Core resolves it after retrieval through a contract declared in L3 and realized in L2 —
the same seam `IPackageIndexSource`/`CatalogIndexSource` already uses, so the Core still
never learns the declaration format.

**Even once built, installation will still refuse on every shipped Package** — bare file
names instead of HTTPS URLs, placeholder digests. That refusal is correct and stays. What
changes is that the request can be *built and refused for the right reason* rather than not
built at all.

**Update, 2026-08-01: "every shipped Package" is no longer true, and the sentence above is
left standing because it was true when written.** `node` and `composer` now carry vendor
HTTPS locations and published digests, so a request for either is built, approved and
*retrieved* rather than refused. Three Packages still refuse, for the reason above. The
table under Wave 2's summary is the current state.

**⚠️ T-208 was marked done with half of it missing, and stayed that way for two waves.**
Its Core workflow was built and tested; **nothing realized `IEnvironmentProbe`** — the half
that actually looks at `PATH`, at a well-known folder, at `HKEY_CURRENT_USER`. Discovery
could not have found anything on a real machine. It was found by the composition test above
and is built now.

**This is the fourth time in this project.** The installed-package store, the step resolver,
module composition, and now the probe: a contract with a workflow, a passing test suite, and
no realization. The pattern is always the same — **every test supplies a double, so the
absence of the real thing is exactly what the suite is arranged not to see.** The
composition test is the first check that looks for it as a class rather than one instance.

**T-203 grew a gap that only appeared when something needed it.** The slice scoped
"persistence of installed packages and versions"; the domain types were built and the
store was not, and nothing noticed until a restore point had to put an installation
record back. It is built now. A task marked done that was two-thirds done is the failure
this board exists to catch, and it caught it late.

**Update, 2026-08-09 -- four of the seven rows this section itself put at 🟡 are
verified reachable and are corrected to ✅.** The blanket note above ("Views/ contains
three files... no view at all") was true when it was written; it no longer describes
`PackagesView.xaml`. That view and `PackagesViewModel` now carry, and this session
confirmed against the real (non-fake) module wiring plus the view's own bindings:

- **T-209** -- `InstallCommand` composes a request through the real planner (never the
  screen itself, Rule 3) and runs it through `IPackageOperations.InstallAsync`; the button
  is on the detail pane and the outcome renders through `PackageOperationOutcome`.
- **T-211** -- every installed version of the selected Package is enumerated into
  `InstalledVersions` and bound to a `ListBox` with `SelectedInstalledVersion` (two-way);
  isolation itself is `IVersionManager`'s standing guarantee from T-203/T-207, unchanged
  here, and this closes the one missing half -- a screen that can enumerate and select.
- **T-212** -- `StatusMessage` and the per-row status chips (`PackageChip`/`StatusChip`)
  read live from `IPackageOperations`/`IVersionManager`, not from a placeholder.
- **T-214** -- `RemoveCommand` runs `RemoveAsync` against the real store, with the same
  approval and outcome rendering as install.

**Update, T-208/T-210 pass — both corrected to ✅.** `DiscoverCommand` is wired into
`PackagesViewModel` (`CanDiscover` gated on selection alone, since discovery answers
"is this on the machine" independent of a chosen version) and onto `PackagesView.xaml`
as a button placed ahead of the version-selection block; the outcome renders through
`PackageOperationOutcome.Discovered`, reporting a found version or "not found" and never
a path (Rule 11). This closes the half T-208 was missing — `IPackageOperationPlanner
.PlanDiscovery` and its `DeclaredOperationPlanner` realization existed already; nothing
called them from the view. **T-210's dependency check**, built and tested in the same
earlier session this note originally deferred, is now confirmed wired: `InstallAsync`
calls `VerifyOwnDependenciesAsync` before approval and refuses on an unmet requirement.
**One gap found and raised rather than filled: CR-45.** Discovery answers whether a
Package is already on the machine, but nothing carries that answer into
`IInstalledPackageStore` — `InstallationRecord` requires facts (`DeclarationRevision`,
`InstalledAt`, `CreatedPaths`) a foreign installation cannot honestly supply, so
inventing them to "register" a find would misrepresent what this application did.
Not blocking: Discover is complete and honest as a read-only query. **T-213** was
corrected in an earlier pass (see above); its row already reads ✅.

**What this update does not claim:** an automated GUI walkthrough of the running
`DevServer.exe` was attempted for this pass and computer-use access was declined outside
an interactive session, so the confirmation above is by reading the real (production)
types the view binds against end to end -- not a fake, not a stub -- plus the existing
`PackagesViewModelTests.cs` suite exercising the identical commands, rather than by an
on-screen click-through. That gap is named rather than papered over, and the next
opportunity to close it is Working Rule 5's own test: reachable *and observed*.

**Update, 2026-08-09 -- T-213 corrected to ✅, and its own doc comment corrected first.**
`PackagesViewModel.cs` carried two remarks, near the top of the file and on
`RepairAsync` itself, both dated to when CR-28 was raised rather than to its answer:
"refused during planning for every Package this build ships." That was true on
2026-08-01. It stopped being true as node, composer and the rest of the catalog
picked up published digests -- the shipped integrity index now reads **published**
for six of the eight shipped Packages (composer, git, mariadb, nginx, node, php) and
**placeholder** only for apache (CR-41) and mysql (CR-31), confirmed by reading
`Content/Integrity/index.json` rather than carried forward. Repair retrieves through
the same path install uses (CR-28's own answer) and is refused only where that
retrieval is refused -- which is now two Packages, not eight. The comment was fixed
before the row, per this board's own rule that a status is read from the code.

---

# Wave 3 — Project Management

**Phase 3.** CR-2 ✅, CR-15 ✅ and CR-24 ✅ answered with the Environment slice.

**~~CR-3 remains the wide one: whether a service is a child process this application owns or a
registered Windows service decides start, stop, status, crash detection and elevation — and
four rows below wait on it.~~ Corrected 2026-08-13.** CR-3 was answered on 2026-08-01 — a
registered Windows service — and was answered *before* most of this wave was built; T-308's own
Gate column has read `CR-3 ✅` since. No row waits on it. What held this wave's last two
🟡 rows was narrower and was raised under CR-3's number until it got its own: **CR-43** (which
module may obtain a `ServiceSubject`'s facts) and **CR-46** (what an activation does with them —
order, failure, rollback). **Both were answered by the owner on 2026-08-13, and both were built
later the same day** — ~~they are waiting on the code, which is a different thing and marked
differently~~ T-308 and T-309 are ✅, and the wave's only remaining marks are **CR-26** holding
T-303's automatic half and **CR-21** holding T-311.

| ID | Task | Cat | Slice | Gate | Status |
|---|---|---|---|---|---|
| T-301 | Project identity, types, statuses, persistence | `DOM` | 3.1 | — | ✅ |
| T-302 | Registration and import, source tree untouched | `DOM` | 3.2 | — | ✅ |
| T-303 | Type identification, manual fallback | `DOM` | 3.3 | ~~CR-26~~ | ✅ |
| T-304 | Environment: identity, assignment, validation | `DOM` | 3.4 | CR-2 ✅, CR-15 ✅, CR-24 ✅ | ✅ |
| T-305 | Per-project configuration | `DOM` | 3.5 | CR-5 ✅ | ✅ |
| T-306 | Package Configuration, isolated per Package | `DOM` | 3.6 | CR-5 ✅ | ✅ |
| T-307 | Required-package verification before start | `DOM` | 3.7 | — | ✅ |
| T-308 | Start, stop, restart through the Service Manager | `DOM` | 3.8 | CR-3 ✅, CR-4 ✅, CR-16 ✅, CR-34 ✅, CR-43 ✅, CR-46 ✅ | ✅ |
| T-309 | Environment activation, running and stopped states | `DOM` | 3.9 | CR-2 ✅, CR-3 ✅, CR-46 ✅ | ✅ |
| T-310 | Project removal without deleting user files | `DOM` | 3.10 | — | ✅ |
| T-311 | Development Profiles | `DOM` | 3.11 | CR-21 | ⛔ |

**CR-40 was built on 2026-08-02 and it has no row of its own, deliberately.** It is two
halves of work that already have slices: shipped-content in **2.2** (`php.json` gains a
`defineService` step and a suggested port) and reporting in **3.8** (a running service whose
declared requirement is not running is reported, and both screens say so). Adding a task for
it would be the scope creep Working Rule 4 names. **What it changes about T-308 is worth
reading:** the Service Manager can now answer something the single-subject status member
cannot, so a caller that controls one service and refreshes only that row holds a report that
has forgotten a warning that is still true. Both screens re-read the list.

**Four rows were marked ⛔ with an empty Gate column.** T-301, T-302, T-303 and T-310
carried no clarification request and were blocked by nothing — the marks were left
over from before CR-2, CR-15 and CR-24 were answered and were never cleared. Working
Rule 2 says a blocked task is not started, so four buildable tasks sat idle behind a
mark with nothing behind it. **⛔ without a Gate is now itself a defect in this file.**

**T-301 — the four statuses exist; only one is reachable.** Identity, type, the
statuses of `04`, origin, persistence and migration 5 are built and round-tripped.
`StatusAsync` can return `Registered` and nothing else, because `Running`, `Stopped`
and `Failed` describe services and CR-3 has not decided what a service is. A test
asserts that this build cannot produce the other three — the limit is pinned, not
left to be discovered.

**T-302 — the guarantee is asserted against a real directory, not a double.** `04`
forbids an import from modifying the project files, and the test compares every file
by SHA-256 and every directory before and after, then separately proves nothing was
copied into the application's own directory either. The same shape closes T-310: the
tree is snapshotted, the Project is removed, and the snapshot must still match.

**🟡 T-303 — the manual fallback is the whole path today, by refusal.** `04` requires
identification "using their standard project structure" and introduces its four types
with "Examples include". **No document in this repository names a single file,
directory or manifest that identifies any type, and none fixes the catalog.** Choosing
markers would be a product decision whose wrong answers are silent — a repository
carrying both a `composer.json` and a `package.json` is ordinary, and every tie-break
is a different product. So `IdentifyTypeAsync` returns a stable refusal with
`RequiresManualSelection = true`, and a test asserts it. **CR-26**, raised while
building this row.

**~~The screen never called it.~~ Closed 2026-08-07.** The Projects screen now calls
`IdentifyTypeAsync` as the location field changes and shows the refusal beside the Type
field, so a user is told automatic identification was tried and declined instead of typing
a type with no explanation. Building the screen found the double had drifted from the real
module: `FakeProjectOperations.IdentifyTypeAsync` returned `RequiresManualSelection = true`
with no `Problem` attached, where `ProjectTypeIdentifier.Unavailable()` always carries one —
the fake was fixed to match, and the test rewritten against `ProblemText.Describe` rather
than the bare flag. **Still 🟡, and stays that way until CR-26 is answered**: nothing here
names a marker or a catalog, so identification is still refused every time, by design.

The project type is an **opaque validated identifier**, not an enumeration. The first
shape written here named `Php` and `NodeJs` in the Core and
`ArchitectureTests.Core_names_no_specific_development_tool` rejected it within the
hour — Rule 3, caught by the check that exists for it rather than by a reviewer.

**T-307 — the verification exists before the thing it precedes does.** `04` says required
Packages are verified *before* the Project starts; slice 3.7 is the verification and 3.8
is the start, which is blocked on CR-3. Keeping them apart is what lets the answer exist
today: a user can be told their Project cannot run, and **exactly which Packages are
missing and why**, months before anything can run it.

It declares the Project Manager's **first module edge**, and the one §6.11 permits — the
Package Manager. The edge carries a question and not a command: of that module's nine
operations this one uses `StatusAsync` alone, and the test double throws on the other
eight, so a verifier that reached for an install fails a test instead of installing
something. That is `03`'s line — verification, never resolution — made structural.

Three vocabularies were not invented. `PackageRequirement`, `UnmetRequirement` and
`UnmetReason` are the Package Manager's, reused here as CR-15 already reused them for the
Environment, and the bound rule is `PackageVersion.Satisfies` — **one definition of "a
usable version" across three callers**, so a user is never told a version is usable in one
screen and not in another.

The answer is **not** a Project status. `04`'s four states are Registered, Running,
Stopped and Failed and none of them means "cannot run yet"; an Environment has
`Incomplete` for that and a Project does not. A test asserts that verifying leaves the
reported status alone.

**~~And one gap found while building it, recorded rather than filled.~~ Closed 2026-08-06.**
`04` says a Project references the development environment required to run it, and CR-24
settled the direction — a Project knows its Environment. What this paragraph used to record
is now built: `ProjectEnvironmentAssigner` asks the same question `CanAssignAsync` always
could, through the Environment Manager edge CR-2 licensed, and on a compatible answer
persists the reference — `RegisteredProject.EnvironmentId`, migration 7, nullable because a
Project is registered before it is assigned one. `ModuleEdgeTests.PermittedEdges` now
carries the edge (it already listed Service Manager for this module without a caller;
Environment Manager joins it, with one). ~~Still 🟡, for a narrower reason than before:
`13` §5.3 rule 5 holds a capability slice to being reachable in the running application,
and there is no Projects or Environments screen yet.~~ **✅ Closed the same day** —
`EnvironmentsView`/`EnvironmentsViewModel` and `ProjectsView`/`ProjectsViewModel` now exist,
and §5.3 rule 5's bar is met the way it is read everywhere else on this board: run the
application and reach it. `VerifyRequirementsAsync` is unchanged and still checks a
Project's requirements against the machine rather than against its assigned Environment.
~~which remains a fair reading while nothing yet starts a Project through one (see T-308,
CR-43).~~ **That reason expired on 2026-08-13**, when T-308 built the start and a Project
does now run through its Environment. Checked rather than assumed, and the reading still
holds for a different reason: **CR-15's compatibility check already ties the two together at
the moment they are joined** — `CanAssignAsync` refuses an Environment whose package set does
not satisfy the Project's requirements, so an assigned Environment is a compatible one by
construction, and verifying against the machine is a weaker check than that rather than a
contradicting one. No request is raised, because nothing here needs a decision.

**✅ T-302, T-304, T-307, T-310 — reachable, and read from the running application rather
than assumed from the code (Rule 7).** Verified live, not only under the suite: the app was
launched, driven through Windows UI Automation (`request_access` could not resolve an
unregistered `DevServer.exe` by name, so the running window's element tree was walked and
invoked directly — a stronger check than a screenshot, since it reads the same automation
tree a screen reader would), and the whole path was exercised against the **real** SQLite
store, not a fake: an Environment was created supplying an actually-installed Package
("Composer 2.10.2"), validated `Ready`; a Project was registered over a real directory;
the Environment was assigned to it and read back correctly; `VerifyRequirementsAsync`
answered "everything this project requires is installed and usable" for a Project with no
requirements; the Project was removed and the list emptied. Both the created Environment
and the registered Project were then deleted so nothing from this verification pass is left
in the machine's real database. **One defect the live run found and the suite did not:**
neither new view wired its `Loaded` event to run `LoadCommand`, unlike `HomeView` and
`PackagesView` — both screens opened blank until refreshed by hand. Fixed to match that
existing convention before any of this was marked done.

**✅ T-305, T-306 — closed 2026-08-07, reachable and read from the running application.**
Both screens gained a Configuration section: `ProjectsView` beside the Environment
assignment, `PackagesView` beside the selected installed version — load, add, remove and
save, in the same shape (`ConfigurationValueItem` rows, an `ItemsControl`, a Save that
read-modify-writes so an unrelated field is never clobbered). Verified live against the
real machine: a value (`cache-dir` = a test path) was added to Composer 2.10.2's
configuration, saved, and confirmed written to `devserver.config.json` in its installed
root with `declarationRevision` preserved; the file was then deleted so nothing from the
pass is left behind. **One defect the live run found and the suite did not, the same class
as T-304's:** `SaveProjectConfigurationCommand` and `SavePackageConfigurationCommand` had no
`[NotifyCanExecuteChangedFor]` wired to `IsLoading`/`IsBusy`/the selection property, so both
Save buttons stayed permanently disabled in the running shell — invisible to a unit test,
since a test calls `.ExecuteAsync(null)` on the command directly and never asks WPF whether
the button is enabled. Fixed on both, and the same gap was found and closed on
`AddSupplyCommand` (Environments) as a precaution, since it reads an `ObservableCollection`
the same way.

**What is still 🟡 and exactly why:**
- **T-303** — see above; closed except for CR-26 itself.
- ~~**T-308, T-309** — unchanged in behaviour; see below.~~ **Both closed 2026-08-13, later
  the same day.** Their reason had already changed twice that day without their status
  changing once — first T-309's stale CR-3 pointer corrected to CR-46, then both CRs answered
  by the owner — and the note recorded here said the mark would stay until the code was
  written. It was written: `ServiceSweep`, `StartOrder`, `EnvironmentActivator`,
  `ProjectStarter`, `IProjectServiceResolver` and `ISuppliedServiceControl`, reached from the
  Projects and Environments screens. The mark moved when the code did, which is the only
  reason a mark ever moves here.

**✅ T-308 — the Service Manager is built, and both halves it had no caller for now have
one.** *(Mark moved from 🟡 on 2026-08-13, when the Project half was built and reached from
the Projects screen. The paragraphs below were written while it was 🟡 and are kept, because
what they say about the Service Manager is still true; the closing paragraphs say what
changed.)* A controllable service is a registered Windows service (CR-3). The module starts,
stops, restarts and reports one; it **records who asked** for every start (CR-16), which is
what makes "stop only what this started" a property of the module rather than a convention;
and it **detects unexpected termination** by comparing what this application asked for
against what the machine says (CR-34 consequence 4) — neither half of that sentence is
knowable from the other side alone. It is a leaf and stays one: every dependency is an
outward capability or an L2 projection, asserted rather than reviewed.

CR-3's three consequences are built rather than assumed. **A removal deregisters** — before
it deletes anything, stopping the service first, and if it *cannot* deregister it deletes
nothing, because deleting anyway would produce the stranded entry rather than avoid it.
**A failed registration is undone inside the operation**, by the elevated helper, which is
the only party that can: deleting a service entry is privileged and the unelevated caller
learns of the failure after that process has exited. **On exit registered services are left
alone** (CR-4 revision 2) — §15.2 stage 4 is now empty *by decision*, and says so.

`defineService` gained display name, start type and account, and **no `kind`**; the service
name is derived and cannot be declared. A conformance test pins the step's members by name,
so reintroducing a kind means editing a test that says why there is not one.

**Two halves have no caller yet and neither is invented.** A Project does not start its
components through this module — that is T-308's Project half, and **T-304's missing
Environment reference is gone as a blocker** (closed above); what stands in its place is
**CR-43**, raised rather than worked around: starting a Project's components needs an
`InstallationRecord` and resolved configuration per supplied Package, and neither is behind
an edge `02` grants the Project Manager. The Environment Manager's `Activate`/`Deactivate`
still refuse for their own, separate reason — an Environment starting several services in
order is a workflow nobody has specified. Both are edges `02` permits and neither has been
drawn, for Rule 8's reason.

**Answered 2026-08-13, and the answer draws no edge at all.** The owner took CR-43's third
option: a Category A capability contract, `IProjectServiceResolver`, belonging to no module, in
the shape `IDeclaredServiceSource` already uses to cross this kind of boundary.
`ModuleEdgeTests.PermittedEdges["ProjectManager"]` therefore stays at Package Manager, Service
Manager and Environment Manager, and §6.11 gains no line — so the sentence above about edges
`02` permits is now the description of a road not taken. CR-46's answer settles the other half.
~~**This row stays 🟡**: nothing named here is built yet.~~

**Built the same day, and the row closed.** `IProjectServiceResolver` resolves a Project's
supplied Packages into `ServiceSubject`s; `ProjectStarter` starts, stops and restarts them
through `ServiceSweep`, which derives the order from the declared dependencies
(`StartOrder`, CR-46(a)) and contains a failure to the closure that depends on it (CR-46(b)).
**Every start records the Project that asked** — `ServiceRequester.ForProject` — which is what
makes CR-4's "stop only what this started" a property of the code rather than a convention.
Start, Stop and Restart are on the Projects screen, which is what `13` §5.3 rule 5 requires of
a Kind C slice, and the buttons stay enabled while a Project is selected: a refused start
reports a reason the user can act on, a disabled button reports only that the application will
not. Covered by tests at both levels — eight against the real module, five against the screen.

**Two defects were found and fixed while closing it, both by review rather than by a failing
test.** `ServiceSweep` reported a take-down that had been *refused* as a successful reversal —
a warning saying a service is down while it is in fact running against a dependency that never
came up; it is now a fifth outcome, `Stranded`, reported as an error under
`project.service_stranded` and `environment.activation_stranded`. And both screens' control
helpers restored the pre-operation status message unconditionally after reloading, which erased
the reason a *reload* failed whenever the control itself had succeeded.

**One question raised rather than settled: CR-48.** CR-24 permits several Projects to share one
Environment, so stopping one Project can take another's runtime down with it. Today Stop stops
them plainly, which is `08` Workflow 5's honest reading and what CR-4 already does at exit. It
is not blocking and not a regression — see the CR register.

**And one thing found while building it, raised rather than filled: CR-36.** The service
image, the tool it launches and the data directory are all under the user's own profile and
the service runs as `LocalSystem` — a local elevation of privilege that follows from CR-3,
CR-5, CR-13 and CR-34 together and that none of them states. Shipped with the exposure
recorded, because every low-privilege alternative breaks something already decided.

**✅ T-309 — activation is built. It was refused, deliberately and visibly, until 2026-08-13.**
*(Everything from here to the closing paragraphs was written while the refusal stood, and is
kept: it is the record of why a refusal shipped rather than a guess.)* The status model, the
five states of `05`, and the derivation from service states are built. *Activate* and
*Deactivate* are not, and they return a stable refusal code with a test asserting it —
the pattern the operation pipeline used for update, repair and remove while CR-23 was
open. A refusal is visible; an assumption is not.

**~~and **CR-3** decides what a service is~~ Corrected 2026-08-13 — the refusal is right
and this reason was not.** CR-3 was answered 2026-08-01: a service is a registered Windows
service, and `IServiceOperations.StartAsync` starts one. The Gate column and this paragraph
went on naming CR-3 for twelve days, which is worse than naming nothing — a reader follows
the pointer, finds an answered request, and cannot tell whether the row is stale or the
answer is. The reason activation is still refused is that an Environment supplies
*several* Packages, so activation is an ordered start of several services and nothing
states **the order**, **what an activation reports when the third of four fails** — `05`'s
five states are closed and none of them says "partly running" — or **whether the two that
started are then stopped again**. That gap had never been given a number; it is now
**CR-46** (`14` §21). The contract's own remarks (`IEnvironmentOperations.ActivateAsync`)
already carried this reasoning before the CR existed, which is why the code needed no
behaviour change here — only the identifiers that still said `CR3`.

**CR-46 is not CR-43 restated.** CR-43 asks which module may reach the `InstallationRecord`
and resolved configuration a `ServiceSubject` needs; CR-46 asks what the workflow does with
them. Answering either alone leaves T-309 unbuildable, and they can be answered separately.

**Both were answered by the owner on 2026-08-13, and this row is still 🟡.** CR-43: a Category
A capability contract, `IProjectServiceResolver`, belonging to no module — the Project Manager
gains no edge. CR-46, in three parts: services start in topological order of the declared
dependencies `IDeclaredDependencySource` already reports, ties settled by the `Supplies` list
order and `SuppliedPackage` gaining no rank field; a failure stops the failing service and its
dependency closure while everything independent of it continues; and a partly activated
Environment reports **`Stopped`** — which needed no decision at all, because
`EnvironmentValidator.Observe` already resolves a partial observation that way on purpose,
*"the answer whose next action (activate) is the right one"*. That was checked against the code
before the answer was recorded, not assumed from the state list. ~~**What has not changed is the
behaviour**: `ActivateAsync` still returns `environment.activation_unavailable`, and the test
asserting it still passes. A recorded answer is not a built one, and the mark reflects the code.~~

**Built later the same day, and the mark moved with the code.** `EnvironmentActivator` starts
and stops what an Environment supplies through `ISuppliedServiceControl` — a second Category A
contract, for the same reason as the first: the Environment Manager has no Service Manager edge
either, and CR-46's activation must start services. The order and the containment are
`ServiceSweep`'s, shared with the Project half, so a Project started from one screen and an
Environment activated from the other cannot come to disagree about what "started" means for the
same three services. `environment.activation_unavailable` is gone, and so is the test that
asserted it.

**Running and stopped are observed, never remembered.** The screen asks
`ISuppliedServiceControl.IsRunningAsync` for each supply and hands the answers to `StatusAsync`
as `EnvironmentStatusRequest.ServiceStates` — which is what that member was always for, and why
the Environment Manager still needs no Service Manager edge. **A supply whose state cannot be
read is left out of the observation rather than reported as stopped**: "nothing observed" and
"observed to be stopped" are different answers and only one of them would be true.

**A contained failure is reported as one.** CR-46(b) makes `Partial` an ordinary outcome, so
`OperationText` names the steps that did not complete alongside the reason — a user whose
Environment mostly came up is not told the activation did nothing.

Service states arrive as an **argument**, so this module has no edge to a Service Manager
that does not exist and no opinion about a mechanism nobody has chosen.

**The Environment Manager is a tenth module** (CR-2, `14` §6.10). `02` names nine and is
approved at 1.0, so §6.10 is the authority for its edges until `02` is revised — and the
conformance suite checks against §6.10, which is why `ModuleEdgeTests` gained the tenth
name rather than being loosened.

---

# Wave 4 — Repository

**Phase 4.** CR-6 ✅ and CR-22 ✅ were answered in Wave 2; CR-25 ✅ with the update work.

| ID | Task | Cat | Slice | Gate | Status |
|---|---|---|---|---|---|
| T-401 | Repository definitions and selection | `INF` | 4.1 | CR-6 ✅ | ✅ |
| T-402 | Search across repositories | `DOM` | 4.2 | — | ✅ |
| T-403 | Version listing | `DOM` | 4.3 | — | ✅ |
| T-404 | Retrieval, trust chain, caching, failure isolation | `INF` | 4.4 | CR-6 ✅ | ✅ |
| T-405 | Package update, preserving Projects and configuration | `DOM` | 4.5 | CR-25 ✅ | ✅ |

**~~Wave 4 is complete — 5 of 5. Both rows were 🟡 for a stated reason and both reasons
are now gone.~~ Corrected 2026-08-09 — that line was wrong the day it was written, and
stood uncorrected for a week.** It described closing two rows and named only T-404 and
T-405 below; T-402 and T-403 were never mentioned again, and the table above kept all
four at 🟡 regardless. Read against the running application rather than carried forward
(Rule 7): **T-403 was in fact already closed** — `VersionsAsync` is called from
`PackagesViewModel.ReadAsync`, its results are shown, and the version is selectable and
feeds `InstallAsync` directly, which is exactly what slice 4.3 asks for. It was simply
never marked, a side effect of building the Packages screen that nobody went back and
credited. **T-402 was not closed and still is not**: `SearchAsync` is called from both
`PackagesViewModel` and `PackageBrowserViewModel`, but both call sites construct
`new SearchRequest()` and nothing in either ViewModel or its view ever sets `Term` or
`Type` — the "list everything" case rides on the same method as real search, and real
search (filter by term, filter by kind) has no path a user can reach. Still 🟡, and this
time for the reason actually stated.

**T-404 — one consultation path, guarded once.** Definitions, catalog and every cache
probe are consulted through a single type; a throw becomes `repository.unavailable`
naming the failing repository in `Problem.Component`, that repository is reported
`Reachable = false` with the problem attached, and **the operation continues**. A
failing cache is asked once, not once per version. `OperationCanceledException`
propagates untouched — a cancelled operation is not an unavailable repository.
`VersionAvailability.RepositoryUnavailable` distinguishes "configured and unreachable"
from `NoEnabledRepository`.

**Two limits of that isolation are recorded rather than glossed:**

1. **This build has two repository *backings*, not N** — the shipped catalog and one
   cache directory (CR-6). The definitions file permits many repositories, but several
   Local Cache definitions all rest on the same cache, so when it throws, **all of them
   are named**. The test uses three repositories and one genuine failure; claiming that
   one of two cache repositories stayed healthy would have been an invention.
2. **Isolation is one-directional.** The Official Repository is the sole source of what
   exists, so when it is down nothing is listed however healthy the caches are. That
   case is asserted to be reported, named and non-throwing — the suite documents it
   instead of hiding it.

**T-405 — detection runs against the real Repository Manager, not a double.** Candidates
are declared versions strictly newer than the newest installed, ordered by
`PackageVersion`; the selection is the newest whose availability is `Obtainable` or
`Cached`. Four distinct reasons for "no update", and `NewerVersionNotObtainable` never
masquerades as `AlreadyNewest` — the two send the user to different actions.

**The trust chain was not weakened to make this demonstrable.** A version with no
published integrity is **not selectable**: 3.0.0 unpublished means 2.0.0 is chosen and
3.0.0 is still listed with its reason. Ordering is numeric, so 8.3.14 beats 8.3.9. No
bypass, no development mode, and no test that passes because verification was skipped.

**✅ Composition closed.** §14.2 stage 10 loads the catalog and every module is registered:
`AddModules()` in `DevServer.Core`, `AddPackageDefinitions()` in `DevServer.Packages`,
composed by the root alongside the existing groups (§9.2). `CompositionTests` builds the
real container with `ValidateOnBuild` and resolves each module through its published
contract — the check that was missing, and the reason nothing had noticed: **a suite that
constructs its own object graph never asks whether the real one can be constructed.**

**It failed on its first run, twice, and only one was its own fault.** The premise that the
domain composes without presentation was wrong — `IApprovalService` is declared in L3 and
realized in L6 by design, because asking the user is the one thing a workflow cannot do for
itself. That is now pinned rather than assumed: a test builds *without* the double and
asserts the failure names `IApprovalService` and nothing else from presentation.

The second was real, and is recorded against T-208 below.

---

# Wave 5 — Diagnostics and Repair

**Phase 5.** No gates of its own; reuses T-205 and T-206.

| ID | Task | Cat | Slice | Gate | Status |
|---|---|---|---|---|---|
| T-501 | Diagnostics across the five categories of `07` | `DOM` | 5.1 | **CR-44** | 🟡 |
| T-502 | Diagnostics history | `INF` | 5.2 | — | ✅ |
| T-503 | Environment repair: approve, capture, repair, verify, restore | `DOM` | 5.3 | — | ✅ |

**⚠️ This wave was built without the board being updated, and the board is catching up
rather than reporting.** Working Rule 5 says the board changes in the same change as the
work; it did not. Three rows sat ⬜ while `HealthManager`, `RepairManager`,
`IDiagnosticsHistory`, `SqliteDiagnosticsHistory` and schema migration 4 all existed,
were registered and were under test. A board that lags is a board nobody can plan from.

**⚠️ Part of this wave's evidence was never observable, discovered 2026-08-27.** The presentation
rebuild found that `DiagnosticsView`'s "Not assessed" and "Recent runs" sections **could never
render**: both styles defaulted to `Collapsed` and their only trigger set `Collapsed` again, from
the day the screen was written. T-502 is marked ✅ and part of T-501's UI half was marked on
run history being *readable on that screen*. It was not, and it was not on the day the mark was
made either.

What that does and does not mean, stated separately because they are different claims. The domain
and infrastructure work is not in question: `IDiagnosticsHistory`, `SqliteDiagnosticsHistory` and
migration 4 are under test, and those tests never went through the view. What is in question is
every sentence in the log that describes *seeing* history on the screen — that evidence does not
exist, and no test would have caught its absence, because no test in this solution reaches the
presentation layer. The marks are left as they stand rather than downgraded on one session's
reading: the work behind them is real. But T-502's ✅ now rests on its tests alone, and the screen
half of it is owed a look it never got. Filed here rather than under T-603, because this is not a
gap in the accessibility pass — it is a gap in what an earlier ✅ was taken to mean.

**🟡 rather than ✅, and each for its own reason:**

- **~~T-501 — five categories are wired, but only three can detect anything.~~
  Corrected 2026-08-09 — four now can.** `UnavailableServiceRule` replaces the
  `UnavailableSubjectRule` stand-in: `02`/`14` §6.7 named the Health Manager's edge into
  the Service Manager from the start, alongside Configuration Manager and Package
  Manager, and it had simply never been drawn (Rule 8) — the same shape T-304's
  Environment Manager edge was in before it was drawn. Reads the batch
  `IServiceOperations.StatusAsync`, the same two booleans the tray icon's health watcher
  already trusts (`TerminatedUnexpectedly`, `RequirementNotRunning` on a *running*
  service), and stays silent about a declared service that is simply not running — CR-16
  makes that the ordinary state of nearly every installation, not a fault. **Only
  `MissingProjectDependency` is left, and it is a genuine gap rather than an unused
  grant**: no edge licenses the Health Manager to ask the Project Manager anything, in
  the diagram or in `ModuleEdgeTests`. **CR-44**, raised rather than worked around.
  **~~Slice 5.1 also asks for the findings to be *shown*, and nothing shows them yet.~~
  Closed the same day** — see the Diagnostics screen below, which closes this and T-503
  together.
- **~~T-502 — `PruneAsync` is never called by the application, and `DiagnosticsRetention`
  declares no default bound.~~ Corrected 2026-08-09.** Both halves of that claim were
  false the moment they were written: `git blame` puts `DiagnosticsRetention.Default`
  (1000 runs, `IDiagnosticsHistory.cs`), `HistoryPruning.PruneDiagnosticsHistoryAsync`,
  and the `App.xaml.cs` stage-9a call site that invokes it in the **same commit**
  (`bc5becb7`, 2026-08-02) as the board text that said none of the three existed — and
  nothing has touched either file since. The store is tested (23 cases, real SQLite,
  migration 4) and pruning runs at every startup exactly as its own remarks always said.
  **What is still open, and it is smaller than the board implied:** 1000 was borrowed
  wholesale from `OperationHistoryRetention` with no independent reasoning for
  diagnostics specifically — worth the owner's confirmation, not a blocker.

**~~✅ T-503 — all five properties of `05` and `07` are asserted, and none was softened.~~
That mark was never legitimate, and stood for three days before anyone checked (Rule 7).**
The five properties below were genuinely true of the Core contract — `IRepairOperations`
was real, tested and correct — but nothing in `DevServer.App` referenced
`IHealthMonitor`/`IRepairOperations`/`DiagnosticFinding`/`RepairOutcome` anywhere: no
ViewModel, no View, no navigation entry. `13` §5.3 rule 5 makes that exactly the same
violation T-304 was caught in, one wave later and self-inflicted rather than found by a
live run. **Closed 2026-08-09** — see the Diagnostics screen below. 18 tests, one block
per property:

| Property | The assertion that makes it real |
|---|---|
| Approved | A refusal leaves packages, configuration, restore points and the health monitor **untouched** — not merely unapproved |
| Captured | A restore point that *cannot* be captured ⇒ zero repairs, zero writes, zero health runs |
| Repaired | A finding that named a version is repaired at that version and no other |
| **Verified** | The rule that raised the finding is **re-run**: the package manager reporting success while the finding persists yields `RepairDidNotResolve` — the rule wins over the repair's own word (`14` §13.4) |
| Restored | A failed repair restores the point it captured, and a failed *restore* is reported as critical |

Two smaller findings came out of writing them, both left alone deliberately. A declined
repair reports `Failed` where the Package Manager reports `Cancelled` for the same
situation — one condition, two vocabularies, and unifying them is a contract change
visible to every caller rather than an obvious fix. And on the failure path, verification
is recorded *before* the rollback, so the stored row describes a machine that no longer
exists by the time the call returns; `14` §13.4 rule 4 requires the outcome to be
recorded and does not say when, so this is a question, not a violation.

`IRepairOperations` has been added to `CompositionTests` — it was the one module contract
missing from that theory, which is exactly the hole that check exists to close.

**✅ The Diagnostics screen, closing T-501's UI half and T-503 together — read live, not
only under the suite.** One screen rather than two: a finding list satisfies slice 5.1's
"show findings", and a Repair button per finding satisfies T-503's reachability, and
splitting them would have been two screens asking the same question of the same list.
`DiagnosticsViewModel`/`DiagnosticsView` run on navigation (detection changes nothing, so
unlike every other screen there is nothing to withhold behind a manual load); a repair
resolves through `IPackageOperationPlanner` exactly the way `PackagesViewModel`'s own
repair button does (Rule 3 — a ViewModel never builds a declaration-derived request by
hand), reading the installation's *current* configuration as the supplied values for a
`RepairInstallation`, and refusing cleanly — before approval, nothing touched — when a
`ResetPackageConfiguration` would need a value this screen has no form to collect. Every
run, including the Repair Manager's own verification pass, is recorded through
`IDiagnosticsHistory` and a "recent runs" list reads it back, which is what actually closes
T-502's "reviewable after the fact" rather than only the pruning mechanism.

Verified against the **real** machine, not a fake: the run found a genuine problem —
Composer's configuration had gone missing between sessions — as `InvalidConfiguration`,
`DiagnosticConfigurationUnreadable`, Error, with a `ResetPackageConfiguration` repair
offered. Repair invoked: the log shows the real chain end to end — `Approval for
ConfigurationReset on composer with 2 effects: Approved` → `Configuration for composer
2.10.2 written` → a single-category verification run finding nothing → `Repair of composer
resolved DiagnosticConfigurationUnreadable` → the screen's own full refresh, 0 findings, 1
category not assessed (`MissingProjectDependency`, exactly CR-44's remaining gap) — and the
rewritten file confirmed on disk with its declared defaults and the correct
`declarationRevision`. Both diagnostic runs this pass produced were independently recorded
to history. **One defect this live run found and the suite did not, the same class as
every screen built so far**: the first version called the full `RunCommand` to refresh the
list after a repair, and `RunCommand` clears `StatusMessage` unconditionally at its own
top — silently erasing "Repaired, and confirmed by checking again" the instant the refresh
it triggers completes. A unit test caught it before the live pass did this time (the
refresh logic was split into a private `RefreshAsync` that `RunAsync` wraps and `RepairAsync`
calls directly), which is the first time in this project that this exact bug class was
caught by the suite rather than only by driving the running window — worth noting, since
every prior instance was found live and never here.

**T-402's search box was verified the same way**: typed "git" into the Packages screen's
new search field, clicked Search, and the catalog narrowed to exactly the one match: `Git`.
Cleared afterward so nothing about the pass is left in the screen's own state.

---

# Wave 6 — Stabilization and Delivery

**Phase 6.** ⛔ CR-8 gates everything that produces a deliverable.

| ID | Task | Cat | Slice | Gate | Status |
|---|---|---|---|---|---|
| T-601 | Full acceptance pass over `12` plus regression | `VER` | 6.1 | — | ⬜ |
| T-602 | Non-functional review against `11` | `VER` | 6.2 | — | ⬜ |
| T-603 | Accessibility, scaling at 100/125/150%, both themes, RTL | `VER` | 6.3 | — | 🟡 |
| T-604 | Packaging and code signing | `BLD` | 6.4 | **CR-8** | ⛔ |
| T-605 | Clean-machine verification on Windows 10 and 11 | `VER` | 6.5 | **CR-8** | ⛔ |
| T-606 | Self-update, implemented or deferred by decision | `BLD` | 6.6 | **CR-8** | ⛔ |
| T-607 | Documentation consistency review | `VER` | 6.7 | — | ⬜ |
| T-608 | Release criteria confirmation | `VER` | 6.8 | — | ⬜ |

**T-603, started 2026-08-14, and 🟡 rather than ✅ for a stated reason.** Slice 6.3 asks for
accessibility, scaling at three levels including a monitor change while the window is open, both
themes, and RTL, verified across every screen. What is claimed below is only the half of that
which does not require a person watching a screen — `computer-use` requested access to drive the
running application and the grant was never shown to a user to approve (this session has no
interactive user present), which is a different cause than the disconnected-server reason T-308
and T-309 carried, but the same practical outcome: **nothing here was seen rendered.**

**What was read instead, screen by screen and file by file.** Every `<Button` across all nine
views: eight carry visible `Content` text, and the one true icon-only control
(`PackagesView.xaml`'s catalog-browse button) carries both `AutomationProperties.Name` and a
`ToolTip`. Every templated interactive control this application restyles — `BaseButton`,
`ValueInput` (`TextBox`), `SegmentedOption` (`RadioButton`), `NavigationList` and `SelectionList`
(`ListBoxItem`) — sets an explicit `IsKeyboardFocused` trigger painting `FocusBrush`, each with
the same comment: *"Focus must stay visible: a keyboard user has nothing else to go on."* RTL is
a full `ShellWindow` rebuild on language change (`App.xaml.cs`'s `ShowShell`), not a live mutation
of `FlowDirection` on the standing tree — the harder-but-correct choice, since `x:Static` bindings
do not refresh and a live mutation would leave every localized string stale. `ValueInput` pins
`FlowDirection="LeftToRight"` by design (CR-29b, `14` §7.2 rule 12): machine values — a port, a
path, anything written into a tool's own configuration file — stay checkable against the file
they end up in, while the label beside the field still follows the shell. `app.manifest` declares
`PerMonitorV2` and the csproj wires it in (`<ApplicationManifest>app.manifest</ApplicationManifest>`,
with a comment recording an earlier mistake — a WinForms-only property that looked like a DPI
declaration and did nothing on WPF — so a monitor change is handled at the framework level rather
than needing custom code here). Every icon in the application is `StreamGeometry`, none is a
raster image, so 125–150% scaling costs nothing.

**One real defect was found this way, and it is fixed, not just noted.** `Themes/Dark.xaml`'s
comment claims every text colour clears `11`'s 4.5:1 contrast requirement — true for every pairing
computed except one: `SuccessBrush` text (`#6CCB5F`) on `SuccessMutedBrush` (`#336CCB5F`, alpha
0x33) composited over `SurfaceAltBrush` — the surface `PackagesView.xaml`'s own comment confirms
these chips sit on — came out to roughly 4.6:1 by the same alpha-composite WPF actually renders
with, against a comfortable ≥5.3:1 everywhere else in the file. `Light.xaml` uses a lower alpha
(0x22) for the same two muted brushes; `Dark.xaml` did not match it. Both muted brushes are now
0x22 in `Dark.xaml`, which brings the pairing back to roughly 5.3:1 (checked again at
`SurfaceHoverBrush`, the lighter background these chips could sit on while hovered: still ~4.8:1)
and makes the two theme files keep the same promise instead of two different ones. Build
`--no-incremental`: 0 warnings, 0 errors. Suite: 1477/1477, unchanged — a token value, not a
behaviour, changed.

**What is not claimed.** Scaling at 125%/150% including a live monitor change, both themes and
RTL rendered and read by a person, and the tab order and screen-reader announcement of each
screen in practice rather than in template — none of that happened this pass. The manifest and
the focus triggers say it should work; a manifest has been wrong before on this exact axis (see
above), which is the whole reason this task exists rather than being assumed from the code.

**T-603 is still 🟡 after the presentation rebuild of 2026-08-15 and 2026-08-27**, and the
rebuild moved two of its four axes without closing any of them. **Both themes** stopped being a
code reading: every view was loaded against the real merged dictionaries in each theme and then
rendered to PNG, which is a stronger claim than this task could make before — a missing
`StaticResource` now fails where someone sees it rather than when a user opens the screen, and
that check caught one. **Accessibility** gained the thing the earlier reading found missing: the
application's own dialog replaces every `MessageBox`, and its declining button is the default and
holds initial focus, so the keyboard habit that approves a destructive action cannot. **Scaling
and RTL moved not at all.** The renders are static, so hover, pressed, focus and every animation
are unverified; 125% and 150% and a monitor change are unverified; Arabic on every screen is
unverified; runtime theme switching and the themed caption bar on a real window are unverified.
**Still nobody has watched this application run.** The reason has changed twice now — a
disconnected server, then an access grant with no user to approve it — and the outcome has not,
so the mark does not either.

**⚠️ Two accounts of one contrast fix — resolved below, not left standing.** The section above
records lowering `SuccessMutedBrush` and `WarningMutedBrush` in `Dark.xaml` from `0x33` to `0x22`,
computing roughly 4.6:1 before and 5.3:1 after. The Wave 1 note records the same alpha drift as
**four** brushes moved and computes 4.35:1 before and 4.99:1 after. Both are honest and
neither is a correction of the other: `git` puts the `0x22` values in the rebuild commit
(`3a6495e`), one commit **before** the entry above was written, and the rebuild also changed
`SurfaceAltBrush` (`#2C2C2C` → `#303035`) and `WarningBrush` (`#FCE100` → `#FFD264`), so the two
pairs of figures are computed against two different palettes and only the second describes the
one that shipped. Neither pair was deleted: removing the older one would remove the evidence that
the check was run twice, against two palettes, and disagreed for a reason.

**Recomputed against the file as it now stands, 2026-08-27.** `SuccessBrush` (`#6CCB5F`) as text on
`SuccessMutedBrush` (`#226CCB5F`) composited over `SurfaceAltBrush` (`#303035`) gives **4.99:1**,
and over `SurfaceHoverBrush` (`#35343A`) — the lighter surface the same chip sits on while hovered,
which is the pairing a fix that only holds at rest would miss — **4.71:1**. Both clear `11`'s 4.5:1
floor, and the second is the tighter of the two, so it is the one that governs. The Wave 1 figures
are therefore the ones that describe the shipped palette; the pair above them describes a palette
that existed for one commit. Success is the deciding chip because it carries the palest text of the
four: every other muted pairing computes higher against the same surfaces.

**T-603 on 2026-08-27 (later): the "nobody has watched this application run" sentence is finally
false — and the first watching found three defects, which is the argument the sentence was
making.** The user drove the running application themselves: navigated the screens, switched the
theme live in both directions, switched the language live in both directions, on real Mica, in
real RTL — the session log shows every switch and not one exception. That watching surfaced what
no static check had: the navigation rail rendered **black in the light theme** (a missing
`DwmExtendFrameIntoClientArea` — the compositor was never given the client area to draw the
material on, and transparent over nothing is black); pages showed **English inside an Arabic
shell** (`Strings.Get` asked the thread for the culture, and a window built partly at startup and
partly from later dispatcher work got two answers — the language is now one application-wide
fact, `Strings.Display`); and **digits changed script by control type** (a `Control` takes number
substitution from the thread where a `TextBlock` takes it from the text's language — now pinned
`European` at both windows, per the user's instruction that every digit be Latin in both
languages). Each fix carries a probe that reproduces the failing shape and shows the mechanism;
the full account is the log's 2026-08-27 third entry. **The mark stays 🟡**: the fixed build has
not yet been watched by a person, and hover, pressed, focus, the animations, 125%/150% with a
monitor change, and a screen-reader pass remain exactly as open as before.

---

# 3. Solution Structure

The layout as it stands. Each project's boundary is enforced by the build; the
boundaries *inside* `DevServer.App` and `DevServer.Core` are enforced by T-105,
because those two projects each hold more than one layer (`14` §4.6).

```
DevServer.slnx
├── Directory.Build.props            shared build settings
├── src/
│   ├── DevServer.Core/              L3 + L4 · net10.0 · references nothing
│   │   ├── Abstractions/            outward capability contracts (L3)
│   │   ├── Configuration/           domain vocabulary: settings, language, direction
│   │   ├── Results/                 operation result and error model (X)
│   │   └── Modules/                 ← Wave 2: one namespace per module (§6.14)
│   ├── DevServer.Packages/          L2 · net10.0 · declaration interpretation
│   ├── DevServer.Infrastructure/    L1 · net10.0-windows · platform adapters
│   │   ├── Configuration/           JSON store, atomic writes
│   │   ├── DependencyInjection/     registration group
│   │   ├── Logging/                 the one type that names the logging product
│   │   ├── Paths/                   application path resolution
│   │   ├── Packages/               declaration source, step executors, removal
│   │   ├── Projects/               inspection, per-project configuration, removal
│   │   ├── Recovery/               restore points
│   │   ├── Repository/             artifact source, cache, integrity, definitions
│   │   ├── Storage/                 SQLite, schema migrations
│   │   └── Time/                    clock
│   └── DevServer.App/               L5 + L6 + CR · net10.0-windows · WPF
│       ├── app.manifest             per-monitor DPI awareness
│       ├── App.xaml.cs              composition root, startup, shutdown
│       ├── DependencyInjection/     presentation registration group
│       ├── Presentation/            failure-to-text mapping
│       ├── Resources/               tokens, control styles, Themes/, Strings.*.resx
│       ├── Services/                presentation contracts (L5) + realizations (L6)
│       ├── Startup/                 startup report
│       ├── ViewModels/              L5 — no user-interface type, enforced by T-105
│       └── Views/                   L6 — XAML with view-wiring code-behind only
└── tests/
    └── DevServer.Tests/
        ├── Architecture/            conformance: layers, module edges, Rule 3
        ├── Configuration/           settings validation, JSON store
        ├── Results/                 result model
        ├── Storage/                 SQLite, migrations
        └── Support/                 fakes and fixtures
```

**Structural rules that are checked, not remembered:**

1. `Core` and `Packages` target `net10.0` — not `net10.0-windows`. Rule 3 is a
   compile error, not a review finding.
2. Nothing references `DevServer.App` except the test project, and that reference
   exists only so the L5/L6 rule can be verified from inside the assembly.
3. `ViewModels` holds no user-interface type, and no reach into `Infrastructure`.
4. From Wave 2: one namespace per module under `Core/Modules/`, contract at the
   root, workflow beneath it.

**Known structural debt** — a task, not a silent compromise:

- `DevServer.App/Services/` holds L5 contracts and L6 realizations in one namespace.
  §6.14 rule 3b wants them separated. T-105 works around it by checking interfaces
  and ViewModels separately, which is correct but narrower than the rule. Splitting
  is cheap and should happen before the first Wave 2 view lands.

- **No user interface exists for anything built after Wave 1 — except Packages.**
  `Views/` holds Home, Settings, the shell and `PackagesView`. Search, versions,
  install, update, remove and repair are reachable; diagnostics, environments and
  projects are still reachable only from a test. This remains the largest single gap in
  the project and it still has **no task on this board**, which means `13` is missing it
  (Working Rule 4).

- **The shell no longer scrolls its content, and that is a decision each view now owns.**
  Until 2026-08-01 the shell wrapped every view in one `ScrollViewer` with a page padding
  and a maximum content width. That is right for a page and wrong for a workspace: a
  master list and its detail need their own heights, and one outer scroll grows the page
  until the list you are choosing from scrolls out of sight. `HomeView` and `SettingsView`
  now apply the `PageScroll` role and the content-width token themselves; `PackagesView`
  fills the column and scrolls its two panes separately. Same tokens, one layer down.

**Resolved structural defect — recorded because of how it was found.** `.gitignore`
carried `**/[Pp]ackages/*`, a packages.config-era NuGet rule, in a solution containing
a project named `DevServer.Packages`. It excluded **eighteen source files** from version
control: every step executor (`ArchiveExtractor`, `ProcessRunner`, `TemplateRenderer`,
`PathContainment`), the installation remover and verifier, the package configuration
store, and seven test files. All of them built, and all of their tests passed, because
the compiler reads the disk and not the index — **nothing anywhere would have failed**,
and the first clone of this repository would have arrived without the code that performs
an installation.

It was not found by looking for it. It was found because directory listings reported
those folders empty, that report was believed for most of a session, and a task was
assigned on the strength of it — a task that turned out to be already complete. The rule
this leaves behind: **a tool that filters by `.gitignore` cannot be used to establish
that a file does not exist.**

---

# 4. Deferred — owned, not dropped

Created 2026-08-02 with CR-33's answer. **A deferral is not a cancellation**, and the way a
deferral becomes a silent cancellation is by living in a task that ages until nobody
remembers why it was opened. So an entry here carries three things, and an entry missing any
of them is itself a defect: **what was deferred**, **why**, and **the specific condition that
reopens it**. "When someone has time" is not a condition.

**MySQL installability (CR-31) does not belong here.** It was carried as a third row in this
register, but CR-31's row in the Wave 0 table has never recorded a chosen deferral — it lists
three ways out (implement MD5, implement signature verification, or leave it declarable and
uninstallable) and none has been taken. A decision with live options still on the table is
open, not deferred; CR-31 is tracked as blocking in Wave 0 instead.

| Item | Why it was deferred | What reopens it |
|---|---|---|
| ~~**Redis** — task #18, CR-33~~ **answered 2026-12-23 with Garnet, CR-71** | Verified against the vendor: Redis is not officially supported on Windows and its own documentation directs Windows users to WSL2. **There is no official native Windows build to declare.** Every substitute is a different product — the Microsoft port is an abandoned network-facing server, and Memurai works but **is not Redis**, so shipping it under that name would tell a user they installed something they did not | An official native Windows build appears, **or** this project adopts WSL/containers as a supported shape. Owner's instruction, 2026-08-02: *defer until we see a solution, keep it on the list, return to it after the updates* |
| ~~**Apache** — CR-41~~ **reopened 2026-12-22, installs** | The Apache Software Foundation ships no Windows binaries. Apache Lounge publishes an adequate digest document, but **does not retain prior builds** — the exact artifact XAMPP was built from is already gone, so a pinned catalog entry rots on someone else's schedule — and a missing file there answers **HTTP 200 with HTML**, which would surface as a digest mismatch that reads like tampering | Apache Lounge archives prior builds · a distributor with an organisational security process appears · the ASF resumes Windows binaries. **Not** this project accepting a bundle-scoped digest |

**Both are shipped in the honest state rather than hidden:** Apache appears in the catalog,
configures, declares its service, and refuses to install with
`repository.integrity_entry_placeholder`. Redis is not declared at all, and CR-33 requires the
catalog to carry one visible line saying why — a developer who finds nothing concludes the
application is unfinished; one who finds a sentence has learned something true. **MySQL behaves
the same way in the catalog** — declared, visible, and refusing to install with the same
`repository.integrity_entry_placeholder` Apache answers with, since `ShippedIntegrityIndex` tests
an entry's `status` before it ever looks at an algorithm — but that is CR-31's open answer, not a
deferral, so it is not counted here.

---

# 5. Working Rules

1. **A task is done when the build and the tests were read**, not when the code was
   written. `13` §5.3 is the full definition.
2. **A blocked task is not started.** If a gate must be worked around, the gate was
   wrong and `14` §21 is corrected first — never the workaround.
3. **A conformance check that fails is a finding, not an obstacle.** T-105 caught a
   real one on the day it was written; the code was corrected, not the check.
4. **This board follows the plan.** A task without a slice in `13` means either `13`
   is incomplete or the task is scope creep — Rule 9.
5. **Update this file and `16-PROGRESS_LOG.md` in the same change as the work.** A
   board that lags the code is worse than no board, because it is trusted.
6. **⛔ requires a Gate.** A blocked mark with an empty Gate column is a defect in this
   file, not a status: Rule 2 stops work on it, and nothing says what would restart it.
   Wave 3 held four such rows and they cost the project a wave.
7. **A status is read from the code, not carried forward.** Twice now this board has
   been wrong in *both* directions in one week — three rows ⬜ for work that was built,
   tested and registered, and one row ⬜ for a task that was already complete. Before
   marking anything, look at the file.
8. **A capability slice is not ✅ until a user can reach it.** `13` §5.3 rule 5. Look
   up the slice's **Kind** in `13` §5 before marking any row: `C` means a view exists
   and the capability is reachable in the running application, `F` means an automated
   test and a named consumer, `V` means a recorded result. Eighteen rows on this board
   were once ✅ on the foundation test while sitting in the capability column, which
   made three phases read as finished that the user could not open.
