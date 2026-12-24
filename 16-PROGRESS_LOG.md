# 16 - Progress Log

Version: 1.0
Status: LIVE — append-only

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

# 2026-07-31 — Specification and architecture: revisions 1.0 → 1.2

**Documents:** `13-IMPLEMENTATION_PLAN.md`, `14-SOLUTION_ARCHITECTURE.md`

Three review-and-correct cycles. Each cycle ran two independent adversarial
reviews — one architectural, one delivery-focused — and each round's corrections
were themselves reviewed in the next.

**Round 1 → revision 1.1.** Found: the repair-approval contract declared in a layer
its only consumer could not reach; a startup sequence that could not be implemented
as written and had already been diverged from in code; no trust chain for downloaded
artifacts; Rule 13 requiring safe recovery with no mechanism anywhere; two parallel
question registers with conflicting blocking states; no work item producing a
deliverable; four required capabilities with no scheduled work.

**Round 2 → revision 1.2.** Found that **seven of the twelve serious findings were
produced by round 1's own corrections** — most importantly an approval gate that,
after three requests were raised, froze all six phases at once, and two validation
gates declared passing on mechanisms that had been described but not built.

**Round 3 → editorial close.** Both reviewers independently reported convergence:
no rule contradicted itself, no gate claimed unearned success, coverage complete at
23 capabilities to 23 slices. Remaining findings were bookkeeping — stale slice
numbers after a renumber, two gates outside the register, a completion rule that
Phase 6's review slices could not satisfy. Both stated that a fourth round would be
a net loss. Recorded and accepted.

**Notable rejection:** §6.14 (module identity in code) was written because C6 and C7
were being claimed as "enforced by executable tests" while nothing in either document
said what a module *is* in code. The alternative — letting the test author invent a
naming convention — was rejected as exactly the undocumented architectural decision
C34 prohibits.

**Net state:** 24 clarification requests, 4 answered. Gates G1, G6, G7, G12, G13 and
G14 recorded as failing, each for a stated reason.

---

# 2026-07-31 — Wave 1: slices 1.0, 1.5, 1.9

**Tasks:** T-116, T-105, T-109 · **Build:** succeeded, 0 warnings · **Tests:** 52
passed, 0 failed

Baseline read first: the solution built clean before any change, so every result
below is attributable.

### T-116 — reconcile the code with the corrected documents (slice 1.0)

`App.xaml.cs` carried a comment stating that §14.2's stage order "cannot be
implemented as written" and that "the document needs the same correction". True
against revision 1.0; false since 1.1 corrected §14.2. Replaced with a statement of
the order actually implemented and *why* the container precedes the stages that
resolve from it.

A code comment asserting the architecture is wrong, left in place after the
architecture is fixed, tells the next reader the divergence is still live. That is
how a corrected document quietly becomes the untrusted one.

### T-109 — per-monitor DPI awareness (slice 1.9)

`DevServer.App.csproj` set `ApplicationHighDpiMode=PerMonitorV2`. **That is a Windows
Forms property and has no effect whatsoever in a WPF application** — so the project
looked DPI-aware and was not. Without a manifest the process is system-DPI-aware:
WPF renders at the primary monitor's scale and Windows bitmap-stretches everything
else, which is blurred text on any secondary monitor at a different scale.

Added `app.manifest` declaring `PerMonitorV2, PerMonitor` plus the pre-1703
`true/pm` fallback, and pointed `ApplicationManifest` at it.

**Deliberately not declared:** `requestedExecutionLevel`. Its absence means
`asInvoker`, which is the reversible default. CR-13 is open, and shipping elevated
then withdrawing it would change install locations and the process model — adding
elevation later is an edit.

### T-105 — architecture conformance checks (slice 1.5)

Before: four checks, covering project references and a tool-name scan on the Core.
Module edges and layer rules — the two things `14` §4.6 says the compiler cannot
enforce — were not checked at all, while three documents claimed they were.

Added:

- **`TypeReferenceScanner`** — walks method bodies at the IL level, resolving the
  metadata tokens of every field, method, type and member an instruction touches.
  Signature inspection alone was not enough: the failure this must catch is a
  ViewModel calling `MessageBox.Show`, and that call appears in no signature. The
  opcode table is built by reflecting over `OpCodes` rather than hand-written,
  because one wrong entry desynchronizes the walk and it silently stops finding
  anything — a scanner that reports success because it lost its place is worse than
  no scanner.
- **`LayerRuleTests`** — ViewModels touch no user-interface type and do not reach
  Infrastructure; presentation contracts expose no UI type.
- **`ModuleEdgeTests`** — module edges match `02`, cross-module references reach
  only the published contract, only the nine named modules exist, domain vocabulary
  stays out of module namespaces.
- Tool-name scan extended to `DevServer.Packages`. §5.6 claimed this check existed
  there; it did not — and that is the layer where a per-tool branch is most tempting.

`DevServer.Tests` now references `DevServer.App`. This was necessary and it is not a
weakening of C2: the L5/L6 boundary lives *inside* one assembly and cannot be
verified from outside it. `Nothing_references_the_application_project` still asserts
the three production assemblies do not.

**The checks found a real violation on first run.**
`ILocalizationService.FlowDirection` returned `System.Windows.FlowDirection` — a WPF
type crossing an L5 contract, which `14` §5.3 and C48 forbid. Every ViewModel
consuming that contract would have received a framework type.

Fixed by correcting the code, not the check: added `TextDirection` to
`DevServer.Core.Configuration` and moved the translation to WPF's `FlowDirection`
into `ShellWindow`, the one place that is already a view.

This is the outcome the slice existed to produce. The check was written to catch a
class of defect nobody had found by reading, and it found one in the existing code
within seconds of first running.

**Module-edge checks currently find nothing**, because Wave 1 has no modules — the
first arrives in Wave 2. That is the correct result for the current code, not a
disabled test: the algorithm runs against whatever module namespaces exist, so the
first module added is checked the moment it appears.

### Gate movement

**G14 (Enforcement) now passes.** The mechanism exists in the build rather than on
paper. G1, G6, G7, G12 and G13 still fail, each waiting on a decision rather than on
work.

### Wave 1 remaining

T-114 (shutdown stages 2–4 and 6) — blocked on CR-4. T-115 (elevation posture,
single instance) — blocked on CR-13 and CR-18. Everything else in Wave 1 is done.

---

# 2026-07-31 — CR-13, CR-18, CR-4 answered; Wave 1 closed

**Tasks:** T-114, T-115 · **Build:** succeeded, 0 warnings · **Tests:** 59 passed

The three Phase 1 gates were answered and the two slices they held were built. The
answers are recorded in full in `14` §21 with their reasoning; the short form:

### CR-13 — standard user, never elevated

The application requests `asInvoker` and confines itself to the user's own scope:
installs under the user's application data, binds ports above 1024, starts services
as child processes rather than registering them, touches no system file, and writes
only to `HKEY_CURRENT_USER`.

**The deciding argument was the compound risk, not caution in general.** This
application downloads archives and runs installers (§12.5). Doing that with
administrative privilege is R7 at its maximum — a package manager that is also a
remote-code-execution path onto the developer's machine. Both alternatives cost
more: running the whole application elevated *is* that risk, and an elevated helper
introduces the process boundary §2.1 does not have and would reopen five sections.

Accepted cost, stated rather than hidden: port 80 is unavailable, so a local web
server defaults to 8080. A Package whose vendor installer demands elevation cannot
be installed automatically in Version 1 — the application reports that instead of
silently prompting.

**Constrains CR-3 without answering it:** a Windows service cannot be registered
without elevation, so service control is child processes unless CR-3 revisits this.

### CR-18 — one instance per user

A second launch signals the running instance to activate its window and exits.
Two instances would share one operational store and control the same child processes
while each believed it owned them — C21, C22 and Rule 12 directly.

Per *user*, not per machine: the store lives in the user's own application data, so
two users on one machine may each run an instance.

### CR-4 — stop what was started, and only that

No prompt. `08` Workflow 5 already requires stopping a Project to halt the components
that Project started and no others; exit is that same event for every Project at
once, so a different policy at exit would be a second rule for one question. Leaving
servers running would hold ports with no interface left to release them, and the next
launch would report a port conflict caused by the application's own previous run.

### T-115 — implementation, and a real bug the tests caught

`SingleInstanceGuard` first used `Mutex.WaitOne` to claim ownership. **The tests
failed immediately: a mutex is re-entrant for the owning thread**, so two `Acquire`
calls on one thread both reported success.

In the shipped application the second instance is a separate process, so this would
never have surfaced — the type would have been correct only by accident of how it
happened to be called. Rewritten to decide ownership from `createdNew`, which asks
the question actually being asked: does this object already exist for this user
anywhere on the machine. The result is also simpler — the handle is held for the
guard's lifetime, so a crashed instance releases its claim when the operating system
closes its handles, and there is no abandoned-mutex state to recover from.

Seven tests cover it, including the case that matters for usability: a second launch
notifies the first. Without activation, double-clicking the icon would appear to do
nothing, which reads as a broken application rather than a running one.

### T-114 — shutdown sequence

`OnExit` now follows §15.2 in order, and is **bounded and idempotent** (§15.3 rule 4).
Each stage runs with a five-second bound; one that overruns or throws is logged and
the sequence continues. Letting a stage abort shutdown would skip every stage after
it — including flushing the log that would have explained why.

**Stage 6 was deliberately left empty rather than implemented.**
`IApplicationSettingsService.UpdateAsync` validates, applies and persists in one
call, so a setting reaches disk the moment it is accepted and nothing is held to be
flushed at exit. Adding `HasPendingChanges`/`SaveAsync` to the contract to make the
stage look implemented would have added published surface with no consumer — Rule 8,
and §6.13's rule that a contract not in the published surface does not exist. Writing
state at the point of change is also strictly stronger: it survives a crash, and a
shutdown flush does not.

Stages 2–4 have no subject in Phase 1 — workflows arrive with the Rule 6 pipeline in
Phase 2 and services with the Service Manager in Phase 3. The stages exist with the
CR-4 policy recorded in them, so those phases fill a stage rather than inventing one.

### Wave 1 closed

Sixteen tasks, three gates answered, exit condition demonstrated, G14 green. The
phase closes under `13` Approval item 4 — the rule that was added specifically so a
phase could not close on its exit condition alone while foundation work remained.

---

# 2026-07-31 — CR-1 and CR-17 answered; Wave 2 opened

**Task:** T-200 (slice 2.0) · **Deliverable:** `17-PACKAGE_DECLARATION.md`

### The demonstration, and what it changed

CR-1 was not answerable by argument. `14` §2.2 required the format to be shown
working against three tools chosen to break a naive format in three different ways,
*before* approval — because a format designed around install alone reveals its limits
in Phase 5, after five phases depend on it (R2).

The three shapes and what each breaks:

| Tool | Shape | Breaks a format that assumes |
|---|---|---|
| PHP | Archive | — (baseline) |
| MariaDB | Must initialize its own data directory, and have a configuration file written, before it will start at all | "unpack it and it runs" |
| Git | Vendor installer executable | "we place the files" |

All three compose from **six step kinds** — `extractArchive`, `runInstaller`,
`ensureDirectory`, `renderTemplate`, `invoke`, `defineService` — with no branch on
any tool's identity. Every kind is named for what it does.

**So the answer is the closed-set outcome, and the proof corrected the claim it was
testing.** §2.2 previously read "adding a tool must be a data addition, not a code
change", unqualified. That is true for a tool composing from existing kinds and false
for one needing a new kind. It now says both halves explicitly.

This distinction is not pedantry. The unqualified version would have been falsified
the first time someone met a novel tool under deadline — quietly, by a branch in
shared code, with nothing to catch it. The qualified version makes the seventh step
kind a visible architecture change, which is the only form in which the constraint
survives contact with schedule pressure.

### Rejected, and why

- **A single uniform vocabulary with no step kinds.** The three shapes do not differ
  in their parameters; they differ in what must physically happen. Forcing them into
  one shape produces a declaration carrying a command for the interpreter to run —
  a scripting engine with JSON syntax, which is exactly what C47 forbids and what
  would be executed with whatever privilege the application holds.
- **User-supplied declarations in Version 1.** A declaration selects executables to
  run and paths to write. Accepting one from an arbitrary location makes the trust
  chain of §12.5 decorative, because the file naming what to verify would itself be
  unverified. Deferred to Version 2 with its own trust decision, not refused forever.
- **Inventing a seventh kind for state-inside-the-program-directory.** No Version 1
  tool needs it. Recorded as a known limit in `17` §4.4 rather than built — Rule 8.

### CR-17 — two stages, because they carry different risk

Locating is read-only and may scan: a standard folder plus relative path, the user's
`PATH`, or an `HKEY_CURRENT_USER` key. Confirming executes exactly one thing — the
candidate the user already installed — with separated arguments, no shell, no window,
and a timeout.

`HKEY_LOCAL_MACHINE` is deliberately not a source: CR-13 confines this application to
the user's scope, and a machine-wide registration describes an installation it must
not assume it may manage.

Found but unconfirmable is reported as **found, version unknown** — never guessed
(§13.1 rule 3).

### Consequence recorded rather than buried

MariaDB's default port in the declaration is **3307, not 3306**. That is CR-13
propagating: a developer commonly has something on 3306 already, and this application
has no privilege to displace it. The declaration format did not decide this — the
elevation answer did, two decisions upstream.

---

# 2026-07-31 — Wave 2: T-203, T-205, T-201

**Build:** succeeded, 0 warnings · **Tests:** 77 passed (18 new)

### T-203 — domain vocabulary

`PackageId`, `PackageType`, `PackageState`, `InstallationRecord`, in
`DevServer.Core.Domain` — deliberately **outside** the module namespaces, per `14`
§6.14 rule 3a. Without that separation, a Service Manager contract mentioning a
Package would register as a module edge and fail a conformance check for code the
architecture requires.

`PackageId` is a wrapper, not a string. An identifier and a display name are both
strings and swapping them compiles; more concretely, the identifier becomes part of a
directory name, so the character set is constrained at the boundary rather than
defended at every use.

`InstallationRecord` carries `CreatedPaths` and `DeclarationRevision` — the §10.4
exception in concrete form. Removal deletes what was created, not what today's
declaration claims would have been created.

### T-205 — approval contract

`IApprovalService` in `DevServer.Core.Abstractions`, realized by `ApprovalService` in
the presentation layer. This is the correction from revision 1.1 reaching code: the
contract lives where its consumer can reach it, so a workflow can *require* approval
rather than trust that a ViewModel asked first.

Three decisions worth recording:

- **Cancellation returns `Declined`, never an exception.** A workflow receiving an
  exception would have to decide what it means about consent, and the tempting wrong
  answer is "carry on".
- **Effects are enumerated, not summarized.** `07` restricts a repair to the
  components related to the issue; a user cannot check that against "repair this
  package", only against a list they can read — and neither can a test.
- **`MessageBoxResult.No` is the default button.** A destructive confirmation must
  not be what a held-down Enter key produces.

### T-201 — declaration model, validation, parsing, catalog

`DevServer.Packages.Declarations`: the six step kinds as a closed hierarchy, a
validator, a hand-written parser, and the catalog.

**Parsing is hand-written against `JsonDocument` rather than bound by the serializer.**
A declaration is external input that decides which executables run; reading it
explicitly means an unknown step kind is a *reported problem* rather than a silently
defaulted object.

**The validator is where §3.4 stops being prose.** Each rule is there because breaking
it has a consequence, and the tests name the consequence:

| Rule | What it stops |
|---|---|
| Executable must be relative and inside the root | A declaration naming any program on the machine — C47's execution engine in JSON syntax |
| No `..` segment | Escaping the install root |
| Only the four known placeholders | `{dataDirectory}` written literally into a config file, failing at first start far from its cause |
| Installer must target `{root}` | An installer choosing its own location, breaking version isolation and the CR-13 boundary |
| Integrity reference required | An artifact retrieved and never verified — the path C45 closes |
| Timeout must be positive | An unbounded operation, against §15.3 rule 4 |

**Validation runs at load, not at use.** A declaration that would escape its root must
be rejected before the user chooses to install it; discovering it mid-operation means
reporting failure after the environment has been touched.

**The catalog excludes and reports** (CR-10). One malformed shipped file must not deny
the user every other package. A duplicate identifier is reported rather than resolved
by enumeration order — Rule 12 permits neither winner.

### The three shapes are now an executable test

`DeclarationParserTests` carries reduced forms of `17` §4's three shapes as data. CR-1's
demonstration was a document; it is now a test that fails if a future change narrows
the format. That is the difference between a claim recorded and a claim held.

### Layering held

`DevServer.Packages` performs **no IO**: the parser takes content and an origin label,
never a path. Reading files is Infrastructure's job and remains unwritten — the
composition root will wire a reader to `PackageCatalog.Load`. The conformance suite
passed unchanged, including the tool-name scan over this assembly.

---

# 2026-07-31 — Wave 2: T-202, T-207

**Build:** succeeded, 0 warnings · **Tests:** 94 passed (17 new)

### T-202 — the three declarations, as shipped content

`php.json`, `mariadb.json`, `git.json` plus two templates, copied beside the
executable and read from there. `17` §4's demonstration was written as illustration;
these are the real files the application loads on first run.

`IDeclarationSource` (L3) and `FileDeclarationSource` (L1) split the reading from the
interpreting, because the Package Definition layer performs no IO (§5.6). The template
reader resolves and confirms containment before opening anything: a template name is
external input even when it is shipped, and `Path.Combine` silently discards its root
when the second argument is rooted.

**`ShippedCatalogTests` is the part that matters**, and it verifies a different claim
from the parser tests. Those prove the *format* expresses three shapes; these prove
the *files that ship* are valid against it — including that every template a
declaration renders was actually packaged, which otherwise fails on the user's machine
after they chose to install.

**One test I wrote was vacuous and I replaced it.** It asserted that no shipped
declaration binds a port below 1024 — by parsing integers out of the declarations.
But declarations carry `{port}`, not numbers, so it found nothing and passed while
proving nothing. Replaced with the assertion that is actually true and checkable: no
shipped declaration hardcodes a port at all. Writing a test that passes by finding
nothing is the same defect as a gate declared green on a mechanism that does not
exist, in a smaller place.

### T-207 — the Rule 6 pipeline

`DevServer.Core.Modules.PackageManager` — **the first module namespace in the
solution**, so §6.14's conformance checks stopped running against an empty set and
started checking something. `IPackageOperations` sits at the namespace root; the
pipeline lives beneath it, which is the arrangement rules 2 and 5a define so that
"reached only through its published contract" is decidable rather than asserted.

Install, update, repair and remove differ only in the steps they carry. Everything
that makes an operation safe — approval before the environment changes, ordered
execution, stopping at the first failure, reporting how far it got — belongs to the
path. That is what Rule 6 buys, and a shortcut path would be one without those,
added for whichever operation someone was in a hurry to ship.

**The pipeline refuses update, repair and remove.** CR-23 is open, so there is no
restore-point policy, so C43 cannot be satisfied — and an operation that cannot
satisfy a constraint does not run. Inventing the policy here to make the pipeline look
finished would resolve an open decision by assumption, which `13` §5.3 rule 4 forbids.
The refusal is a test, not a comment: three theory cases assert the operation is
declined and no step executes.

**`IStepExecutor` separates deciding from doing** (§5.4, §5.7). The behaviour Rule 13
is actually about — what the environment looks like when step four of six fails — is
the hardest thing to arrange against a real machine and the easiest to skip testing.
With the seam, it is one property on a fake and four assertions:

| Case | Asserted |
|---|---|
| Refused approval | Cancelled, and **no step ran** |
| Failure at step 3 of 4 | Partial, completed `[one, two]`, incomplete `[three, four]` |
| Failure at step 1 | Clean failure, **not** partial — nothing ran, so nothing was left behind |
| Cancellation mid-run | Partial, with what had already been done |

That third row is a distinction worth having: reporting "partial" when nothing ran
sends the user looking for changes that do not exist.

---

# 2026-07-31 — Wave 2: T-208, T-210, T-211, T-212

**Build:** succeeded, 0 warnings · **Tests:** 123 passed (29 new)

### A gap in `17` found by trying to build against it

T-210 required dependency and compatibility verification, which `03` mandates — and
`17` revision 1.0 **defined neither**. The requirement was unimplementable as written.

Corrected in the document first (Rule 15): `17` §3.3 now defines `dependsOn` with an
inclusive optional range and `incompatibleWith` with a stable reason code. Three rules
came with it, each stating its consequence — a dependency names a Package the catalog
declares, a missing dependency is *reported* rather than auto-installed (Rule 10 —
installing something the user did not choose is not this application's decision), and
`reason` is a code so the presentation layer chooses the wording.

This is the second time building against a document exposed a hole in it. Both times
the document was corrected before the code, and both times the hole was in something
that read as complete.

### T-211 — Version Manager, the second module namespace

`DevServer.Core.Modules.VersionManager`, a leaf module. Package Manager → Version
Manager is now a real edge in real code, so `ModuleEdgeTests` is checking a graph
rather than an empty set.

**`PackageVersion` exists because string comparison is wrong in the worst direction.**
Ordinal comparison puts `8.3.9` after `8.3.14`, so "newest installed" would resolve to
an older build and the update check would **offer a downgrade and call it an update**.
Numeric segments compare numerically, `8.3` equals `8.3.0` so a range check does not
reject the version it names, and a pre-release sorts before its release.

The declared text is preserved rather than normalized: the version names a directory
and appears in the installation record, so rewriting `8.3` as `8.3.0` would produce a
record that no longer matches the path it describes.

**Isolation is derived, not stored.** `VersionedRoot` composes identifier and version,
so two versions of one Package — and two Packages — cannot share a directory by
construction. `03`'s isolation requirement then does not depend on nobody making a
mistake.

**An explicit version that is not installed is reported, never approximated.** A
Project pinned to one version and quietly handed another surfaces as a bug in the
developer's own project rather than as a message from this application.

### T-208 — discovery, CR-17's two stages as two methods

`IEnvironmentProbe.LocateAsync` reads; `ProbeVersionAsync` executes exactly one thing.
Separate methods because they carry different risk, which is the whole reason CR-17
was answered in two stages.

**"Found, version unknown" is a first-class outcome.** A guessed version would let a
Project resolve against something nobody confirmed, and the developer would meet the
mismatch as a defect in their own work. §13.1 rule 4 is also honoured: a probe that
throws is reported and does not abort discovery for anything else.

### T-210, T-212 — verification and status

`UnmetReason` distinguishes *not installed* from *version out of range* because the
user's next action differs, and a report conflating them sends them round a loop:
installing again does not fix the wrong version.

A declared conflict only matters when the other Package is actually present —
warning about an incompatibility the user is not in trains them to ignore the warning
that matters.

Status **never claims `Running`**. This module knows what is installed, not what is
executing; `Running` belongs to the Service Manager in Phase 3, and reporting it here
would be a state nothing had observed. A Package never installed reports `Available`,
not `Removed` — `Removed` is a recorded outcome, and reporting it would invent history.

### The conformance rule pushed back, and the tests were wrong

Consolidating the Package Manager onto its one published contract (§6.13) made
`OperationPipeline` internal. **The existing pipeline tests stopped compiling.**

The tempting fix was `InternalsVisibleTo`. The correct one was to test through
`IPackageOperations` — the contract every other consumer must use. A test that reaches
past a boundary is a test that stops protecting it, and the alternative would have
kept the tests passing while removing the reason they were trustworthy.

---

# Next

**Every unblocked task in Wave 2 is done.** Ten of fifteen; the remaining five are
held by five decisions, not by work:

| Task | Held by | What the decision is |
|---|---|---|
| T-204 Operation History | **CR-12** | Is it distinct from the log, and what retention |
| T-206 restore points | **CR-23** | Which operations, what is captured, how long kept |
| T-209 installation | **CR-5, CR-6, CR-22** | Where Package Configuration lives, what the Official Repository is, what Phase 2 installs from |
| T-213 package repair | **CR-23** | as above |
| T-214 removal | **CR-14** | Does removal delete files, and what happens to configuration |

**CR-23 has the widest reach.** The pipeline refuses update, repair and remove today —
three of its four operations — because C43 cannot be satisfied without a restore-point
policy. That refusal is asserted by tests, so it is visible rather than latent.

---

# 2026-07-31 — CR-12, CR-14 and CR-23 answered; T-204, T-206, T-213, T-214

**Build: 0 warnings. Tests: 210 passing** (was 123 at the last entry).

Three requests were answered and recorded in `14` §21 **before** any code was written
against them. Four agents then worked in parallel on disjoint file sets — Operation
History, restore points, declaration coverage, and the installed-package store — and the
integration was done afterwards in one pass. None of them built: concurrent MSBuild over
one `obj/` directory corrupts it, so verification was a single run at the end.

## What the answers were, and what each rejected

**CR-12 — two records, bounded by count.** The log is written for whoever is diagnosing;
the history is written for the user and for the application on its next start. Losing a
log line costs a clue; losing a history row costs the answer to *what did this application
do to my machine, and did it finish*. So a history write that fails is an operation
failure and a log write that fails is not.

*Rejected: retention by age.* A ninety-day rule erases the whole history of a machine used
twice a year while keeping a week of one used daily. The bound has to track what actually
grows, and what grows is entries.

*Rejected: pruning on the write path.* A write that also deletes can fail while deleting,
and the operation then reported as failed would be the one the user just asked for, for a
reason having nothing to do with it. Pruning runs at startup.

**CR-23 — update, repair and remove are protected; install is not.** Install creates a
root that did not exist and its undo is deleting that derived root. The other three change
state the user already had. That is the whole distinction, and it is why the pipeline had
been refusing exactly those three.

*Rejected: capturing the extracted payload.* Copying an installation in order to protect
an installation doubles the disk cost of every update and protects nothing a re-download
would not.

*Rejected: backing up the data directory.* Too large to copy and too important to copy
badly are the same property. It is excluded from the *operation* instead — a stronger
guarantee than backing it up.

**CR-14 — removal deletes one versioned root and nothing else**, by the same derivation
installation used, so "does not affect unrelated Packages" holds by construction rather
than by care.

## ⚠️ The CR-14 answer had a hole, and writing the code found it

The text said a data directory *outside* the root is retained. But a declaration may put
`{dataDir}` **inside** the root — and then the containment check passes and deleting the
root takes the user's databases with it.

Corrected in the document first: **retention wins over the boundary.** The data directory
is kept on whichever side it falls, the rest of the root is removed around it, and the
root survives if something survives inside it.

That decision is load-bearing in the code: in `FileInstallationRemover` the
**data-directory check runs before the containment check**, and the order is the design.
The reverse compiles, passes every test that does not have a data directory inside a root,
and destroys work nobody can get back.

A second defect surfaced while writing the tests: deleting only the recorded *files*
leaves an empty directory skeleton, so the root never becomes empty and the removal never
completes. A "removed" Package with its directory tree still on disk is a removal the user
can see did not happen. Empty directories are now pruned — safe precisely because an empty
directory holds nothing that could be lost.

## The refusal was replaced, not deleted

The pipeline used to refuse update, repair and remove outright, with a test asserting it.
That test now fails by design and was replaced rather than adjusted. **The constraint was
never "refuse these three operations" — it was "do not change existing state
unprotected".** What stands in its place is narrow: an operation is refused when it has no
installation record to capture from, or when the capture itself fails. Seven tests assert
the mechanism, including that a failed restore is reported as `Critical` and **keeps** the
point, because releasing it would remove the only means of trying again at the exact
moment the Package is in a state neither the user nor the application chose.

## Removal with no declared steps

`php` and `mariadb` declare no `remove` operation at all, and that is correct: the deletion
is derived from the installation record and **no step kind deletes anything**. A tool
declares removal steps only when something must happen first — a vendor uninstaller.

This collided with the pipeline's own precondition, which failed any operation with zero
steps. Left alone it would have refused to remove every Package that ships as an archive,
which is most of them. Derived work now counts toward the step total, and it runs *inside*
the pipeline rather than beside it — so the deletion is covered by the same approval, the
same restore point and the same history row as everything else. A deletion performed
outside the pipeline would have been a deletion without a restore point, and it would have
been written that way because deletion "obviously" needs no steps.

**The installation record is forgotten only after the files are gone.** The reverse strands
them: unreachable by removal, unreachable by repair, invisible until the user finds the
directory by hand.

## Retention is not failure

A removal that kept a data directory reports `IsComplete = false` while its `Result` stays
successful. Grading retention as a failure would send the pipeline into a rollback that
**reinstalls a Package the user asked to remove**. The operation succeeded at what it was
permitted to do; a separate flag says what that came to.

## Two documents were found asserting things that were not true

**`17` §4.4 claimed `update` ✅ and `remove` ✅ for all three tools** while the JSON blocks
printed immediately above it declared neither. The document was validating itself. The
blocks are now the shipped files verbatim.

**`17` had two headings numbered `## 3.4`**, and every citation in the code meant the
second. Operations became §3.5 and the five citations were corrected in the same change —
fixing the heading alone would have left five references pointing at the wrong section.

## What was found missing rather than built

**T-203 was marked done and was not.** Slice 2.3 scoped persistence of installed packages;
the domain types existed and no implementation of `IInstalledPackageStore` did, outside the
test fakes. Nothing noticed until a restore point needed to put an installation record
back. `CreatedPaths` is now stored one row per path with an explicit ordinal — no separator
character exists that a Windows path cannot legally contain, so any joined column is lossy
on somebody else's machine.

## Still open

| Task | Held by | Decision needed |
|---|---|---|
| T-209 installation | **CR-5, CR-6, CR-22** | Where Package Configuration lives, what the Official Repository is, what Phase 2 installs from |

Phase 2 cannot close on anything else: its exit condition names installation.

---

# 2026-07-31 — CR-5, CR-6 and CR-22 answered; T-209

**Build: 0 warnings. Tests: 349 passing** (was 210 at the last entry).

Wave 2 is complete. Three agents built the realizations in parallel against contracts
written first, in one place, by one hand — three agents writing one contract write three
contracts. A fourth folded the resulting problem codes into the central registry and wrote
their Arabic.

## CR-5 — `10` had already answered; the reading was wrong

*Registered Projects*, *Installed Packages* and *Package Versions* go to SQLite;
*Package Templates*, *Repository Definitions* and *Default Configurations* to JSON.
"Package" is on both lists, which is what made the question look open. It is not: the
lists are not split by subject but by the two rules underneath them — **operational data
never in JSON, human-editable configuration never in SQLite.**

Package Configuration is the file a developer opens and edits. That ends the question, and
ends it the same way for Project Configuration.

**Inside the versioned root, not beside it.** Three properties then hold without anyone
arranging them: two versions carry different ports without interfering; a failed update
restores the file, because CR-23's restore point already captures configuration under that
root; and removing the version removes its settings, which is what CR-14 rule 1 already
says happens. Place it beside the root and each of those must be arranged by hand,
correctly, every time.

**⚠️ `13` slice 2.9 had already decided this — wrongly — while the request was open.** It
read "initialize Package Configuration from the declared defaults **into the installation
record**", which puts human-editable configuration in SQLite and breaks `10`'s third
storage rule. Corrected there. This is exactly what `13` §5.3 rule 4 names: the assumption
was never argued, so nobody noticed it was a decision.

## CR-6 — two origins that never coincide

C45 requires the integrity reference to come from somewhere the artifact's own declaration
does not control, and that single constraint fixes the shape: the bytes come from the
vendor's HTTPS distribution point named in the declaration; the expected hash comes from an
index shipped with the application.

*Rejected: a project-hosted index.* It means redistributing vendor binaries with the
licensing that implies, an uptime obligation `06`'s "repository unavailable" clause would
then have to absorb, and — decisively — it moves the trust root from *the vendor plus
hashes we shipped* to *one server we run*, whose compromise silently poisons every
installation on every machine.

*Rejected: skipping verification on a cache hit.* That would make the cache directory the
cheapest way to get arbitrary content extracted on the machine — a file a user could be
talked into placing, that the application would then unpack without checking.

## CR-22 — one contract, and Phase 2's half is not a stub

`IArtifactSource` is defined now and realized completely: HTTPS with certificate
validation, no downgrade, verification before extraction. Phase 4 adds discovery, which
has no consumer while the catalog is shipped and closed.

**"We will do it properly in Phase 4" is the sentence that ships an unverified download**,
so the contract is shaped to make it unavailable: **there is no method in this design that
returns an unverified artifact.** Verification happens inside retrieval rather than beside
it, so no caller can forget it and no future caller can be written that forgets it.

## ⚠️ Nothing could actually have been installed — the resolver did not exist

`DeclaredStep` → `ResolvedStep` was unimplemented. Every test passed because every test
constructed `ResolvedStep` by hand. The gap was invisible precisely because the seam was
well designed: the Core never sees a declaration, so nothing in the Core could miss it.

`StepResolver` now lives in L2, and it is the seam Rule 3 rests on — above it a generic
step, below it the format, the placeholder vocabulary and nothing else.

## Three documentation defects the build found

1. **`ensureDirectory`.** `17` §3.5 said "creates a directory under the package root",
   while the shipped `mariadb.json` runs `ensureDirectory {dataDir}` and CR-14 rule 2 puts
   the data directory *outside* the root. An executor that hard-coded the root as the
   boundary would refuse the step the catalog actually ships. The boundary is now supplied
   per step: the executor enforces whichever it is handed, and choosing it is the
   workflow's decision (§5.7).
2. **`runInstaller` had no declared timeout** while `invoke` did — and the vendor installer
   is the longest and least predictable step in the format. A bound that is too short does
   not fail safely here: it kills an installer part-way through writing to the machine, and
   what it half-did is in no record this application holds. Documented first, then the
   field and the parser, defaulting to twenty minutes.
3. **`versions[].source` is a bare file name, not an absolute HTTPS URL.** Composing the
   location in the application would make *the application* decide where code comes from —
   a decision the declaration exists to state in the open, where it can be read.

## Nothing can be installed today, and that is the correct state

The shipped integrity index carries placeholders, not published vendor digests, behind two
independent guards so the placeholder cannot be mistaken for data. Every installation
**fails closed**. Nobody has published hashes for these artifacts, so there is nothing
honest to put there yet — and the alternative is an installation path that appears to work
and verifies nothing.

## A defect that passed every test

`FileInstallationRemover` deleted the versioned root only when it was empty. A real archive
install writes hundreds of files and records none of them individually, so the root never
empties and **every archive-shaped Package is unremovable** — which is most of them. The
existing tests passed because they listed every file in the record.

The deletion is now recursive, hand-written rather than `Directory.Delete(root, true)`,
because that call cannot skip a subtree — and **a recursive delete that cannot make an
exception is a recursive delete that takes the databases.**

## Ordering is the design

Every step of an installation is individually obvious. What makes it correct is the order,
and each boundary exists because the obvious order fails in a specific way:

| Boundary | What the other order costs |
|---|---|
| Approval **before** retrieval | A declined installation that already spent the user's bandwidth |
| Verification **before** the first step | Something unverified, unpacked (§12.5 rule 3) |
| The record **after** the work | A record describing an installation that may not exist, which every later operation then acts on |

## Raised, not settled — CR-25

An update installs into a *new* versioned root, and CR-5 puts configuration inside the
root, so a port the user changed does not follow the update. Both answers are defensible.
Settling it inside an answer about storage is how a decision gets made without anyone
reviewing it, so it is a request instead.

## Still open

Wave 2 is done. Phase 2's remaining scope is the update slice, gated by **CR-25**, plus
the two shipped-content gaps above — real vendor URLs and published digests — neither of
which is code.

---

# 2026-07-31 — CR-25 answered; the update operation

**Build: 0 warnings. Tests: 404 passing** (was 389).

## CR-25 — three cases, and the middle one is the whole question

Configuration is keyed by the declaration's own placeholder names (CR-5), and each version
declares its own set. So an update meets exactly three:

| Case | What happens |
|---|---|
| The key exists in both | **The user's value wins** |
| The key exists only in the old configuration | **Dropped, and named in the approval** |
| The key is new | The new declared default |

*Rejected: carrying an orphan forward.* `renderTemplate` substitutes only what a
declaration declares, so a carried key the new version does not declare would sit in the
file substituting into nothing — **the setting would appear preserved and would not be in
force.** A value that is visibly gone gets re-entered; a value that is silently inert gets
debugged, at length, against a tool behaving exactly as configured.

*Rejected: carrying nothing.* The user set the port to 8080 because 3306 was taken. An
update that quietly restores the default produces a service that will not start, from a
change they did not make and cannot see.

Both lists are named in the approval **before** anything is written, and a test proves the
ordering by declining and asserting no write happened.

## ⚠️ A correction to CR-23, found by building the thing it governs

CR-23 put update in the protected set, on the grounds that it "changes state the user
already had". **That is false for update as `17` §4.4 defines it.** All three shipped
shapes install into a *new* versioned root and touch nothing prior — including Git's,
whose installer is directed at `/DIR={root}`, the new root.

So the restore point an update captured protected the *previous* installation, which an
update never modifies, while the root it actually created was covered by nothing. A
rollback would have restored data that was never changed and orphaned the new directory.
**Ceremony that looks like safety is worse than no ceremony, because it stops anyone
asking.**

The protected set is now **repair and remove** — repair re-extracts inside an existing
root, remove deletes one. Install and update both create a root that did not exist.

**What actually protects an update is stronger than a restore point: the previous version
is still installed.** Not a copy of the old state — the old state, in place, still running
if it was running, still resolvable by naming its version. The mechanism that was doing
nothing has been replaced by naming the property that was doing the work.

`ProtectedOperation.Update` is gone from the enum, so the exclusion is a type rather than a
check. The numbering keeps its gap: those values are written into restore-point manifests,
and renumbering would make an existing manifest describe a different operation than the one
it was captured for.

## The update reuses the installation path rather than copying it

An update *is* an installation of a new version, so `UpdateWorkflow` calls
`InstallationWorkflow` with a different operation name and extra approval effects. Two code
paths that must stay identical are two code paths that will not — and the history row is
where the difference has to show, so a test asserts an update is never recorded as an
install.

## Two approval headings were missing and nobody noticed

`Approval_Operation_PackageInstall` and `Approval_Operation_PackageUpdate` had no text in
either language. T-209 shipped an approval dialog that could not say what it was asking
permission for. Both added, in English and Arabic, along with the new
`DiscardConfiguration` effect.

## ⚠️ The update slice is Phase 4, not Phase 2

`13` slice **4.5**, moved there in an earlier revision precisely because it could not be
built in Phase 2. So this work landed **ahead of its phase**, and only part of the slice:
the update *operation* is complete, while the slice opens with **detect available versions**
and **select** — both of which need the cross-repository version listing of slice 4.3, the
half of the Repository System CR-22 deliberately deferred.

T-404 and T-405 are marked 🟡 rather than ✅. A task whose first two verbs have no
implementation is not done, and a board that said otherwise would be the third list this
plan keeps having to correct.

What the early work removes is the risk that mattered: the semantics of an update were
decided and recorded before anything depended on them, rather than under Phase 4 pressure
with three other slices already built on top.

---

# 2026-07-31 — T-401, T-402, T-403: the Repository Manager

**Build: 0 warnings. Tests: 477 passing** (was 404).

Three agents against contracts written first, in one place. The module is the one `06`
explicitly forbids from installing, configuring, starting services or modifying Projects —
and §12.1 enforces that by **capability rather than discipline**: there is no method on the
contract that could.

## T-401 is small, and that is CR-6 speaking rather than a corner cut

Version 1 has two repositories and **neither has a configurable address**. The Official
Repository is the shipped catalog, and every version names its own vendor location inside
its declaration. A configurable base URL would put location composition back in the
application — the application deciding where code comes from, which CR-6 rejected.

What remains configurable is what a user can meaningfully decide: whether a repository is
consulted, in what order, and where the cache lives. The store refuses `"directory"` on the
official entry, and omits the key on write rather than emitting `null` — **a `null` there
reads as an invitation to fill in exactly the value CR-6 forbids.**

**The corrupt-file decision is the interesting one, and it deliberately differs from
`JsonFileStore`.** That store moves a corrupt file aside and continues from defaults, which
is right for application settings — the cost is a re-chosen theme. It is wrong here: moving
this file makes the *next* read find nothing, take the first-run branch, silently restore
the shipped defaults and report nothing. A developer who switched the official repository
off to work offline would find it back on, with no trace of the corruption or the
reversion. Left in place, the condition is re-reported on every read until it is fixed —
which is also what makes "not silently substituted" hold across restarts rather than once.

## Availability became a real answer

Computed **without touching the network**: probing a vendor to draw a list would turn
opening a screen into traffic the user did not ask for, and make the list slowest exactly
when the network is worst.

The precedence deliberately mirrors the order retrieval itself refuses in — location, then
integrity, then cache — so the reason shown is the reason retrieval would actually give.
And it says something true and unflattering today: **every shipped version is
`UnusableLocation` or `NoPublishedIntegrity`.** A list that looks installable and refuses
at the last step is worse than one that says so at the start.

`InLocalCache` stays independent of availability: a cached artifact with a placeholder
digest reports present **and** `NoPublishedIntegrity`. Presence is not permission.

## The cache layout has one owner now

`HttpArtifactSource` composed it itself, and availability reporting needs "is this already
here" without downloading. Two pieces of code composing the same path is how two layouts
come to exist — **they agree in testing and disagree on the machine of whoever changed
their download directory.** The composition moved to `FileArtifactCache` verbatim, and a
test pins that `ResolvePath` matches where a real retrieval actually writes.

`IArtifactCache` cannot say an artifact is *usable*, only that a file is present. A cache
that could pronounce something verified would be a second trust root, and the cheapest way
to install arbitrary content would be to put a file in a folder.

## §12.2 made true in code

`14` §12.2 requires one repository contract covering all four of `06`'s responsibilities.
T-209 had put retrieval in `IArtifactSource` and had `InstallationWorkflow` call it
directly, so **the single edge `02` draws into the Repository Manager existed in the
diagram and nowhere in the code.** Installation now retrieves through
`IRepositoryOperations`. Same transport underneath, same verification — but the edge is now
something the conformance suite can see rather than something a document asserts.

## ⛔ Found: nothing composes any module

`PackageManagerModule`, `VersionManagerModule` and `RepositoryManagerModule` are built,
tested, and **not one of them is registered anywhere.** Their common root is
`PackageCatalog`, loaded from an async source, so it needs a startup stage rather than a
container factory — and §14.2 has no stage for it.

Every L4 module in this application is currently unreachable from the application. The
tests construct them by hand, which is exactly why nothing noticed: a suite that builds its
own object graph never asks whether the real one can be built.

Registered this round: the two Infrastructure pieces that need nothing from the catalog.
The rest is one named piece of work — a catalog-composition stage in §14.2 — and it is
recorded rather than half-done, because a container factory that blocks on an async read is
the kind of shortcut that deadlocks on a dispatcher thread and is then debugged as
something else entirely.

---

# 2026-07-31 — the composition stage, and what it found

**Build: 0 warnings. Tests: 505 passing** (was 477).

## §14.2 stage 10 existed and was empty

A correction to the previous entry: the stage was **documented all along** — "the
declarative catalog is loaded here from Phase 2 onwards" — with a defined failure policy.
Only the code was a comment. Saying the sequence had no stage for it was wrong.

**The ordering problem is real, though.** The container is built at stage 6 and the catalog
read at stage 10, so no container factory can produce it — and a factory that blocked on
that read would block whichever thread resolved the first service, which here is the
dispatcher.

`PackageCatalogProvider` holds it across those four stages, and **reading before stage 10
throws.** The alternative — an empty catalog until it is filled — turns a startup-ordering
defect into a package list that is simply empty, which looks exactly like a machine with
nothing installed. §17.2 reserves exceptions for defects; this is one.

## Registration is grouped per project, and that is load-bearing

`AddModules()` in Core, `AddPackageDefinitions()` in Packages, composed by the root
alongside the existing groups (§9.2). A module's **constructor** is an implementation
detail — the Package Manager's changed with almost every slice today — and a composition
root that listed those dependencies would change with each of them, in a file that has
nothing to do with the work.

Each module is registered against its **published contract only**. Offering the concrete
type as well would be the first way past §6.14 rule 5a: resolvable, convenient, and
invisible to the module-edge check, because composition is not a reference. A test asserts
the concrete types do not resolve.

This cost `Microsoft.Extensions.DependencyInjection.Abstractions` in Core — abstractions
only, no container, no platform, justified in the csproj per `10`'s requirement.

## ⚠️ The new test failed on its first run, twice

`CompositionTests` builds the real container with `ValidateOnBuild` and resolves every
module. It exists because of a defect it would have caught months earlier, and the reason
nothing had caught it is structural: **a suite that constructs its own object graph never
asks whether the real one can be constructed.** Every other test here builds its subject by
hand, which is right for behaviour and blind to exactly this.

**The first failure was the test's own fault.** Its premise — that everything below
presentation composes — is false. `IApprovalService` is declared in L3 and realized in L6
by design (§5.5): asking the user is the one thing a workflow cannot do for itself. Rather
than quietly supplying the double and moving on, that boundary is now pinned: a test builds
*without* it and asserts the failure names `IApprovalService` and no other presentation
service. It fails the day a module reaches for the screen for anything else.

**The second was real. `IEnvironmentProbe` had no implementation anywhere.**

## T-208 was marked done with half of it missing

Its Core workflow was built and tested two waves ago. Nothing ever realized the probe — the
half that reads `PATH`, a well-known folder, `HKEY_CURRENT_USER`, and confirms a version by
invoking what it found. **Discovery could not have found anything on a real machine.**

**This is the fourth instance of one pattern**: the installed-package store, the step
resolver, module composition, and now the probe. A contract, a workflow, a green suite, and
no realization. Every test supplies a double, so **the absence of the real thing is
precisely what the suite is arranged not to see.** The composition test is the first check
that looks for this as a class rather than as one more instance.

## Two things in the probe worth keeping

**HKLM is excluded by two tests, one of them at the metadata level.** CR-13 confines this
application to the user's scope, so a machine-wide registration describes an installation it
must not assume it may manage. One test reflects over `DiscoveryPlan` to show there is no
way to *tell* the probe about the machine hive; the other reads the compiled assembly with
`PEReader` and collects every `Microsoft.Win32` **member** reference, asserting
`Registry.CurrentUser` is present and `LocalMachine`, `OpenBaseKey` and `OpenRemoteBaseKey`
are absent. Member-level, not type-level — a base key is opened inside a method body, so a
signature check would report the type clean while it read whatever it liked.

**One deliberate fallback, narrowly scoped.** A declaration names its version probe from the
root it knows the tool by (`bin/mariadbd.exe`), while a `PATH` source yields the directory
holding the executable — resolved naively that looks for `bin\bin\mariadbd.exe`, and every
tool keeping its executable in a subdirectory would report "version unknown" on every
machine. When the declared path does not resolve, the executable actually located stands in
— **only when it is the same program file by name**, still containment-checked. A declared
path naming some *other* program is never substituted.

---

# 2026-07-31 — CR-2, CR-15 and CR-24 answered; the Environment Manager

**Build: 0 warnings. Tests: 613 passing** (was 505).

**⚠️ A correction to how every earlier entry verified that first number.** These entries
have reported "0 warnings" from a plain `dotnet build`, which **skips projects it considers
up to date** — and resource-file warnings live in exactly those skipped steps. Two were
hiding behind it (a duplicate `Approval_Operation_PackageRepair` key in both `.resx` files,
MSB3568). They were real, they were reported by nothing, and they had been there for
several entries.

The bar was never wrong; the measurement was. **`--no-incremental` is the only form that
verifies it**, and that is what this number now comes from. A green build that skipped the
project it would have complained about is the same defect this log keeps recording in other
guises — a check arranged so that it cannot see the thing it exists to find.

## CR-24 — the contradiction dissolves by deleting one line

`05-ENVIRONMENT_SYSTEM.md` says three things and any **two** can hold:

1. *an Environment may reference:* **One Project**
2. **Each Project shall reference one Environment**
3. **Multiple Projects may reference the same Environment**

Keep (1) and (3) is impossible. Drop (1) and both survive untouched — so the Environment
**holds no reference to a Project at all**, and the reference runs Project → Environment
only.

**Dropping it costs nothing, which is what makes it the right one.** A Project knows its
Environment; the reverse is a *query*, always available, while a stored back-reference has
to be maintained and goes wrong the first time a Project is removed. And sharing is the
point of the feature — five projects on PHP 8.3 want one Environment and one running
database, which is what a shared Environment is *for*. The one-to-one reading makes "when
compatible" dead text, and dead text in a specification is usually a sign the reading is
wrong.

## CR-15 — the compatibility check already existed

A Project is compatible with an Environment when it supplies every required Package at a
version inside the Project's range. That is `03`'s dependency check aimed at a different
set — same bounds, same `UnmetReason`, one definition of "a usable version" in this
application rather than two that drift.

Realizing it exposed a boundary: `DependencyVerifier` is a `.Workflow` internal, and
§6.14 rule 5a forbids reaching past a module's contract. **So the rule moved down to L3** —
`PackageVersion.Satisfies` — and both modules call it. The alternative was a second copy
of an inclusive-range comparison, which is exactly the drift CR-15 says not to create.

*Rejected: a configuration clause.* An Environment supplies one configuration per Package,
because CR-5 puts it inside the versioned root and the Environment names the version. Two
Projects sharing an Environment share its port; one needing a different port does not have
an incompatibility to detect, it has a different Environment.

## CR-2 — a tenth module

Shared state cannot belong to one of its sharers. Folding the Environment into the Project
Manager would make **every** operation there responsible for not mutating, on behalf of one
Project, something four others depend on — and that care is not enforceable.

`02` names nine modules and is approved at 1.0, so `14` §6.10 is the authority for the
tenth until `02` is revised. `ModuleEdgeTests` gained the name rather than being loosened:
the conformance suite had already started failing the moment the contract file appeared,
which is the check working.

## ⚠️ Status is derived, and the store proves it

`05` lists "Current Status" under Environment Identity, which reads like a column. It is
not one: a stored status stays *Ready* for an Environment whose Packages have since been
removed. The schema stores identity, name, creation time and supplies — and a test reads
`PRAGMA table_info` and asserts the **exact** column list, so a future status column fails
the build rather than passing review.

## ⚠️ Two agents disagreed, and the disagreement was the useful part

The store made `(EnvironmentId, PackageId)` a primary key, so a duplicate supply cannot be
written. The module reports `Invalid` for exactly that condition. **Both cannot be true**:
if it cannot be stored, `Invalid` is never reported and is a dead state in a specification.

The resolution is neither "weaken the key" nor "drop the state". `Invalid` is a
**defensive** state and should stay one: the store will not create the condition, and the
reader will not be surprised by it. What reaches it is stored data that *became* invalid —
written by an older build, or edited by hand. That is the reasoning `InstallationRecord`
already carries: **durable data outlives the build that wrote it, and code that assumes
otherwise is code that trusts a row.** Removing either half is what makes the other unsafe.

## A partially-running Environment reports Stopped

`Running` requires *every* observed service running — a Project relying on a half-running
Environment starts against a database that is not there. `Stopped` is chosen over `Ready`
because its next action is the correct one, and because `Ready` is *also* the answer for an
Environment nobody observed: reporting it would throw the observation away.

## CR-3 was not answered, and activation is refused

`05` lists Activate and Deactivate; both mean starting and stopping services, and CR-3 —
child processes or registered Windows services — is undecided. Deciding it **inside a task
about Environments** is precisely what this log criticized when CR-25 was raised.

So both refuse, with a stable code and a test. Service states arrive as an **argument**,
so the module needs no edge to a Service Manager that does not exist and holds no opinion
about a mechanism nobody has chosen.

## Found while integrating, not mine

`HealthManagerTests` did not compile: it constructed an `internal` `HealthManagerModule`
directly. Made public, consistent with every other module realization, rather than opening
Core's internals to the test project — the boundary the pipeline tests already defend.
Seven xUnit analyzer warnings in the same file were fixed to hold the zero-warning bar.

**And one drift the consolidation exists to prevent happened again**: the module and the
store raise *different* codes for the same duplicate condition — one situation, two
localization keys. Unified, and a test now asserts no `*ProblemCodes` class exists outside
`DevServer.Core.Results`, so the next occurrence fails the build.

---

# 2026-07-31 — Wave 3 opened, Waves 4 and 5 closed

Four groups of related tasks were built in parallel: the Project Manager (T-301, T-302,
T-303, T-305, T-310), the Wave 5 test gap (T-502, T-503), the Package Configuration
realization (T-306), and the two remaining Wave 4 rows (T-404, T-405). Composition,
documentation and the board were reconciled centrally afterwards.

**Verified: `dotnet build DevServer.slnx --no-incremental` → 0 warnings, 0 errors;
`dotnet test` → 785 passed, 0 failed.** Read, not predicted.

## Eighteen source files were outside version control, and nothing failed

`.gitignore` carried `**/[Pp]ackages/*` — the packages.config-era NuGet rule — in a
solution that contains a project named `DevServer.Packages`. It matched
`src/DevServer.Infrastructure/Packages/` and `tests/DevServer.Tests/Packages/`, and so
excluded every step executor (`ArchiveExtractor`, `ProcessRunner`, `TemplateRenderer`,
`PathContainment`), the installation remover and verifier, the package configuration
store, and seven test files.

All of it compiled. All of its tests passed. **The compiler reads the disk, not the
index**, so there was no build to break and no test to fail — the defect's entire
signature was that a future clone would arrive without the code that performs an
installation. Narrowed to `/packages/`; only `bin/` and `obj/` remain excluded.

**How it was found matters more than what it was.** Directory listings reported those
folders empty, because the listing tool filters by `.gitignore`. That report was believed
for most of a session; a task was assigned on the strength of it, and turned out to be
already complete. The rule this leaves: **a tool that filters by `.gitignore` cannot
establish that a file does not exist.**

## Four tasks were blocked by a mark with nothing behind it

T-301, T-302, T-303 and T-310 stood ⛔ with an **empty Gate column** — left over from
before CR-2, CR-15 and CR-24 were answered, and never cleared. Working Rule 2 forbids
starting a blocked task, so four buildable rows sat idle behind a status that named no
question. All four are now built. The board gained a rule: **⛔ without a Gate is a defect
in the file, not a status.**

The same week, three Wave 5 rows sat ⬜ over code that was built, registered and tested,
and T-306 sat ⬜ over a store that was finished. **The board has now been wrong in both
directions**, which is why the new rule is to read the status from the code rather than
carry it forward.

## Rule 3 was broken and caught within the hour

The first `ProjectType` was an enumeration naming `Php` and `NodeJs`.
`ArchitectureTests.Core_names_no_specific_development_tool` failed immediately — the check
written in Wave 1 for exactly this, doing exactly this, with no reviewer involved.

The type is now an opaque validated identifier, the same shape as `PackageId`. `04`
introduces its four types with "Examples include", so a closed enumeration was never the
specification's shape either; supporting another kind of Project is a data addition. What
was lost is that the Core can no longer tell a supported type from a typo — that check
belongs wherever the catalog lives, which no document defines. It is part of CR-26.

## CR-26 raised rather than guessed

`04` requires identifying a Project's type "using their standard project structure" and
names no marker for any type, nor fixes the catalog. Two answers are missing: **which
file, directory or manifest identifies each type — and which wins when a repository holds
several**; and **whether the four types are the set or examples of an open one**.

A repository carrying both a `composer.json` and a `package.json` is ordinary, and every
possible tie-break is a different product. Guessing produces the worst available failure:
a confident wrong answer the user has no reason to question. So `IdentifyTypeAsync`
refuses with a stable code and `RequiresManualSelection = true`, a test asserts it, and
`04`'s manual fallback is built and is the whole path today.

This is the fourth refusal recorded in this project — after update, repair and remove
under CR-23, and Environment activation under CR-3. The pattern is now deliberate: **a
refusal is visible in a way an assumption never is.**

## The five repair properties are asserted, and none of them needed softening

`07` requires a repair to be approved, captured, repaired, verified and restorable, and
none of the five was asserted anywhere. All five are now, and two of the tests are the
ones that matter:

- a restore point that **cannot** be captured yields zero repairs, zero writes and zero
  health runs — not a warning and a repair anyway;
- the package manager reporting **success** while the finding persists yields
  `RepairDidNotResolve`. The rule that raised the finding is re-run and **the rule wins
  over the repair's own word**, which is what `14` §13.4 means by verification.

No production change was needed to make any of them assertable. That is the first time in
this project a contract's promises turned out to already hold.

## Diagnostics history is bounded in code and unbounded in practice

`PruneAsync` is fully tested — count bound, age bound, both, empty, cascade — and **is
never called by the application.** Startup stage 9a prunes `IOperationHistory` alone,
while the store's own remarks say "pruning happens at startup". `14` §16.3 rule 4 makes
unbounded history a defect.

Left unfixed on purpose: unlike `OperationHistoryRetention`, `DiagnosticsRetention`
declares no default bound, so the missing piece is a number nobody has chosen, not a line
of code. T-502 stays 🟡 with the reason named.

## The trust chain was not weakened to make an update demonstrable

T-405 needed detection and selection over real version listings. The straightforward way
to get a green demonstration would have been to relax integrity checking, since the
shipped index still holds placeholders. Instead, **a version with no published integrity
is not selectable**: 3.0.0 unpublished means 2.0.0 is chosen and 3.0.0 is still listed
with its reason. Ordering is numeric, so 8.3.14 beats 8.3.9.

## Failure isolation, and the two limits recorded with it

One consultation path guards definitions, catalog and every cache probe; a throw becomes
`repository.unavailable` naming the failing repository, and the operation continues.
`OperationCanceledException` propagates untouched — a cancelled operation is not an
unavailable repository.

Two limits are recorded rather than glossed. This build has **two repository backings**,
not N, so several Local Cache definitions rest on one cache and a cache failure names all
of them; and isolation is **one-directional**, because the Official Repository is the sole
source of what exists, so when it is down nothing is listed however healthy the caches
are. Both are asserted and documented. Claiming a third healthy repository would have
been an invention.

## Two questions left open on purpose

A declined repair reports `Failed` where the Package Manager reports `Cancelled` for the
same situation — one condition, two vocabularies. And on the failure path, verification is
recorded *before* the rollback, so the stored row describes a machine that no longer
exists by the time the call returns. `14` §13.4 rule 4 requires the outcome recorded and
does not say when. Neither was changed: both are contract questions, and this log's
recurring complaint is decisions made inside tasks that were not about them.

## Documents corrected

`14` §11.3 and §11.4 both still read "**Store:** undetermined — **CR-5**" while CR-5 had
been answered in §21. **An answer that reaches the register and not the sections it
settles has not been recorded**, and the next reader of §11.3 would have found an open
question that was closed. §6.1 gained the Project Manager's real state — no edges declared,
identification refused, status reporting limited to `Registered` — and §21 gained CR-26.

## Still true, and not a task on any board

**No user interface exists for anything built after Wave 1.** `Views/` holds Home,
Settings and the shell; install, update, remove, repair, search, versions, diagnostics,
environments and projects are reachable only from a test. `13` slices 2.8 and 2.9 are
capability slices that say results are shown to the user. This is the largest single gap
in the project, it has no task on the board, and by Working Rule 4 that means `13` is
missing it.

---

# 2026-07-31 — T-307, required-package verification

`04`: "A Project may depend on one or more Packages. The application shall verify required
Packages before starting the Project." Slice 3.7 adds the part that makes it useful —
**with the missing packages named**.

**Verified: `dotnet build DevServer.slnx --no-incremental` → 0 warnings, 0 errors;
`dotnet test` → 821 passed, 0 failed** (up from 785). Read, not predicted.

## The verification exists before the thing it precedes

Start is slice 3.8 and is blocked on CR-3. Verification is 3.7 and is not blocked on
anything, and keeping the two apart is what lets the answer exist at all today: a user can
be told their Project cannot run, and exactly which Packages are missing and why, months
before anything can run it. Folding the check inside a start would have made it unbuildable
until CR-3 is answered, and would have left it uncallable by a screen that simply lists
Projects.

## The Project Manager's first module edge

§6.11 permits two — Package Manager and Service Manager — and until now the module declared
neither, because neither had a consumer. This slice is the consumer of the first.

**The edge carries a question, not a command.** Of the Package Manager's nine operations
this module uses `StatusAsync` alone, and the test double throws on the other eight — so a
verifier that reached for an install fails a test rather than installing something. `03`
already draws that line for a Package's own dependencies (verification, never resolution);
this makes it structural instead of a matter of care.

## Three vocabularies not invented, and one rule not copied

`PackageRequirement`, `UnmetRequirement` and `UnmetReason` are the Package Manager's,
reused here exactly as CR-15 reused them for the Environment. The bound check is
`PackageVersion.Satisfies`, which is now called from three places: the installed-package
check, the Environment's compatibility check, and this.

**One definition of "a usable version" across three callers.** A private copy here is
precisely how a user comes to be told that PHP 8.3 is missing on the Project screen and
installed on the Package screen.

## The answer is not a Project status

`04`'s four states are Registered, Running, Stopped and Failed, and **none of them means
"cannot run yet"**. An Environment has `Incomplete` for that; a Project does not. Reporting
`Failed` for unmet requirements would say something went wrong when nothing has happened at
all, so verification is its own report and a test asserts that running it leaves the
reported status alone.

For the same reason an unmet requirement is a **successful** result carrying an
unsatisfied report, not a failed operation: the verification ran and produced an answer,
which is what succeeded. A caller has to be able to tell "the Project is missing PHP" from
"this Project could not be examined", and a store that cannot be read fails the
verification rather than passing it — the worst available answer being "satisfied" over a
check that never happened.

## `Checked` exists so two identical-looking answers stay different

"Nothing is missing" and "nothing was required" both leave the unmet list empty and both
report satisfied. One is a Project ready to run; the other is a Project nobody has told
this application anything about. The count is the only thing that separates them, and
without it a screen would show a green tick for a Project that has never been described.

## A gap found while building it, recorded rather than filled

`04` says **a Project references the development environment required to run the
application**, and nothing in this build records that reference.

No slice in `13` assigns an Environment to a Project. T-304 is "Environment: identity,
assignment, validation" and what it built answers whether an Environment *could* be
assigned (`CanAssignAsync`) — it never stores that one was. CR-24 settled the direction, a
Project knows its Environment, so the field belongs on the Project, which did not exist
when T-304 was built.

That is why this verification checks a Project's own requirements **against the machine**
rather than against an Environment — and it is also the shape §6.11 allows, since the
Project Manager has no edge to the Environment Manager and CR-15's `CanAssignAsync` already
takes the requirements as an argument precisely so neither module has to reach the other.
Recorded in `14` §6.1 and on the board as a hole in `13`, not as a decision taken here.

## Set, not edited

`04` names Register, Import, Start, Stop, Restart and Remove as Project Operations and does
not name one that changes a Project's dependencies. It is here anyway, and the reason is
stated in the contract rather than assumed: if requirements could only be given at
registration, adding one would mean removing the Project and registering it again, which
loses its configuration and its identity for a change `04` treats as ordinary. `04` names
no operation that edits a Project's *configuration* either, and `ConfigureAsync` exists for
the same reason — the document lists responsibilities in one place and lifecycle verbs in
another.

The set is replaced whole, and the same Package required twice is refused rather than
resolved: two entries are two ranges and `04` gives no rule for choosing between them —
intersecting, taking the first and taking the widest are three different products. The
module refuses it and the table's primary key makes the refusal impossible to route around.

**The transactional case is the one worth having.** Delete-then-insert with the delete
committed and the insert refused would leave a Project requiring nothing — which verifies
clean and starts against software that is not there. A test sets a valid set, then a
refused one, and asserts the first survived intact.

---

# 2026-08-01 — Eighteen ✅ marks that failed their own completion test

Looking for the missing user-interface slices in `13`, I found they were not missing. `13`
§5.1 sorts slices into **capability (C)**, **foundation (F)** and **verification (V)**
because "done" means different things, and §5.3 gives each its own test. For a capability
slice, rule 5 is one sentence:

> **5. The capability is reachable and observable in the running application.**

§1.4 principle 4 says it twice more: *"a capability that is implemented in the Core but not
reachable by the user is not counted as complete"*, and *"every capability slice carries its
own view. No phase has a separate 'views and ViewModels' item."*

`Views/` holds Home, Settings and the shell. **Every capability slice from 2.8 onwards was
marked ✅ with its Core half built, tested and registered, and no view at all** — eighteen
rows: T-208…T-214, T-302, T-304…T-307, T-310, T-402…T-405, T-503. All are now 🟡.

**Nothing was overstated about the code.** The persistence, the module logic and the tests
are real, and that is what 🟡 now records. What was wrong was the mark — and wrong in the
direction this board is least able to survive: a plan whose own numbering says a phase ends
when the user can use it, and a board reporting three finished phases the user cannot open.

**It was not inherited. It was repeated.** T-307 was marked ✅ against slice 3.7 — a **C**
slice — the same day. The foundation test was applied to a capability row: built, tested,
build clean. That is the right test for the wrong column, and it is the fourth time this
project has recorded a task as done while a required half of it did not exist. The
difference is only of scale.

Working Rule 8: **look up the slice's Kind in `13` §5 before marking any row.**

## A setting the application honoured silently in the negative

`FileArtifactCache` ignored `RepositoryDefinition.Directory` entirely: a user pointing the
cache elsewhere in `repositories.json` was ignored, every artifact re-downloaded, and
nothing reported.

`06` puts repository storage implementation out of scope, so CR-6 is the only text that
defines the Local Cache — as "**the application's own download directory**", singular. And
the single `IArtifactCache` registration assumes that: if several `LocalCache` definitions
could each name a directory, there is no answer to "which one does a download go into".
Honouring one arbitrarily is a coin toss the user never sees; honouring all of them splits
the cache and contradicts §12.6's one layout.

So the reading taken is that the cache is one place, **and the other reading is reported
rather than silently lost**: a definition naming any other folder is refused with
`repository_definitions.cache_directory_unsupported`, on read and on write, with the folder
they typed and the only accepted one in the log. Path comparison is normalized — a trailing
separator, forward slashes, a `sub\..` segment or different capitalization are all accepted,
because refusing the user's correct answer would be worse than the silence being fixed. The
store already refuses the symmetric half of the same CR-6 sentence (an Official definition
carrying a directory), and this is that sentence applied to the other clause.

**CR-27 raised**, not blocking. The honest part is that `IRepositoryDefinitionStore`'s own
remarks assert the cache location *is* user-configurable — a code comment, not a numbered
document, and exactly what makes this a product question rather than a settled one.

## A flaky test with a global cause

A storage test failed once under parallel load and passed on its own. The cause is not load.

Six fixtures end in `SqliteConnection.ClearAllPools()`, and they have to: the provider pools
connections, so the database file stays open after the last one is disposed and Windows will
not delete an open file. But **`ClearAllPools` is process-global**, and xUnit runs test
classes in parallel by default — so one class's teardown was closing pooled connections
belonging to a different class still running against a different database.

**This is worse than an ordinary defect here.** Every rule in this project about finishing
work rests on a suite whose result means something; `13` §5.3 and this log's own habit of
reading `dotnet test` rather than predicting it both assume it. A suite that fails at random
teaches its reader to re-run instead of investigate, and the first real regression after
that lesson is the one nobody looks at.

All six now share one xUnit collection, so they run in sequence and the global call is safe.
It costs their parallelism and nothing else — they contend on one file kind anyway. Clearing
one pool by connection needs a connection the fixtures no longer hold, and disabling pooling
would test a configuration the application never uses.

**Verified: 0 warnings, 850 tests passing, three consecutive full runs.**

## The first capability view

`Views/PackagesView.xaml` and `ViewModels/PackagesViewModel.cs`. Nothing built after Wave 1
had a screen; this is the first, and it makes the observable half of slices 2.8, 2.11, 2.12
and 4.3 real: the package list, each Package's state, its installed versions and the one
that resolves, its declared versions with their availability, and whether an update can be
taken.

**Read-only, and that is a decision rather than a stopping point.** Install, update, remove
and repair each need the approval contract, progress and cancellation; bundling them into
this slice produces exactly the L that `13` §5.1 calls a slice that has not finished being
planned. There is no disabled button for them either — an offered action that does nothing
is worse than an absent one.

Three distinctions are asserted because each one looks identical on screen when it is got
wrong and means the opposite thing:

- **a list that has not loaded** versus **a catalog that is empty** — the same reasoning
  `PackageCatalogProvider` uses when it throws rather than hand back an empty catalog before
  startup stage 10;
- **an empty catalog** versus **a catalog that could not be read** — `14` §12.1, where
  "nothing found" and "nothing found because the only enabled repository is unreachable" are
  opposite answers;
- **"you are up to date"** versus **"a newer version exists that cannot be verified"** —
  §12.5, and the state every shipped Package is in today, so this is the distinction the
  screen will spend its first year making.

A condition met on every Package is said **once**: four questions are asked per Package and
an unreachable repository answers all of them, so a screen without deduplication would read
as eleven failures instead of one. Conditions render through `ProblemText` from the stable
code, and `Problem.Detail` is never read — it holds paths and exception text, which `11`
forbids surfacing. A test asserts that neither a path nor the raw code reaches the text.

**That the screen cannot act is asserted, not trusted.** The Package Manager double throws
on install, update, remove and repair, so a screen that reached for one fails a test instead
of doing it.

## Two agent runs lost to transport failures, and what it cost

The screen was built by a subagent that died twice mid-run — once before writing anything,
once after writing the view and the ViewModel. Neither was a fault in the work.

The first cost nothing: the tree was checked, no file had been created, the build was clean,
and the agent was resumed from its own transcript rather than restarted, so its reading of
the conventions was not thrown away. The second left the view, the ViewModel, both item
types and 268 keys in each resource file — all sound — and only the tests missing, so
finishing it directly was cheaper than a third attempt.

The instruction added after the first failure was to **write each file as it is finished
rather than batching them at the end**, so a cut connection costs one file instead of all of
them. It is the reason the second failure was recoverable.

---

# 2026-08-01 — Package operations: the seam, CR-28, and the screen

**Verified: 0 warnings, 921 tests passing.**

## Nothing could construct an operation request

Starting the operations slice turned up the deepest instance of this project's recurring
failure. `new InstallRequest` appeared **once in the whole solution, in a test**.
`InstallAsync` takes one, `InstallationWorkflow` consumes one, **nothing produced one.**

And the contract's shape made it impossible to produce. `InstallRequest.Steps` was
already-resolved steps, but `extractArchive` and `runInstaller` cannot resolve without an
artifact path, and the artifact is retrieved **inside** the workflow, after approval. The
caller could never know it. Those two kinds are what every shipped declaration uses.

**The suite was arranged not to see it**: `InstallationTests` builds `Step("extract")` by
hand — a synthetic `ResolvedStep` with no artifact path — so every installation test passed
over a request no caller could have built.

The correction was forced rather than chosen. Having the caller retrieve first would have
broken a property already asserted (approval precedes retrieval, so a declined install
downloads nothing), which leaves one shape: the request carries the **declared plan**, and
the Core resolves it after retrieval through a contract declared in L3 and realized in L2 —
the seam `IPackageIndexSource`/`CatalogIndexSource` already uses, so the Core still never
learns the declaration format.

The order is now: plan → restore point → approve → retrieve → verify → resolve → **compare
the resolved steps against the approved plan** → run. That comparison is not decoration.
Approval precedes retrieval and retrieval precedes resolution, so no resolved absolute path
exists when the user is asked — the approval names the *declared* target. Without the
comparison that becomes consent given under one description and used under another. It is
recorded as §12.5 rule 4.

## CR-28 answered, and the raised text was wrong

**A repair retrieves, by the same path an installation uses, under one approval that names
the retrieval.** All three answers follow from what is written: `07` requires that supported
repairs *can be executed* and `17` §4 gives every shape a repair that acts on the artifact;
Rule 6 means the retrieval path is installation's, cache-first and verified, not a new
policy; and `07` requires approval "before execution", singular, so the retrieval is an
effect in the one list rather than a second prompt — a user asked twice mid-operation learns
to dismiss prompts, which is the failure C23 exists to prevent, reached from the side of
asking too much.

**The request was raised naming two of the three shipped Packages. That was wrong** —
`git.json` declares `runInstaller`, which needs the artifact exactly as `extractArchive`
does. **No shipped Package was repairable.** Corrected in the register rather than left in
the raised text, because the register is what a later reader trusts.

## An effect the vocabulary could not describe

The retrieval was first named `ApprovalEffectKind.Create`, which is true — a download writes
a file — and produced the line `Create: mariadb-11.4.4-winx64.zip`. That says nothing about
a network.

The vocabulary is closed so that an operation which cannot describe itself does not run, and
the enumeration's own documentation says adding a kind is a visible change *and that this is
the point*. **Leaving the one effect that leaves the machine described as a file appearing is
not a smaller change than adding a kind — only a quieter one.** `Retrieve` added, in both
languages: "Download from the internet: …".

It is deliberately not graded as modifying the environment: a retrieval writes into this
application's own download directory and touches nothing the user installed, and the one
thing a user must be able to trust about that list is that its entries are proportionate.

## What the screen does today, said plainly

Four commands, each cancellable, each disabled while another runs, each building its request
through the planner — asserted, not trusted.

- **Install** — plans, is approved, reaches retrieval, stops at
  `repository.integrity_entry_placeholder`. Nothing changed.
- **Update** — never reaches planning: `NewerVersionNotObtainable` selects nothing, and the
  screen shows the module's own reason rather than a generic failure.
- **Remove** — would run; nothing can be installed, so it is unreachable in practice.
- **Repair** — approved, retrieves, stops at the same placeholder.

**The refusal is graded `Refused`, not failed, and styled neutral.** Red is kept for the
could-not-read-the-list state. It is the outcome every user will meet today, and it was
designed rather than left over.

Two readings worth recording: an unobtainable version stays **selectable**, because
filtering it says only "this application will not install it" while letting the operation
reach retrieval says *why*; and an update whose settings were dropped is graded
**Incomplete** even though the result succeeded, because CR-25 names those losses and a
plain success would let a real one read as clean.

## CR-29 raised: two facts nothing can establish

**Dependants.** `RemovalPlanRequest.Dependants` is documented as a fact the Version Manager
answers, and `IVersionManager` has no member that answers it. **Nothing has ever populated
it.** CR-14 rule 5 says dependants are named and never used to block — so the screen does not
block, and says so before consent. The gap is that a user approves a removal while this
application cannot say what it breaks, which is the exact sentence CR-14 rule 5 exists to
guarantee.

**Supplied values and the data directory.** A Package may declare `{port}` or `{dataDir}`;
nothing reports that it needs one, and no layer may compose a path. Installs pass neither, so
such a Package fails closed *inside* the operation instead of being refused with an
explanation.

## Said without rounding up

The agent that built the screen corrected its own arithmetic: 920 − 880 is not its test
count, because the 880 baseline predated the planner work. It reported +23 and named how it
derived the figure. The repair agent did the same. **Two reports that refused a flattering
subtraction are worth more here than the tests they added.**

Also not done, and recorded rather than discovered: `RepairAsync` takes no progress reporter,
so a repair download reports none; the `Progress<T>` hop to the bound property is untested
because driving it without a synchronization context is nondeterministic; and **the
application was never run** — XAML compiles, but no binding was resolved at runtime, and a
mistyped binding path fails to a trace log rather than to the build.

---

# 2026-08-01 — The seventh step kind, two Packages that can actually be retrieved, and a screen you can scan

Three requests, in the order they were made: redo the design; make the list say whether a
Package is installed, whether there is an update, and what the newest version is; add
Composer and Node.

**950 tests pass. 0 warnings.** Verified against an isolated artifacts path, because a
running `DevServer.exe` held the normal output directory — see the last section.

## The design: a page that was pretending to be a workspace

The Packages screen was one long `StackPanel` inside the shell's single `ScrollViewer`,
with the shell also imposing a maximum content width on every view. On a master-detail
screen that arrangement has a specific failure: the detail pane and its two version lists
grow the page, so scrolling down to press **Install** scrolls the catalog you chose from
out of sight. The width cap made it worse — two columns inside 880px left roughly 330px
for the list.

So the constraint moved to where it is a decision instead of a default. The shell now
hands the whole column to the view and scrolls nothing. `HomeView` and `SettingsView` —
which really are reading pages — apply `PageScroll` and the content-width token
themselves. `PackagesView` fills the column and gives each pane its own height, so the
catalog scrolls on the left and the detail on the right and neither pushes the other off
the window.

Nothing was loosened to do it: the same tokens are used, one layer down. Three roles were
added to the design system rather than written inline — `PageScroll`, `FieldLabel` /
`FieldValue` (a label-to-value gap that was repeated fifteen times as a literal), and
`StatusChip`. Two brushes were added to **both** theme files, `SuccessMutedBrush` and
`WarningMutedBrush`: a chip fills with the muted brush and draws its text and border with
the full-strength one, which is what keeps a 12px label above 4.5:1 against its own tint
in light and dark.

## The three facts, on the row

`PackageListItem` gained `InstalledVersion`, `LatestVersion` and `InstallState`. The first
two are read from the head of lists the modules had already ordered — **nothing here
sorts**. `CatalogIndexSource` orders declared versions with the version comparison and
explains in its own remarks why a second consumer doing it again is the defect that offers
a downgrade and calls it an update; a test now asserts the screen takes that head rather
than re-deriving it, by checking the value the module gave rather than the value a naive
comparison would pick.

`InstallState` is a three-value presentation rollup — not installed, installed, update
available — and it introduces no rule: it is `HasInstalledVersions` and
`IsUpdateAvailable` arranged for a glance. It lives in the presentation layer for the
reason Rule 1 gives: below the boundary it would be a second place where "is it installed"
is decided.

**Order matters in it, and that is tested.** Not-installed is decided first, so a Package
with nothing on the machine cannot be shown as having an update — the test arranges the
incoherent case deliberately, because the point is that the screen cannot be talked into
it by an answer from below.

**The chip's colour never carries the meaning.** It says the state in words and the colour
reinforces it (`11`), and "not installed" stays neutral — it is an ordinary state of a
Package, and colouring it would make a fresh catalog look like a screen of errors.

**One thing the label had to be honest about.** "Latest" here is the newest version *this
installation's catalog declares*. Nothing asks a vendor what they released today; the read
costs no network traffic, which is what makes four questions per Package acceptable. So it
is labelled **Latest available**, with a note saying where the answer comes from. For
`php`, `mariadb` and `git` that answer is currently around two years old, and the screen
says the newest it knows rather than the newest there is.

## Composer needed a step kind that did not exist

`17` §1 has always said a tool needing a new kind requires **a code change reviewed as an
architecture change**, and §4.4 said the same twice more about "the seventh kind" nobody
had yet needed. Composer for Windows is one already-runnable `composer.phar`.
`extractArchive` needs a container it does not have. `runInstaller` executes what it was
handed — which is exactly what must not happen to a file that *is* the tool.

So `placeArtifact` was added, and the review is visible where it should be: the kind count
in `StepVocabularyTests` and the enum count in `ShippedCatalogTests` are asserted by hand,
so the number could not move without someone editing it and saying why. Both edits are in
this change, with the reason in the comment.

**It copies and never executes**, and the test proves that by the negative: the file it
places is not a program, so a step that tried to run it would have failed with a start
error. Its `target` is confined twice — refused at validation for being rooted or
climbing out with `..`, and confirmed again at execution against the *resolved* path.
Copying is not harmless; it is safe because of where it may land.

`17` was updated to 1.2: the kind table, a new rule 2 clause, §4.5 as the fourth proof
shape, the verdict table, and a correction to the two closing "seventh kind" paragraphs so
they go on describing the next change instead of the one that already happened.

## For the first time, something can actually be installed

Node and Composer ship with **absolute HTTPS locations at the vendor's own distribution
point** and **digests read from the vendor's own published checksum document** —
`nodejs.org/dist/vX/SHASUMS256.txt` and `getcomposer.org/download/X/composer.phar.sha256sum`
— never from anything that travelled with the artifact (C45). Four entries in the integrity
index moved from `placeholder` to `published`, each recording where its digest was read
from in a `publishedBy` field that no code reads.

`php`, `mariadb` and `git` were **left refusing**. Their `source` values are still bare
file names and their digests are still placeholders. That is not an oversight left for
later: it was outside what was asked, and inventing digests for them is the one thing this
whole trust chain exists to prevent.

**Two tests had to stop asserting the old blanket claim**, and this is the part worth
recording. `A_planned_install_still_refuses_for_the_reason_it_should` asserted that *every*
shipped version refuses. That was true and is now false, and leaving it would have meant a
test asserting a defect. It was not deleted and it was not narrowed to the packages that
still fail — either would have quietly stopped checking the ones it was edited around.
Instead the claim was split and **the index decides which half applies**: a placeholder
must refuse *by name*, and a published entry must have a usable digest **and** an
`https://` location. That pairing catches the combination nobody would notice — an entry
published against a bare file name, which verifies a file no retrieval can reach.

The same treatment went to
`The_shipped_index_answers_for_every_reference_the_shipped_declarations_name`: what it
checks is now "the index has an answer", with `RepositoryIntegrityEntryMissing` as the one
unacceptable one. That is the invariant it was always really guarding, and it survives
publishing.

## Composer's two ⚠️, marked rather than argued away

It declares `dependsOn: php` — a `.phar` without PHP is an inert file, and §3.3 rule 2
makes that a reported outcome rather than an automatic install.

It declares **no `versionProbe`**. Confirming Composer's version means running the phar,
which means running PHP, which means this application choosing *which* PHP — a decision
§13.1 rule 3 says to decline rather than get wrong. So discovery locates `composer.bat` on
the user's `PATH` and stops: **found, version unknown**. The verdict table carries two ⚠️
for it. This application can say Composer is on the machine and cannot say which version.

## The application had been run — by someone else

The build failed on a locked `DevServer.Core.dll`: a `DevServer.exe` was running and
holding the output directory. The previous entry recorded that the application had never
been run; that is no longer true, though not by anything in this session.

Its process was **not** killed. Verification went to an isolated artifacts path instead,
which proves the compile and the suite and proves nothing about the running instance —
**the new build is not in `bin`, and the running copy is the old one.** Whoever is running
it has to close it before the normal output directory can be written.

So the standing gap is unchanged and worth repeating plainly: no binding on the rewritten
screen has been resolved at runtime by this session. XAML compiles; a mistyped binding path
fails to a trace log, not to the build.

---

# 2026-08-01 — the running copy was closed, and the gap above was closed with it

**Build:** Release, `--no-incremental`, 0 warnings · **Tests:** 950 passed

The previous entry ended by naming a blocker it could not clear itself: a running
`DevServer.exe` held the output directory, so the verified build went to an isolated
artifacts path and the copy on screen was the old one.

Closed through `CloseMainWindow()` rather than a forced kill — which exercised the T-114
shutdown path incidentally, and it exited clean. The rebuild then went to `bin` normally.

**The first launch exited immediately with code 0 and no window.** Not a defect: during the
two and a half minutes of the rebuild another session started an instance, so this launch
found it, signalled it and withdrew — CR-18 behaving exactly as specified. Recorded because
the symptom reads like a crash and would be debugged as one. Relaunched from a confirmed
empty state.

**The standing gap is now closed.** Startup log: settings loaded, store at schema 6, five
declarations read, catalog loaded with five Packages, `Navigated to PackagesViewModel`,
integrity index loaded with eight entries. Seventeen `INF` lines, two `DBG`, and **no `WRN`
and no `ERR`**. The rewritten Packages screen has been resolved at runtime.

**The limit of that claim, stated rather than implied:** WPF binding failures go to the
debug trace, not to Serilog. "No error logged" is not "every binding resolved" — it is the
strongest thing this evidence supports.

---

# 2026-08-01 — CR-29 answered and built; CR-30 raised and answered in part

**Build:** Release, `--no-incremental`, 0 warnings · **Tests:** 955 passed

## CR-29a — the member the register said existed

`RemovalPlanRequest.Dependants` was documented as a fact "the Version Manager answers", and
nothing in the solution had ever populated it. Two facts were being asked of one layer:
*requires* is declared and only L2 may read a declaration, *installed* is the Version
Manager's and it owns nothing else.

Added `IDeclaredRequirementSource` (L3 contract, L2 realization — the third instance of the
arrangement `IServiceEndpointSource` and `IPackageIndexSource` already use) and
`IVersionManager.DependantsAsync`, which intersects the declared edges with the installed
set.

**The screen's standing notice was removed.** `RemovalNotice` was set once in the
constructor and said, on every removal, that this application could not list what the
removal would break. That was true when it was written and is now false, so it is set from
the dependants read instead — empty when the answer is known, and present only for the case
that stays unanswerable: installed, but no longer declared. Leaving it standing would have
been the application telling the user it cannot answer a question it had just answered.

**Not weakened:** CR-14 rule 5. Dependants are named and never used to block; both new tests
assert the removal still runs.

## CR-29b — the data directory

`IAppPaths` gained one base, `PackageDataDirectory`, and `IVersionManager` gained the
per-Package derivation beside `VersionedRoot`. **Keyed by Package and not by version**, and
that is the load-bearing part: CR-23 makes an update install into a *new* versioned root, so
data kept under a versioned root would be abandoned by every update — the developer's
databases left in the old folder while the new version starts empty. CR-14 rule 2 had
already required it outside the versioned root for removal's sake; this is the second reason
and it bites sooner.

**Still open inside CR-29b:** the planner member reporting which placeholders an operation
requires. Until it exists, an install needing `{port}` still passes approval and fails during
step resolution. Named here rather than left to be rediscovered.

## CR-30 — placement, raised from a product requirement and answered in part

Two kinds of Package: the tools used from any shell, and the servers a local environment is
built from. Declared as an attribute rather than inferred — a Core that decided placement by
looking at a Package's type, or its name, is the Rule 3 erosion the suite scans for.

**⛔ Half of it is refused under CR-13 and the refusal is recorded rather than worked
around.** The requirement is that an already-installed tool be updated *in its own folder*.
Where that folder is one this application created, that is exactly what the answer does.
Where it is `C:\Program Files\…` — where a vendor installer run by an administrator puts
these tools, and where CR-17's detection will find them — writing to it needs elevation, and
CR-13 answered that this application never elevates. So: reported, never touched, and never
silently duplicated either. **Owner's call, taken the conservative way until reversed.**

## ⚠️ A defect this session introduced, found and corrected

Twenty-two call sites needed a second constructor argument, and the bulk rewrite was done
with PowerShell `Set-Content -Encoding utf8`. In Windows PowerShell 5.1 that reads a
BOM-less UTF-8 file as the ANSI codepage and writes it back double-encoded: **eight test
files acquired a BOM and 68 mangled characters between them.** The build stayed green and
the tests stayed green — the damage was entirely inside comments, which is exactly why it
could have survived indefinitely.

Reversed by decoding through code page 1252 and rewriting without a BOM; verified at zero
mojibake and zero BOMs. **The lesson is the tool, not the care:** a bulk text rewrite on this
repository goes through an encoding-explicit path, because the failure is invisible to every
gate this project has.

## The shipped content gap is closed — all five Packages are retrievable

The three Packages that refused now have absolute HTTPS locations and published vendor
digests, read from the vendor's own checksum document over HTTPS as C45 requires:

| Package | Version | Digest read from |
|---|---|---|
| `mariadb` | 11.4.4 | `archive.mariadb.org/mariadb-11.4.4/winx64-packages/sha256sums.txt` |
| `git` | 2.47.1 | the `git-for-windows` release page for `v2.47.1.windows.1` (size also published: 69,109,976 bytes) |
| `php` | 8.3.33, 8.2.33 | `downloads.php.net/~windows/releases/sha256sum.txt` |

**PHP's declared versions changed, and that was forced rather than chosen.** 8.3.14 and
8.2.26 appear in **neither** the current checksum document nor the archive one — the vendor
publishes digests only for versions it currently ships. The alternatives were to leave PHP
refusing, or to compute a hash locally and publish it, which is the one thing the index's own
note forbids: a digest from the same origin as the download verifies nothing. Declaring the
versions the vendor still stands behind is the only option that keeps the trust chain real.

`Integrity/index.json` moved from `"status": "partial"` to `"complete"`: eight entries,
zero placeholders.

**Not yet demonstrated:** that these four artifacts actually retrieve. Two of the three
locations redirect — `downloads.php.net` is itself the target of `windows.php.net`'s 302,
and GitHub's release download redirects to `objects.githubusercontent.com`. Whether
`HttpArtifactSource` follows a cross-host redirect is untested, and it is the next thing to
find out rather than something to assume.

---

# 2026-08-01 — CR-30 confirmed and built; eight screen and catalog items

**Build:** Release, `--no-incremental`, 0 warnings · **Tests:** 969 passed (from 955)

Eight items, requested together and worked in dependency order. Two of them started as
bug reports and turned out to be the same class of defect — the application ignoring the
thread and the theme it had been told to respect.

## The owner confirmed the CR-13 refusal, so CR-30 was built as answered

`node`, `composer` and `git` now declare `placement: "Shared"`. What that means in code:

- **A closed field on the declaration** (`17` §3.1), read by the Package Definition layer
  and carried on the request. The Core branches on the value and on nothing else. The
  shortcut this rejects is reading placement off `PackageType` — a per-tool rule inside
  generic code, which is what Rule 3 forbids and what the suite scans for.
- **`IAppPaths.SharedProgramsDirectory`** → `%LOCALAPPDATA%\Programs\DevServer`, and
  `IVersionManager.SharedRoot`, which has **no version component**. That absence *is* the
  placement: one of the tool exists, because two of them on one `PATH` is the defect.
- **`IUserPathRegistry`**, a new outward capability (L3 contract, L1 realization) writing
  `HKEY_CURRENT_USER` only. Prepended, not appended — appending would leave an older
  installation resolving first while this application reported a successful install of the
  newer one.
- **Ordering:** the previous version's record is forgotten *after* the new one is in place,
  never before (Rule 13).

**Neither half of the completion fails the installation.** A search path that could not be
written and a record that could not be forgotten are reported *beside* a success. This
needed a result shape the Core did not have — `OperationResult.SuccessWithProblems`, kept
distinct from `Partial` because `Partial` means the environment may be half-changed and
this means it is exactly as intended while something around it did not hold.

## CR-31 raised: MySQL is declared and deliberately refuses to install

MySQL was asked for, and the declaration and its `my.ini` template are shipped. Its
integrity entry is a **placeholder on purpose**, and the reason is not laziness:

**Oracle publishes an MD5 digest on its download page and no SHA-256 anywhere this
application can read.** Retrieval implements SHA-256 and refuses every other algorithm by
name. Computing a SHA-256 locally would be a digest from the same origin as the download —
the exact thing C45 says verifies nothing.

So MySQL appears in the catalog, and refuses at retrieval, with the reason recorded in the
index itself. **CR-31** asks the owner to choose: implement MD5, implement signature
verification against Oracle's published key, or leave it declarable and uninstallable.

`Integrity/index.json` went back from `"complete"` to `"partial"` — nine entries, one
placeholder. MariaDB gained 11.8.8 alongside 11.4.4, digest read from
`archive.mariadb.org/mariadb-11.8.8/winx64-packages/sha256sums.txt`.

## Six screen items

**The wheel did nothing over a button.** WPF routes `MouseWheel` as a bubbling event, so
any control under the pointer consumes the notch before the panel behind it sees it.
Handled on `PreviewMouseWheel`, which *tunnels* and therefore arrives first. The panel
scrolls and nothing inside it does, which is what was asked for.

*Corrected once, in the same round:* the first version multiplied Windows' "scroll N lines"
setting without converting lines to pixels — `ScrollToVerticalOffset` measures device-
independent pixels — so a notch travelled 9px instead of 48. Reported as "very slow", which
is exactly what it was.

**The installation path is on screen**, read afresh per selection rather than carried on
the row: the row is built once per load and a removal since then would leave it pointing at
a directory that is gone (§10.4). It matters more now than it did last week, because after
CR-30 the destination differs by placement and is no longer inferable.

**The operation buttons are derived from state.** Install hides when the *chosen* version is
already installed — not merely when something is — because a Package may declare several and
a developer may want a second. Update shows only when there is a newer version this
application can verify. Remove, repair and "use by default" appear only against an installed
selection. **Visibility, not permission:** `CanInstall` and the reason text are unchanged, so
the four causes of "no update" are still stated in words.

**A version can be made the one the shell resolves** — `IVersionManager.MakeDefaultAsync`,
on that module because it already owns which version resolves. Every other version comes off
the path before the chosen one goes on: adding without removing would leave the outcome
decided by their order while reporting success.

**The catalog can be filtered.** Stored in Application Configuration, and **empty means
show everything** — a stored list of all of them would hide every Package added later.
**Anything installed is shown regardless**, and its checkbox is disabled rather than absent:
hiding an installed Package would leave it with no way to be updated, repaired or removed,
turning a display preference into a way to strand software.

This exposed a real trap: `ApplicationSettings` is a record, and a record's generated
equality compares a list by *reference*. Settings written and read back would never have
compared equal, and anything asking "did this change" would have answered yes on every load.
Structural equality written explicitly.

## ⛔ A defect the log found, unrelated to any of the above

```
[ERR] Unhandled exception on the UI thread
System.InvalidOperationException: The calling thread cannot access this object...
   at App.ShowShell()  ←  App.OnSettingsChanged()
```

**Changing the display language threw.** `ApplicationSettingsService` raises `Changed` from
the continuation of its own asynchronous write — a thread-pool thread — and the handler
touches the theme dictionary and `Application.MainWindow`.

The symptom is worth recording because it reads as success: the setting is written,
persisted and logged, and only the *shell rebuild* fails. The interface keeps the old
language until the next launch, where it appears correct. Marshalled onto the dispatcher.

**Scroll bars had never been themed at all** — the design system covered everything the
application draws and nothing the framework draws for it, so WPF's default light chrome
appeared in both themes. An implicit `ScrollBar` style, `DynamicResource` throughout so a
runtime theme switch reaches it.

## ⚠️ A defect this session introduced, found and corrected

A carelessly written bulk regex mangled three constructions in `VersionManagerTests.cs`
into `FakeDeclaredRequirementSourceX`. Caught on the next build and repaired. The encoding
lesson from the previous round held: every bulk rewrite went through an explicit
UTF-8-without-BOM path, and the files were checked afterwards at zero BOMs and zero
mojibake.

## What is not done, named rather than left to be found

- **No artifact has actually been retrieved.** Two of the four published locations redirect
  across hosts and whether `HttpArtifactSource` follows one is still untested.
- **CR-29b's planner half** — the member reporting which placeholders an operation requires.
  Until it exists, an install needing `{port}` passes approval and fails during resolution.
- **`Shared` update replaces in place.** The new version extracts over the old directory, so
  files the old version had and the new one does not will survive. The correct shape is
  install-to-temporary then swap, and it is not built.

---

# 2026-08-01 — two decisions taken, three rows corrected, and the build handed to agents

## What the owner decided

**CR-16 — the user starts a service, and the wiring is a configuration file.** Asked as two
questions and answered as two. Web-server configuration **is** written, and by
`renderTemplate` — the step that already renders `php.ini`, `my.ini` and `composer.bat` —
so no workflow acquires an opinion about what a web server is. The `hosts` file is **not**
touched in Version 1; that half was never put to the owner and did not need to be, because
declining to write a machine-wide file outside CR-13's boundary is the answer that requires
no permission. A Project is reached at `http://localhost:{port}`, which is true, testable,
and undoes itself when the service stops.

And nothing starts implicitly — not on opening, selecting or registering a Project. The
Service Manager records who asked, which is the same fact CR-4 needs at shutdown, captured
at the start instead of reconstructed at the end.

**CR-35 — PHP is bound to a web server by a configuration file, the way XAMPP does it.**
Task #17 had recorded this coupling as unraised and refused to invent it inside a
declaration; that refusal is what produced the question, and the question is what produced
the answer. The binding is **data**: a template beside the declaration in L2, rendered into
the web server's own configuration. It belongs to the **web server's** declaration — that
package owns the file and PHP is what it points at — which is what keeps a two-package
relationship out of a format that cannot express one.

One half is deliberately left open rather than assumed: whether a template may name another
package's installed path. `fastcgi_pass` has to point at where PHP actually *is*, and that is
a fact about an installation, not a constant.

## Three rows in the board were wrong, and two of them had been wrong for a round

**CR-32 said "open" while the code that answers it was already shipping.** The owner chose to
write the machine block rather than only report the shadowing; CR-13 revision 2 is that
decision and `ElevatedMachinePathRegistry` is that code, reached from
`PackagesViewModel.TakePrecedenceCommand`. Verified before changing the row rather than
recalled. Marked answered, with the note that two of the three ways out were taken together
and the claim was not withdrawn — it was made true.

**The Wave 0 summary sentence has now been a round behind the table twice running** —
"nineteen of twenty-seven", then "twenty-two of thirty-one", both stale the day they were
written. The sentence itself already said the table was the authority, which is what makes
this the interesting kind of defect: the rule was written down and then not followed. It is
now twenty-six of thirty-five, six blocking, and the wording says it is re-derived every time
it changes. It will be worth checking next round whether that held.

**The blocking list lost one entry and gained clarity on another.** CR-34 is now the *only*
decision holding the Service Manager. That is worth stating plainly because CR-16 and CR-34
have been named together in every previous round, and one of them is gone.

## Handed to agents, and why these two

The build is single-threaded — two agents running `dotnet build` against one tree collide on
locked output, and `git worktree` is no help here because `src/` is not committed. So the
partition is by whether an agent needs to build at all:

- **Task #19 — the planner reports required placeholders (CR-29's remaining half).** Owns
  the build, `ProblemCodes.cs` and both resource files. Promoted onto the critical path by
  CR-35: a web-server template consumes `{port}` and a document root, and task #17 cannot
  supply them until the planner can say they are required.
- **Task #20 — prove the shipped catalog actually downloads.** No build, no source edits,
  network only. This closes the oldest entry on the "what is not done" list: six declarations
  and nine integrity entries have shipped, and not one has been shown to serve the bytes the
  index expects.

## Still not done, and still named

- **`Shared` update replaces in place.** Unchanged from the previous entry. Not assigned this
  round because the one agent that may build is already holding it.
- **CR-34 is unanswered**, and with it every part of the Service Manager, task #17, task #18
  and the Home redesign that depends on it.

---

# 2026-08-01 (later) — CR-34 answered, T-308 built, and the two halves joined

**1044 → 1097 passing, 0 warnings, 0 errors**, verified on a quiet tree after both agents
finished rather than taken from their reports.

## CR-34 — the generic host, chosen from the start

The owner asked for the options to be explained before choosing, which is what produced the
argument that decided it: **extending the declaration does not solve the problem.** Apache and
MySQL can register themselves; nginx and `php-cgi` never will. So that option ends with *both*
mechanisms in the solution and the difference between tools in a code path — the outcome it
was being considered to avoid. One host image, and every service registered the same way.

The price is recorded rather than softened: a binary this project produces has no vendor
digest and never will. It is **not an artifact** — never retrieved, never cached, no integrity
entry — so it belongs to CR-8 (signing the deliverable) and not to §12.6. It was moved there
in the board rather than left without an owner.

## What running it taught, as opposed to what reading it suggested

Three defects in the host were found by executing it, not by review:

- **The child was started in the wrong method.** `ExecuteAsync` is the obvious place and is
  wrong: the host does not surface a `BackgroundService` failure through service start, so a
  child that never ran would have been reported to the Service Control Manager as **started**,
  and then stopped. Moved to `StartAsync`.
- **Console detection used the wrong call.** A pseudoconsole has no window, so the first
  version reported "cannot ask the child to stop" for a process with a perfectly usable
  console.
- **A child exiting during a stop was treated as a failure**, which handed the SCM a non-zero
  exit code and therefore ran whatever recovery action is configured — for a stop the user
  asked for.

The stop relay was proven, not asserted: `ping -n 600` printed `Control-Break` immediately
after the host logged that it had asked, refused to exit, and was terminated at exactly the
fifteen-second grace. What remains unproven until it is registered on a real machine is
stated in the same place, including the SCM transitions themselves and event-log writing.

## Two behavioural choices, both load-bearing

**Stop: ask, wait fifteen seconds, terminate.** The ask is a console control event — the only
*tool-agnostic* "please stop" Windows has. `nginx -s quit` and `mysqladmin shutdown` are facts
about one tool each, which is precisely what CR-34 exists to keep out of this image.

**A dead child stops the host; it is never restarted.** A host that restarts keeps the service
`Running` while the tool crash-loops, so **the screen lies** — the failure CR-34 names. And
Windows already owns restart policy through recovery actions, visible in `services.msc` and
the user's to change; an internal loop would compete with it *and* disable it, since recovery
can only react to a host that fails and this one never would.

## Three findings recorded rather than absorbed

**CR-36 — a privileged service running an image a standard user can write.** Raised by the
agent that built T-308, and the interesting part is why nothing had caught it: it follows from
CR-3, CR-5, CR-13 and CR-34 **together**, and no single one of them states it. Every
mitigation costs something already decided, which is why it is a request and not a fix.

**CR-37 — a killed host orphans its child.** Reported because the answer changes what a
*screen* says, not only what a process does: `Stopped` and `TerminatedUnexpectedly` are both
true and together they mislead, and the next start then fails to bind with no visible cause.

**CR-38 — `mysql` was given port 3308 by an implementation.** The `defaults` map itself is a
correction — `17` §4.2 already stated MariaDB's 3307 in prose and the format could not express
it — but no document names 3308. Recorded rather than left to stand, because a decision that
enters through code is the one nobody reviews.

## Wiring, and a copy trick that would have failed on a user's machine

`OutputItemType="Content"` copies a referenced project's own output and nothing else. That
sufficed for `DevServer.Elevation`, whose entire dependency set is the base library. The
service host carries the hosting package's assemblies plus its own `runtimeconfig`/`deps`
files — **the image would have shipped and failed to start, at boot, on a user's machine
rather than here.** The whole output directory is copied into a `ServiceHost\` subdirectory
instead, and the build now *errors* if that output is missing rather than shipping without it.

## A hole in the conformance suite, found and not yet closed

The architecture tests reach assemblies through referenced types. **An unreferenced project is
invisible to them** — so adding `DevServer.ServiceHost` broke no test, and equally nothing
asserts it stays dependency-free. `DevServer.Elevation` has had the same hole since it was
built. Both are exactly the projects whose isolation matters most, and both are the ones the
suite cannot see.

## Corrected while passing through

Six places in code cited **CR-3 as open** after it had closed. A refusal explained by a
decision that has since been made is worse than a refusal with no explanation — the reader
believes the constraint is still real. Reworded. `17` §3.5 rule 5 ("no step may require
elevation") was likewise not merely stale but **wrong** under CR-13 revision 2; corrected
beside itself rather than deleted, so the reader can see what changed and why.

---

# 2026-08-01 (later still) — the web servers, and a defect that mattered more than they did

**1097 → 1118 passing, 0 warnings, 0 errors**, verified on a quiet tree.

## The finding that outweighs the feature

**PHP could not be installed or repaired. At all.** `php.ini.template`'s own opening comment
wrote a word in braces as an example; the renderer cannot tell a comment from a directive, so
it read that as an unresolved placeholder and refused.

**Nothing caught it because nothing could.** Planning and resolution never render — the defect
is only reachable by executing an installation, and no test executed one. A suite of 1097
tests had no opinion about whether the catalog's most important package worked. It was found
by a *new* test that pushes every shipped template through the production renderer, written
while building something else entirely.

## nginx — published, and confirmed against the bytes

nginx.org publishes no checksum of any algorithm. That belief was right: the whole download
directory was enumerated — 607 `.asc` files, not one checksum document, and every candidate
URL a real 404.

But nginx.org links `github.com/nginx/nginx` from its own front page, and GitHub's release API
publishes a per-asset SHA-256 for the same Windows zip. **That is the vendor's own digest,
over HTTPS, from a genuinely different origin than the download** — precisely what §12.6 asks
for, with no code change.

The evidence for "same bytes" was elegant and was still not accepted as proof: the `.asc`
fetched from nginx.org hashes to exactly the SHA-256 GitHub publishes for its copy. Elegant,
indirect, and not the thing being claimed — so both archives were downloaded from the declared
nginx.org locations, hashed, matched, and deleted. **A digest this project publishes is one it
has compared against the bytes.**

## Apache — deferred, by the owner's own test rather than by a vote

Asked who the vendor should be, the owner did not choose from three options. They set a test:
*find where XAMPP gets its Apache, take that or newer — and if there is a problem, defer.*

**Where XAMPP gets it: Apache Lounge, in every branch.** Read out of `ApacheFriends/xampp-build`
rather than a readme — on Windows XAMPP does not compile Apache; it downloads Lounge's
prebuilt zip, and its other source path is a 302 to the same host. The test converged on the
vendor already declared, and strengthened it: the builder is an ASF committer.

**Then the second half of the test fired**, and the decisive fact was not the one anticipated.
The concern going in was governance — one person, no support policy. The fact that actually
settled it is mechanical: **Apache Lounge does not retain prior builds.** The exact artifact
XAMPP 8.2.12 was built from is gone, and so is the version its build repository currently
targets. **XAMPP's own build system could not rebuild XAMPP today.** For a catalog that pins
versions, that is not a governance preference — it is an entry that rots on someone else's
schedule. And a missing file there answers HTTP 200 with an HTML page, so the rot would
surface as a digest mismatch, which reads like tampering.

**Deferred, and nothing had to be undone: the state built this round already was the deferred
state.** Apache appears, configures, declares its service, and refuses to install. Only the
recorded reason changed — from what was suspected to what is known.

## Three things `17` could not say, raised rather than worked around

- **CR-40, and it is the one a user meets first.** The binding points at `php-cgi`, and
  §3.5 rule 1 confines `defineService` to the declaring package's own root — so a web server
  cannot register a service for PHP, and `php.json` declares none. **Both servers will answer
  502 on the first dynamic page.** Named, not routed around.
- **CR-39** — the runtime address is *supplied* and never hard-coded, but it is not *offered*:
  no contract answers "where is package X installed" for a different package, so a developer
  types a fact the application already holds.
- **The substitution set was closed at four**, while §3.5 rule 3 promised "configuration
  values the Configuration Manager supplies". A document root was therefore unsayable.
  Extended to six, pinned by a conformance test, and both new names describe **roles, not
  tools**.

## A decision worth reading twice

**FastCGI for Apache rather than the module**, and not for elegance: `php.json` ships only
non-thread-safe builds, and `php8apache2_4.dll` exists only in a thread-safe one. A
`LoadModule` line would have named a file that is never on the machine — a configuration that
looks right in review and cannot work.

## Also this round

Eleven `sizeInBytes` fields were null, so the cheap pre-hash guard — the one that names a
truncated transfer for what it is — was dormant for eleven of thirteen artifacts. Filled from
counts measured twice. The verification agent's own truncation bug, which nearly reported
MariaDB as vendor rot, is exactly the failure that guard exists to catch.

---

# 2026-08-02 — the first real installation, and the defect it found on the way

**1236 → 1268 passing, 0 warnings, 0 errors.** The oldest hole in this project is closed: an
installation has completed end to end through the application's own path.

## What was actually driven

Three shapes — **nginx** (archive, `strip 1`, rendered `nginx.conf`, `defineService`), **php**
(`strip 0`, rendered `php.ini`) and **composer** (`placeArtifact`, rendered `.bat`, `Shared`)
— installed, repaired and removed through the production composition: `HttpArtifactSource`
over the real network, the shipped index, the planner, step resolution, the executor.

**Verified by looking, not by return codes.** `php.exe -v` reported 8.2.33 and `php -m` listed
curl, mbstring, openssl, pdo_mysql and zip — which is the only way to know **the rendered
`extension_dir` actually resolved**, since a wrong one produces a PHP that starts and has no
extensions. `nginx -v` reported 1.31.3. `composer.bat --version` ran on the installed PHP.
Removal deleted every root, forgot every record, deregistered every service; a reinstall came
back `FromCache=true`, so the cache-hit branch is exercised too.

## The defect, and it is the reason this task existed

**The rendered `nginx.conf` was mangled.** nginx reads a backslash inside a quoted string as
an escape: `\r` in `\root` became a carriage return, `\n` in `\nginx` became a newline. This
Package's versioned root **always** contains `\nginx`.

**So nginx could never have started. On any machine. For any user.** It shipped, it was
declared, its digest was verified against the vendor's own document, its service was declared
— and the configuration written for it was corrupt in a way that no part of this project could
see. The same class hits Apache's `ServerRoot`/`DocumentRoot` and MariaDB's `datadir`; the new
test fails for **10 of the 16 shipped versions** without the fix.

**Why nothing caught it, and the reason is worth more than the fix.** Planning and resolution
produce strings and never render. The template test added a day earlier proves which *names*
resolve — and says nothing about what they resolve *to*. **No test had ever asked an installed
program to read what was written for it.** That is a whole category, not a case: this project
could verify every digest, satisfy every layer rule and pass twelve hundred tests while
shipping a configuration file the tool cannot parse.

The fix respells substituted values with forward slashes — the one spelling no configuration
language escapes and Windows accepts — and is **confined to values bound for a configuration
file**. Values handed to Windows as arguments keep the platform's separator, and a second test
guards that side so the rule cannot creep. Two shipped templates carried a comment claiming a
pasted backslash path "is passed through exactly as it was typed"; that was now false, so both
were corrected.

## The harness was deleted on purpose

A skipped integration test is a test nobody runs. This one needed to be **read**, not passed,
so it was built, run, reported and removed — and what survives is two offline theories over
every shipped version, verified to fail with the fix reverted. **A test that has never been
seen to fail is not yet a test.**

## Two board sentences were false, and one report about them did not hold up

The agent correctly refused to edit the board and reported both. The first was mine, written a
day earlier and false within a day — *"a real installation … has still never completed end to
end"*. Corrected, with what remains genuinely unproven listed beside it so the two are not
confused: service registration and start (faked, so the elevated helper and the generic host
have still never run, and **no page has been served**) · real `PATH` registration ·
**`runInstaller` — `git` is the only shipped shape whose install step has never executed** ·
`update` and CR-25's carry-forward · and the rollback path, because every operation succeeded
and no restore point was ever restored.

**The second claim did not survive checking.** It reported a paragraph asserting repair "is
refused during planning for every Package this build ships". No such sentence is in the board;
the closest is CR-28's row, which retains the **original request's** wording by design — §21
says it does, so that the request and its answer can both be read. Reported here rather than
quietly dropped, because an agent's finding is evidence and not a verdict, and this one was
checked before it was acted on.

## Left alone, deliberately

Empty parent directories survive removal — `packages\nginx\` remains after its only version
goes. Correct by design (the remover deletes the recorded `InstallRoot` and nothing else),
harmless, and it accumulates. Noted rather than fixed inside a task about something else.

And the separator rule is now **behaviour with no home in the specification**: `17` §3.5 rule 3
defines the closed substitution set and says nothing about the *spelling* a value arrives in.
It is documented in the resolver and in both templates; whether it becomes a numbered rule in
`17` is the owner's call.

---

# 2026-08-02 (later) — CR-8 decided in part, and the installer built signing-ready

**1288 passing, 0 warnings, 0 errors** — unchanged, because this round is packaging, not code.

## What the owner decided

Asked to choose a signing path, the owner answered the shape rather than the spend: **build
the installer unsigned now, structured so a certificate later is a `signtool` step and not a
redesign.** The research that framed it was checked against live Microsoft and vendor pages and
is recorded under CR-8 in §21. The one input that removed an option was the owner's own:
**the project is closed source**, which eliminates SignPath Foundation — the only free signer
Windows trusts — so there is no free trusted signature for this project, verified rather than
assumed. What stays open is only *which* paid certificate is eventually bought, and that does
not block the packaging.

MSIX was eliminated for this application specifically, and it is worth recording why so it is
not reconsidered from nostalgia: its container virtualises environment variables, which defeats
the whole job of the elevation helper (writing the *machine* PATH); it caps privilege at the
installing user, which the LocalSystem host exceeds; and it bars dependencies outside the
package, which is exactly what the host runs. The deliverable is a per-user installer.

## The trap this round existed to catch, caught

`dotnet build` copied the service host into `bin\ServiceHost\` and the app ran. **`dotnet
publish` did not carry it** — a baseline publish produced `Content\` and the elevation helper
but **no `ServiceHost\` at all**. On a user's machine the registration verb would then report
"host image missing" for a file that is present on every developer's box. This is the same
shape as the nginx and restore-point defects: correct in the environment that is tested, broken
in the one that ships. Fixed with a publish-time target, and **proven by running `dotnet
publish` and listing the tree** — three executables, `ServiceHost\` with its own runtime (223
files, self-contained) and `Content\`, verified by the coordinator independently rather than
from the agent's word.

## One decision taken while building, flagged not buried

**The service host ships self-contained — its own ~150 MB runtime, duplicated beside the app's.**
The reason is not laziness: the Service Control Manager launches the host as its own process
and sets no `DOTNET_ROOT`, so a framework-dependent host in a subfolder could not find the
parent's bundled runtime and would fail to start on a clean machine — fine on the dev box where
a global runtime exists, broken on the user's. It honours the "self-contained, runs on any
Windows box" decision for all three executables; the cost is installer size. A shared-runtime
scheme is possible but is a CR-34/CR-8 decision, not something to invent in a build script.

## What still needs one external thing

`ISCC.exe` (Inno Setup 6) is not installed here, so `DevServer.iss` has not been compiled into
an actual installer — the publish half is fully proven, the compile step is gated on that one
free tool. The build script detects its absence and stops with a message naming it. The signing
hooks (three executables plus the installer, each SHA-256 + RFC-3161 timestamped) are commented
and ready; enabling them is uncommenting and supplying a certificate thumbprint.

---

# 2026-08-02 (later still) — the four small decisions, answered and built

**1288 → 1313 passing, 0 warnings, 0 errors.** The owner delegated CR-42, CR-37, CR-36 and
CR-39 to the recorded recommendations and asked for them built. All four are done, and one of
them found a defect in another of them before it could ship.

## CR-42 — an environment variable is data, not a special case

`defineService` gains an `environment` map, and `php.json` declares `PHP_FCGI_MAX_REQUESTS=0`.
The cheapest option — establish the built-in recycle count and call it acceptable — was
rejected because it documents the symptom rather than removing it: whatever the count is, the
listener still exits, the host still follows it out, and the service is still reported `Stopped`
on a working day. `0` means never recycle. The value travels the same closed-argument path
everything else at the elevated boundary does — declaration → L2 → step contract → the host's
image path → the child's environment — and no tool name enters the Core to carry it.

## CR-37 — the Job Object, and it was driven, not asserted

The service host now holds a Job Object with `KILL_ON_JOB_CLOSE` and assigns its child to it.
Proven the way this project proves things: the built host was launched against a long-lived
child, the **host alone** was killed, and the child died with it — and with the job reverted,
the child (PID 27776) **survived orphaned**, which is exactly the failure CR-37 removes. The
diagnosability half was reported honestly as out of reach: the host is deliberately never told
the readiness port and may not read tool-specific stderr, so it cannot classify port-in-use
versus slow start without process-ownership attribution Windows will not give — so nothing was
added that would misfire on the existing readiness model.

## CR-36 — a hardening that broke repair, caught before it shipped

The elevated helper now tightens the install-root ACL at registration so a `LocalSystem`
service's binary cannot be swapped, and loosens it at deregistration. **Building it exposed that
it broke repair** — repair re-runs `extractArchive`/`renderTemplate` as unelevated writes into
the now-tightened root, and the agent surfaced that rather than hiding it. The deeper point is
the one worth keeping: **an ACL cannot tell a legitimate repair-write from the malicious swap it
guards against, because they are the same write.** So the answer is a consented window, not a
cleverer ACL. Repair of a service-bearing Package now deregisters (loosening the root) before
its file steps and re-registers after — two elevation prompts, which is the only shape
consistent with "no long-lived elevated listener." Update was **proven** unaffected rather than
assumed — it installs into a new versioned root that carries no registration yet. And the fix
was proven against a **real** tightened directory: with the loosen step removed, the repair
failed with an actual OS access-denied; restored, it passed.

## CR-39 — the application stops asking for what it already knows

A web server declares `dependsOn: php` and PHP declares a service with a port, so the config
screen now offers `127.0.0.1:{port}` as the editable default for `{runtimeAddress}` instead of
making the developer type it — Rule 12, made real. The projection walks the dependency chain in
L2 only. This also closed CR-40's last half: a server and its runtime now agree by construction
rather than by two hand-aligned suggestions, and the two shipped-catalog tests whose premise
("nothing can resolve another Package's address") was now false were updated to assert the
**stronger** derived mechanism, not weakened. The invented `runtimeAddress` defaults from CR-38
were removed entirely, so an absent dependency leaves the field empty and CR-29b's
refusal-before-approval holds — no fabricated address.

## Two connection drops, and why they cost nothing

The cluster agent and the completion agent each died mid-stream to an API error. Both times the
tree was checked before resuming — once it was a false alarm (the work was already on disk and
the agent verified before redoing), once the tree genuinely did not build (a half-added
constructor parameter) and the resume note carried the exact compile error. Neither produced
double-applied work, because the check was the file's content and the build result, never a
wall-clock window.

---

# 2026-08-01 — T-308: the Service Manager, and CR-3's three consequences

**Documents:** `14-SOLUTION_ARCHITECTURE.md`, `15-TASK_BOARD.md`, `17-PACKAGE_DECLARATION.md`

CR-3, CR-16 and CR-34 all closed on 2026-08-01, in that order and each because the one
before it moved. This is the round that spends them.

**Build:** `Build succeeded. 0 Warning(s) 0 Error(s)` — `dotnet build DevServer.slnx -c Release`.
**Tests:** `Passed! - Failed: 0, Passed: 1097, Skipped: 0, Total: 1097` — from 1044.

## What a controllable service is now

A registered Windows service, registered as **one generic host image plus arguments** and
through the **elevated helper and nowhere else**. Two verbs were added beside
`machine-path-add` and `machine-path-remove`, and they are closed in three places at once
rather than one:

- **The image is resolved beside the helper, never taken from an argument.** CR-34 makes that
  free — there is exactly one host image — and it is the difference between a verb that
  registers *this project's service host* and a verb that will register any executable an
  unelevated caller names. The second is a privilege-escalation primitive wearing a consent
  prompt that says nothing about which file it is for.
- **The name must carry the prefix the application derives.** Neither verb can be aimed at a
  service this application did not install.
- **Start type and account come from closed sets**, mapped to Windows' own spellings inside
  the helper rather than passed through.

Registration itself is `CreateService` through interop, not `sc.exe`. Shelling out would mean
composing a command line inside an elevated process and handing it to a shell to re-split,
which is the shape the helper exists to avoid. The image path *is* a single string — the
Service Control Manager stores it that way — so the helper quotes each element into it under
`CommandLineToArgvW` rules, and every element is quoted whether or not it needs it. The
exception that would have been needed is a path with a trailing backslash, which is exactly
what a working directory is.

## The three consequences, built rather than assumed

**(a) Removal deregisters — and if it cannot, it deletes nothing.** The service is stopped
first (a running service holds its own files open), then deregistered, then the files go. The
refusal is the part worth recording: deleting after a failed deregistration would *produce*
the stranded entry CR-3(a) describes rather than avoid it, so a declined prompt refuses the
removal and leaves the machine exactly as it was. The user can remove again and accept.

**(b) A failed registration is undone inside the operation** — inside the *elevated* process,
which is the only party that can: deleting a service entry is itself privileged, and by the
time the unelevated caller learns of the failure that process has exited and its privilege
with it. The caller then re-queries and reports a distinct condition if an entry survived
anyway, because an unverified rollback is exactly how the entry CR-3(b) rules out survives.

**(c) On exit, registered services are left alone.** §15.2 stage 4 is now **empty by
decision** and says so in both the document and the code. It is the only stage in that
sequence whose correct implementation is to do nothing.

## Where registration lives, and why it is not where it looks like it should be

Registration is an act of the **operation** — install, repair, remove — and not of the
Service Manager, and not of a step.

- **Not the Service Manager**, because CR-3(a) puts deregistration in a *removal*, removal is
  the Package Manager's, and `02` draws no edge from the Package Manager to the Service
  Manager. So it reaches the machine as an **outward capability** both modules may use, which
  is the arrangement the search path already has. An edge invented to make the work fit would
  be the erosion the conformance suite exists to catch.
- **Not a step**, because a step that raised a consent prompt would interrupt an operation the
  user has already approved with a restore point held open behind it. `defineService` still
  records a definition and changes nothing.

That made `17` §3.5 rule 5 — "no step may require elevation (CR-13)" — wrong rather than
merely incomplete. It was **corrected rather than deleted**, beside itself, the way §21
records CR-4 revision 2 beside CR-4: a reader who meets only the replacement cannot tell
whether the constraint was reconsidered or forgotten.

## The absence CR-34 was chosen for

`defineService` gained display name, start type and account, and **no `kind`**. The service
name is derived from identity and version and cannot be declared, so two declarations cannot
collide and a stranded entry begins `DevServer_` and is attributable by inspection.

An absence is the one thing an ordinary test cannot assert, so
`ServiceRegistrationConformanceTests` pins the step's members **by name** — the same device
`StepVocabularyTests` uses for the kind count. Reintroducing a kind now means editing a list
in a test that says why there is not one, which is the "deliberate rather than easy" CR-34
consequence 1 asked the conformance suite for.

## Two things that changed shape while being built

**Readiness is counted, not clocked.** The first version compared the injected clock against
a deadline. The injected clock is legitimately frozen in tests, so that loop never ends on the
one bench where the code is exercised. Attempts derived from the declared bound behave
identically in production and terminate everywhere.

**Crash detection needs both halves and cannot be moved.** The Service Control Manager knows a
service is stopped and does not know anybody expected otherwise. The module holds the other
half — who asked, and when — and that is the only reason the report can be made at all. It is
per session and deliberately not persisted: a record surviving a restart would claim this
application started something Windows started at boot.

## Raised rather than invented: CR-36

The service image, the tool it launches and the data directory are all under the user's own
profile, and the service runs as `LocalSystem`. That is a local elevation of privilege, and it
follows from CR-3, CR-5, CR-13 and CR-34 **together** — no one of them states it, which is why
nothing had caught it.

Every mitigation costs something already decided: the two low-privilege built-in accounts
cannot read the data directory, a named account needs a password this application will not
handle, and moving the root under `C:\Program Files` reopens CR-13. So it ships with
`localSystem` and the exposure written down, recommending that the elevated helper tighten the
access control on the installed root at registration — the only option that changes neither
CR-5 nor CR-13.

## Still not done, and named

- **A Project does not start its components through this module.** That is T-308's Project
  half; it needs the Environment reference T-304 never stored. The edge `02` permits has not
  been drawn, for Rule 8's reason.
- **The Environment Manager still refuses `Activate` and `Deactivate`.** CR-3 unblocked the
  mechanism; what is still unspecified is an Environment starting several services in order
  and what it does when the third fails.
- **The service host is not in `DevServer.slnx`** and was not built by this work. The two
  halves are wired by contract: `DevServer.ServiceHost.exe`, resolved from
  `AppContext.BaseDirectory`, invoked as
  `--child <executable> --working-directory <directory> [-- <argument>...]`.
- **`Shared` update replaces in place.** Unchanged from the previous entry.

---

# 2026-08-02 — CR-40 answered and built: PHP declares its own service, and the screen stops lying about it

**Documents:** `14-SOLUTION_ARCHITECTURE.md`, `15-TASK_BOARD.md`, `17-PACKAGE_DECLARATION.md`

**1216 → 1234 passing, 0 warnings, 0 errors**, read on a quiet tree after closing the running
copy.

## The declaration, and the one switch that was read rather than recalled

`php.json` gains a `defineService` step in `install`, `update` and `repair`, and a suggested
port in `defaults`. Both web servers already point at that port through `{runtimeAddress}`;
nothing about the format was stretched — the step is the same one MariaDB uses.

**The bind switch was confirmed from PHP's own documentation before it was written.** The
manual's own spawning example starts the gateway binary as `php -b <address>` against a
`host:port` or a socket path, which is the switch and the argument shape. The address in the
declaration is loopback on purpose: the listener answers this machine's web servers and
nothing on the network. It is not a hard-coded port — `{port}` is substituted into it, so the
shipped-catalog rule against port literals in steps stays true.

**Revision bumped to `2`**, because the declaration changed materially and that is what the
field is for.

## Consequence 1, which was the whole point and the easiest thing to skip

Two services must now be started, not one. A web server running while the runtime's service is
not will serve its static files and fail every dynamic page, and the answer the developer meets
is the tool's own gateway error. **A user shown only that has been told nothing.**

So `ServiceReport` gained `RequirementNotRunning`, raised as
`service.requirement_not_running` with text in both shipped languages. Three things about
where it lives:

- **Only the batch status member can answer it**, and that is the question's shape rather
  than a shortcut. The fact is about two installations at once; a report produced for one
  subject has no standing to describe the other. The single-subject overload leaves it false
  and the contract says so.
- **The relationship is read, never known.** The Service Manager asks
  `IDeclaredRequirementSource` — a Package Definition projection, not a module, so the empty
  edge set `14` §6.11 gives this module is unchanged. No tool name entered `DevServer.Core`
  or `DevServer.Packages`; the conformance scan is untouched.
- **It is reported per Package, not per installed version.** A server points at an address,
  not at a version, so one installed version serving is enough. Demanding all of them would
  warn about a machine that works.

**And it is only said about a service that is running.** Two stopped services are an ordinary
machine, and a warning on every row is a warning nobody reads.

## The screen, because a status that is decorative is a status that is wrong

The overview gained `ServiceIndicator.Impaired`, ranked above `Running` the way `Terminated`
is ranked above everything. It is filled — the service really is up — and warning-coloured,
because a green dot beside a server whose runtime is stopped is this application telling the
user their site works. The word beside the light still reads "running", because the machine
was right; what is withdrawn is the colour and what is added is a sentence, above the fold on
both screens rather than inside a row's detail.

`IsRunning` on the overview row now counts `Impaired`. Leaving it out would have been the
quiet defect in adding it: "stop everything" would have skipped a running server and the
screen would have reported nothing left to stop.

**The services screen now re-reads the whole list after a start, stop or restart** instead of
refreshing the row it acted on. Without that, starting a web server would come back with the
notice missing and the screen would withdraw a warning that is still true — and in the other
direction, starting the runtime now clears the notice from the server's row in the same
refresh. That is asserted on the number of batch reads, because a screen that refreshes one
row and one that refreshes all of them look identical otherwise.

## Consequence 4, asserted rather than assumed

A theory over **every shipped declaration that declares a service** removes it and checks the
entry was stopped first and then deregistered. It passes because deregistration is keyed on
the derived name and driven by the machine query rather than by the declaration — which is
exactly what makes it general, and exactly the kind of sentence the abandoned `PATH` entry
shipped under. It is a test now.

## Consequence 2 is visible, and CR-39 was not closed to make it go away

Two suggestions agreeing is the only thing that makes a fresh install of the runtime and
either server work with no typing, and it is now asserted over the shipped catalog: every
declaration suggesting a `{runtimeAddress}` must depend on a Package that declares a service
and suggests that same port. **No path was hard-coded and nothing was offered that could not
be** — CR-39 stands where it was.

## Raised rather than worked around: CR-42

**The gateway binary decides how many requests one process serves before it exits from an
environment variable, and `defineService` cannot carry one.** PHP's own IIS instructions set
that variable explicitly rather than relying on the built-in value, and `ini.core` documents
two `fastcgi.*` directives and nothing that substitutes for it. So a listener that reaches
the count exits, the generic host follows its child out, and the service reports `Stopped`
with `service.terminated_unexpectedly` beside it — correct, and pointing at nothing the user
can act on.

**What could not be confirmed:** the actual built-in value on the builds this catalog ships.
That needs a machine with the tool installed, not a document, and it is written down as the
cheapest of CR-42's three ways out rather than guessed at.

## Also this round

- `17` §4.1 is no longer "the easy case" alone — it carries the service, the four decisions
  behind it, and the tool property that must never be fixed in the Core. §4.7 item 4 is
  rewritten from "neither can, and that is CR-40" to the answer.
- Four new user-facing strings, in `Strings.resx` **and** `Strings.ar.resx`.
- A shipped-catalog test that takes every declared service through the real projection with
  nothing supplied but its own suggestions, and fails if it will not resolve. The projection
  answers `null` for a definition that will not resolve and that is reported as "declares no
  service" — so without this, a service whose port nobody suggested would install, register
  nothing, appear on no screen, and say nothing anywhere about why.

## Still not done, and named

- **The runtime serves one request at a time per process.** Windows has no process manager
  for it. Recorded in `14` CR-40 and `17` §4.1 so that whoever meets it does not solve it by
  teaching the Core what a worker pool is.
- **One listener means one version for every site.** Switching the default version changes
  all of them at once. Stated, not surprising anyone later.
- **CR-39, CR-36 and CR-37 are where they were.** None of them was touched by this work.

---

# 2026-08-06 — T-304's gap closed and reached: a Project stores its assigned Environment, two new screens make it and three other Wave 3 rows reachable, and CR-43 is raised for what none of this buys

**Documents:** `13-IMPLEMENTATION_PLAN.md`, `14-SOLUTION_ARCHITECTURE.md`, `15-TASK_BOARD.md`

**1234 → 1341 passing, 0 warnings, 0 errors.** Read twice: once after closing the running
copy for the backend half, and again after the screens, launched and driven live (below) —
the second read is the one Working Rule 1 asks for, since a suite that only exercises fakes
never asks whether the real container can build the real screens.

## The gap, and where it actually was

`04` says a Project references the development environment required to run it. CR-24
settled the direction months ago — a Project knows its Environment, never the reverse — and
T-304 built `CanAssignAsync`: a real answer to "would this Environment work for this
Project," asked through the Environment Manager and never invented twice. What T-304 never
grew was anything that kept the answer. `14` §6.10 recorded that plainly rather than filling
it on assumption: *"a gap in `13`, not a decision."* T-308's own writeup pointed at the same
hole from the other side — a Project cannot start its components through the Service Manager
because nothing records which Environment it would start them from.

It was not a decision waiting on the owner. CR-2 had already licensed the edge
(`Project Manager → Environment Manager`) in prose; nobody had drawn it, and
`ModuleEdgeTests.PermittedEdges` had never been told about it either — a documentation gap
sitting next to the data gap it explained.

## What closed it

`ProjectEnvironmentAssigner` (`DevServer.Core.Modules.ProjectManager.Workflow`), a static
workflow in `ProjectRequirementVerifier`'s own shape: it reads a Project's stored
requirements, asks `IEnvironmentOperations.CanAssignAsync` — the same question T-304 already
answers, not a second definition of "would this work" — and on a compatible report persists
the reference. Nothing here decides compatibility a second time; the Environment Manager's
answer is the only one asked for.

**Storage:** migration 7 adds a nullable `EnvironmentId` column to `RegisteredProject`
(`ALTER TABLE`, not a side table — this is one value per Project, not a set, the way
requirements are). Nullable because a Project is registered before it is assigned an
Environment; `IProjectStore` gains `GetAssignedEnvironmentAsync`/`SetAssignedEnvironmentAsync`,
both reporting a Project that does not exist rather than answering "assigned to nothing" —
the same distinction `GetRequirementsAsync` already draws, for the same reason.

**The module edge:** `ProjectManagerModule` gains a second constructor dependency,
`IEnvironmentOperations`, and `ModuleEdgeTests.PermittedEdges["ProjectManager"]` gains
`"EnvironmentManager"` — not a new architectural decision, since CR-2's own text already
named this edge; it had simply never been drawn or checked. `IProjectOperations` gains
`AssignEnvironmentAsync`/`AssignedEnvironmentAsync`. A refused assignment — an incompatible
Environment — writes nothing: `ProjectEnvironmentIncompatible` is raised before the store is
ever reached, with the Environment's own `Unmet` list attached, in both shipped languages.

**Docs corrected in the same change, not after it** (Working Rule 5): `14` §6.1 now declares
two edges instead of one and a stale "while CR-3 is open" status-reporting rationale is
corrected to match the code (CR-3 has been answered since Wave 1); §6.10's activation
paragraph gets the same correction, and its own copy of the T-304 gap paragraph is struck
through and closed; §6.11's diagram, reproduced from the locked `02`, gains a second block
for the tenth module's edges with a note that the dictionary in `ModuleEdgeTests` — not the
picture — is what the build actually checks. `13` §5's Phase 3 preamble gets a dated note
that slice 3.4's "assign it to a Project" clause is now built, without a new slice number,
because it is that slice's own stated scope finishing rather than new work.

## Raised rather than worked around: CR-43

**Storing the reference is not the same as starting through it.** T-308's Project half —
start a Project's required components — needs, for each Package an assigned Environment
supplies, an `InstallationRecord` (the Version Manager's) and resolved configuration values
(the Configuration Manager's) to build the `ServiceSubject` that `IServiceOperations.StartAsync`
already accepts without complaint. `ServicesViewModel.ReadSubjectsAsync` proves the shape
works today — from the presentation layer, where both of those edges are already reachable.
The Project Manager has neither: `14` §6.11 grants it exactly three edges now (Package
Manager, Service Manager, and as of this change, Environment Manager), and none of the
three answers "what is this Package's installed root and configuration right now."

This was found, not invented, and it was raised rather than solved by reaching for whichever
edge was easiest to add. Three ways out, none free: grant the Project Manager two more
edges, which is the module `02` scoped tightest gaining the most connections in the graph;
grow the Package Manager one member that answers both facts together, so the existing edge
stays sufficient — the shape T-307's own `StatusAsync` edge already takes; or add a new
outward capability contract belonging to no module, Category A, the shape
`IDeclaredServiceSource` already uses to cross exactly this kind of boundary. Recommended:
the third, in the register — but it is the owner's call, and nothing here assumed an answer
to get the tests green.

## Two screens, so §5.3 rule 5's bar is actually met

A gap in `13` closed at the storage layer is not a capability slice done — rule 5 holds
capability slices to being reachable in the running application, and there was no Projects
or Environments screen for anything to be reached through. Built in the same pass, in the
established `PackagesView`/`ServicesView` shape (CommunityToolkit.Mvvm, design-system
tokens only, `{x:Static res:Strings.*}` for every word, no ViewModel referencing a WPF
type): `EnvironmentsView`/`EnvironmentsViewModel` (define an Environment, name what it
supplies from installed Packages, list and validate) and `ProjectsView`/`ProjectsViewModel`
(register or import over an existing directory, assign an Environment, verify required
Packages, remove with the same approve-before-delete path Packages already uses).

**This closes four rows, not one.** T-304 is the headline, but three slices that were
already fully built at the Core layer had simply never been given anywhere to be reached
from: T-302 (registration and import), T-307 (required-package verification), T-310
(removal without deleting user files). None of their underlying workflows changed — only
that a screen now calls them.

**One addition neither screen's Core contract already had: a folder picker.**
`IDialogService` gained `PickFolder`, realized with `Microsoft.Win32.OpenFolderDialog`
(never shown from a ViewModel `Confirm` — Project file deletion still goes through the
approval contract exactly as Packages' removal does; this is presentation-only, for the one
input `04` needs that nothing in this build could ask for before).

**Two Fakes joined `Support/`** for this layer's own tests, the same shape
`FakeServiceOperations` already is: `FakeProjectOperations` and `FakeEnvironmentOperations`
answer the way the real modules would, so a ViewModel test asserts what the screen does
with an answer rather than re-deriving the module's own rules (which `ProjectTests` and
`EnvironmentTests` already own). 16 new tests across both ViewModels.

**A Project's type is a free-text field, not a picker — deliberately.** CR-26 is still
open and no document fixes a catalog of types, so the Core's own manual-fallback answer
(`IdentifyTypeAsync` always refuses) is what the screen respects: a `ValueInput` validated
live against `ProjectType.TryCreate`, nothing invented on either side.

**No control existed for choosing one of several installed things from a list, so none was
invented that didn't already exist.** Both screens' "pick a Package and a version" and
"pick an Environment to assign" reuse `SelectionList` — the same catalog-picking pattern
Packages and Services already use — rather than a new `ComboBox` template the design system
has never needed before. The one place that pattern doesn't reach, a plain `CheckBox` for
"also delete the project's files," carries no design-system style yet; it is correct and
unstyled, the same gap `ScrollBar` was in before T-111.

## Read live, not only under the suite

Launched and driven end to end against the machine's **real** operational database, not a
double: an Environment was created supplying an actually-installed Package (Composer
2.10.2) and validated `Ready`; a Project was registered over a real directory; the
Environment was assigned to it and read back; `VerifyRequirementsAsync` answered correctly
for a Project with no requirements; the Project was removed and the list emptied correctly.
Both records were deleted afterward so nothing from this pass is left behind.

`request_access` could not resolve the running `DevServer.exe` — it has no Start Menu
registration for the tool to match against — so the drive was done through Windows UI
Automation instead: the live window's element tree walked and its controls invoked
directly. That is not a downgrade from a screenshot; it is the same tree a screen reader
would read, which is a stronger claim about what the words on screen actually are.

**One defect this found that the suite could not:** neither new view wired `Loaded` to run
`LoadCommand`, so both opened blank until refreshed by hand — `PackagesView` and `HomeView`
both do this and `ServicesView` does not, and the new screens had copied the wrong one.
Fixed before anything here was marked done, the same way the flake note under Wave 5
records that a suite proves what it was pointed at and nothing else.

## Still not done, and named

- **T-308's Project half is unbuilt**, now pointed at a named decision (CR-43) instead of
  an unnamed one — see above.
- **The Environment Manager's `Activate`/`Deactivate` still refuse**, for their own reason —
  the ordered-start-of-several-services question T-309 has always named — untouched by this
  work.
- **`VerifyRequirementsAsync` still checks a Project's requirements against the machine, not
  against its assigned Environment.** A fair reading while nothing starts a Project through
  one yet; worth revisiting once CR-43 is answered and T-308 exists to ask the question of.
- **T-303's screen half is narrower than the slice.** The Type field is reachable and
  works, but the screen never calls `IdentifyTypeAsync` and never shows its refusal — a
  user is never told automatic identification was tried and declined, only that they must
  type a type. T-303 stays 🟡.
- **T-305 and T-306 have no configuration editor on either screen.**
  `GetConfigurationAsync`/`ConfigureAsync` are built and tested at the Core layer and
  untouched by this pass; both rows stay 🟡.
- **The `CheckBox` role has no design-system style.** Functions correctly, themed only by
  whatever WPF's default template does on this surface — recorded rather than fixed, the
  same way `ScrollBar` was recorded before it was themed.

---

# 2026-08-07 — T-303's screen half closed, T-305 and T-306 built and reached, and a repeatable UI-only bug found doing it

**Files:** `ProjectsViewModel.cs`, `ProjectsView.xaml`, `PackagesViewModel.cs`,
`PackagesView.xaml`, `EnvironmentsViewModel.cs`, `FakeProjectOperations.cs`,
`ProjectsViewModelTests.cs`, `PackagesViewModelTests.cs`, `Strings.resx`/`Strings.ar.resx`/
`Strings.cs`, `15-TASK_BOARD.md`, `16-PROGRESS_LOG.md`

The three rows the previous entry named as "still not done" (T-303's screen half, T-305,
T-306) were the last buildable-without-an-owner-decision work in Wave 3 — everything else
left 🟡 waits on CR-3, CR-26 or CR-43, none of which this pass could answer for itself.

**T-303.** `ProjectsViewModel` gained an `IdentificationMessage` property and a
`partial void OnNewProjectLocationChanged` hook that calls `IdentifyTypeAsync` on every
change to the Location field, generation-counted so a slow answer for a location the user
already typed past never overwrites a newer one. Building the test against it found the
double had quietly drifted from the module it doubles: `FakeProjectOperations.
IdentifyTypeAsync` set `RequiresManualSelection = true` with no `Problem` attached, but the
real `ProjectTypeIdentifier.Unavailable()` always attaches one — that `Problem` is the only
thing that gives the presentation layer a reason to show. A test against the old double
would have passed while asserting something the real module does not do, exactly the
divergence this codebase's own doc comments warn against. Fixed the double, rewrote the
assertion against `ProblemText.Describe(Problem.Warning(...))` rather than the bare flag.

**T-305 and T-306.** Both are the same shape, one per screen: `ProjectsView` gained a
Configuration section reading and writing a Project's `ProjectConfiguration` (load on
selection, add/remove staged values, save via `ConfigureAsync`); `PackagesView` gained the
same beside the selected installed version, reading and writing a Package's
`PackageConfiguration` via `IPackageConfigurationStore` — read-modify-write, so saving one
value never clobbers `DeclarationRevision` or a value the screen didn't touch. Neither
reused a name the other invented; both reused `ConfigurationValueItem`, the one record
already carrying `Key`/`Value` for this shape. `FakeProjectOperations.GetConfigurationAsync`/
`ConfigureAsync` had been stateless stubs since before this pass (always returned empty) —
the four new tests against them failed until a real backing dictionary was added, another
double that had drifted, caught the same way T-303's was.

## What the suite could not find, and did

Both screens' Save command — `SaveProjectConfigurationCommand`,
`SavePackageConfigurationCommand` — read `IsLoading`, `IsBusy` and the current selection to
decide whether it could run, and neither `[ObservableProperty]` backing those had
`[NotifyCanExecuteChangedFor]` naming the Save command. Every unit test still passed: a test
calls `SaveProjectConfigurationCommand.ExecuteAsync(null)` directly on the command object,
which runs the method regardless of whether WPF would ever have let a click through. Only
driving the actual running window found it — `Invoke()` through Windows UI Automation threw
`ElementNotEnabledException` on a button a screenshot would have shown as present and
readable. Fixed on both, and the same class of gap — an `ObservableCollection` mutation
(Add/Remove/Clear) not notifying a command that reads the collection directly, since
`ObservableCollection` raises no property-changed event a `[NotifyCanExecuteChangedFor]`
could subscribe to — was checked for and closed on `AddProjectConfigurationValueCommand`,
`AddPackageConfigurationValueCommand`, and (found unrelated to this pass, fixed as a
precaution rather than left) `AddSupplyCommand` on the Environments screen, which has read
`PendingSupplies` the same way since T-304.

**This is the second time in two sessions this exact bug class has been the only thing a
live run found that the suite did not** — T-304's entry above found the missing `Loaded`
wiring the same way. Neither class of defect is reachable from a ViewModel test that calls
a command's method directly rather than asking whether WPF's own gate would have allowed
it. Recorded here rather than left as two isolated fixes, because a third instance next
session would not be a coincidence.

## A concurrent session, and why nothing below is touched

Between building this and verifying it, `git status` surfaced extensive changes never made
in this line of work — a tray icon (`ITrayIconService`, `TrayIconService`, `Services/
Interop/`), a service-health watcher (`IServiceHealthWatcher`, `ServiceHealthWatcher`), and
`ChildProcessSupervisor.cs` mid-edit under its own, differently-scoped CR-43 (about
`ConsoleSignal.TryEnsureConsole` blocking in Session 0 — a numbering collision with the
CR-43 this line of work raised on 2026-08-06, about which module resolves a Project's
Packages into startable services; both stand, unmerged, and the collision itself is a loose
end for whoever reconciles the two). A scoped test build failed with `CS2012: cannot open
DevServer.dll for writing... locked by '.NET Host'` — direct evidence of a second live
build. Work paused rather than risk a `taskkill` against someone else's running instance or
a race on shared `obj`/`bin` output; resumed once the lock cleared and a full
`dotnet build --no-incremental` came back 0 warnings/0 errors with every file from that
other session compiling cleanly alongside this one.

## Read live, not only under the suite

`dotnet build --no-incremental`: 0 warnings, 0 errors, all seven projects including the
concurrent session's own changes. `dotnet test`: **1341 → 1365 passing, 0 failed** (24 new,
across T-303, T-305 and T-306's tests together).

T-303 and T-305 were confirmed live in the previous pass (Environment assignment, a stored
`port = 3307` value read back correctly). T-306 had not been — repeatedly interrupted by the
concurrent-session instability above. Confirmed this session: `DevServer.exe` launched,
driven through Windows UI Automation to the Packages screen, Composer 2.10.2 selected, a
`cache-dir` value typed and added (`Add` went from disabled to enabled the moment both
fields held text, matching `CanAddPackageConfigurationValueCommand`), `Save configuration`
invoked without throwing, and the write confirmed independently by reading
`devserver.config.json` in Composer's installed root off disk — `cache-dir` present,
`declarationRevision` unchanged from what was already there. A background health check then
logged `Configuration for composer 2.10.2 is absent from its versioned root`, which is the
correct read-failure report and not a bug — the file had just been deleted as this pass's
own cleanup, and the log line proves the read path reports absence rather than staying
silent about it. The file was removed and the application closed gracefully
(`DevServer exiting with code 0`) so nothing from this pass is left in the machine's real
package installation.

## Still not done, and named

- **T-303 stays 🟡.** The screen half is closed; CR-26 itself — a marker and a catalog for
  automatic identification — is still nobody's decision to have made yet.
- **T-308's Project half is still unbuilt, on CR-43** — now two CR-43s exist, unreconciled;
  see above.
- **The CR-43 numbering collision itself is unresolved** — a defect in `14` §21's own
  bookkeeping, not in either line of work that triggered it.
- **The `CheckBox` role still has no design-system style**, unchanged from the prior entry.


---

# 2026-08-09 — Wave 4 closed; Wave 5's Diagnostics screen built, closing T-501's UI half and T-503; CR-44 raised

**Files:** `PackagesViewModel.cs`, `PackagesView.xaml`, `FakeRepositoryOperations.cs`,
`HealthManagerModule.cs`, `UnavailableServiceRule.cs` (new), `ProblemCodes.cs`,
`HealthManagerTests.cs`, `FakeHealthMonitor.cs`, `DiagnosticsViewModel.cs` (new),
`DiagnosticsView.xaml`/`.xaml.cs` (new), `DiagnosticText.cs` (new),
`FakeRepairOperations.cs` (new), `DiagnosticsViewModelTests.cs` (new), `ShellViewModel.cs`,
`ShellWindow.xaml`, `PresentationServiceRegistration.cs`, `Strings.resx`/`Strings.ar.resx`/
`Strings.cs`, `14-SOLUTION_ARCHITECTURE.md`, `15-TASK_BOARD.md`, `16-PROGRESS_LOG.md`

Asked what remained in the plan, the honest inventory was: two waves (4 and 5, eight
task-board rows total) with no gate of their own — the same buildable-without-a-decision
shape as the previous session's T-303/T-305/T-306, just never looked at because Wave 3 sat
in front of them. This session's genuine surprise was how little of that inventory turned
out to be missing code, and how much of it turned out to be a board that had stopped
matching the repository weeks earlier.

## The board was wrong about four rows before anything was built

Read against the running application rather than carried forward (Rule 7), all before
writing a line of new code:

- **T-403, T-404, T-405** (Wave 4) were already fully built and reachable. T-403 in
  particular had been closed as a side effect of building the Packages screen and simply
  never credited — `VersionsAsync` feeds a selectable version list that `InstallAsync`
  already consumes. The Wave 4 narrative claiming "complete — 5 of 5" was itself wrong: it
  described closing two rows and named only T-404 and T-405, leaving T-402 and T-403 never
  mentioned again while the table kept all four at 🟡.
- **T-502** (Wave 5) was already closed. `git blame` puts `DiagnosticsRetention.Default`
  (1000 runs) and the `App.xaml.cs` call to `PruneDiagnosticsHistoryAsync` in the *same
  commit* as the board text claiming neither existed — a claim that was false the day it
  was written and stood uncorrected for a week.
- **T-503** carried an outright illegitimate ✅. `IRepairOperations` was real, tested (18
  cases against all five properties of `07`/`14` §13), and completely unreachable — zero
  references anywhere in `DevServer.App`. The same Kind-C violation T-304 was caught in one
  wave earlier, this time self-inflicted rather than found by a live run.

All four corrected in place with the board's own strikethrough convention rather than
silently rewritten, per Working Rule 7.

## What was actually missing, and what it cost to close

**T-402 (search).** `SearchAsync` was called from two ViewModels, both with
`new SearchRequest()` — the "list everything" default riding on the same method as real
search, which had no path a user could reach at all. Added a `SearchTerm` property to
`PackagesViewModel`, an explicit Search button and text box (not live-as-you-type — every
other read on this screen is a deliberate action, and this is not the screen to be the one
exception), and fixed `FakeRepositoryOperations.SearchAsync`, which had been ignoring
`Term`/`Type` entirely — a double that would have let a test asserting the term narrows the
list pass against a screen that never actually narrowed anything.

**T-501's `UnavailableService` category.** The research here mattered more than the code:
`02`/`14` §6.7 named the Health Manager's edge into the Service Manager **from the start**,
alongside Configuration Manager and Package Manager — it had simply never been drawn
(Rule 8), exactly the shape T-304's Environment Manager edge was in before that session drew
it. Zero CR needed. `UnavailableServiceRule` reads the batch `IServiceOperations.StatusAsync`
— the same two booleans `ServiceHealthWatcher` (the tray icon, built in the concurrent
session) already trusts, `TerminatedUnexpectedly` and `RequirementNotRunning` on a
*running* service — and stays silent about a declared service that is simply not running,
because CR-16 makes that the ordinary state of nearly every installation rather than a
fault. `MissingProjectDependency` is the opposite case: genuinely no edge, in the diagram or
in `ModuleEdgeTests`. **CR-44** raised rather than worked around, recommending the same
narrow read-only edge shape just proven out for Service Manager.

**T-501's "show findings" and T-503's reachability, closed together, one screen.**
`DiagnosticsViewModel`/`DiagnosticsView`: runs on navigation rather than behind a manual
load (detection changes nothing, per `IHealthMonitor`'s own contract — the one screen in
this application with nothing to withhold), lists findings and what could not be assessed,
and offers a Repair button wherever `DiagnosticFinding.Repair` is not null. Repair resolves
through `IPackageOperationPlanner` exactly the way `PackagesViewModel`'s own repair button
does (Rule 3): the installation's *current* configuration is read and passed as
`SuppliedValues` for a `RepairInstallation` — a repair preserves what is already configured
rather than asking again — and a `ResetPackageConfiguration` is refused cleanly, before
approval and before anything is touched, when the declaration needs a value this screen has
no form to collect (the same CR-29(b) refusal shape the Packages screen already uses, not a
new invention). Every run — including the Repair Manager's own verification pass — is
recorded through `IDiagnosticsHistory`, and a "recent runs" list reads it back, which is
what actually closes T-502's "reviewable after the fact" half rather than only the pruning
mechanism closing it.

## What the live run found that the suite did not — again, and caught earlier this time

The first version of `RepairAsync` refreshed the list after a repair by calling the public
`RunCommand`, which clears `StatusMessage` unconditionally at its own top — silently erasing
"Repaired, and confirmed by checking again" the instant the refresh it triggers completes.
**A unit test caught this one before the live pass did** — the first time in this project
that this exact class of screen-only defect was caught by the suite rather than only by
driving the running window (T-304, T-305/T-306 and T-306 again were each found live and
never here). Fixed by splitting the shared work into a private `RefreshAsync` that
`RunAsync` wraps and `RepairAsync` calls directly, leaving `StatusMessage` alone unless the
refreshed run itself reports a problem.

## Read live, not only under the suite

`dotnet build --no-incremental`: 0 warnings, 0 errors. `dotnet test`: **1365 → 1382
passing** (one unrelated pre-existing flake in `ServiceHealthWatcherTests`, confirmed by
re-running it alone — 8/8 green — nothing this session touched).

Launched, navigated to the new Diagnostics screen via Windows UI Automation, and it found a
**genuine** problem on the machine: Composer's configuration had gone missing since the
previous session's own cleanup — `InvalidConfiguration` /
`DiagnosticConfigurationUnreadable`, Error, `ResetPackageConfiguration` offered. Repair
clicked; the log shows the real chain end to end: `Approval for ConfigurationReset on
composer with 2 effects: Approved` → `Configuration for composer 2.10.2 written` → a
single-category verification run finding nothing → `Repair of composer resolved
DiagnosticConfigurationUnreadable` → the screen's own full refresh, 0 findings, 1 category
not assessed (`MissingProjectDependency`, exactly CR-44's remaining gap, nothing else) —
confirmed independently by reading `devserver.config.json` off disk: declared defaults,
correct `declarationRevision`. Both runs recorded to history. T-402's search box was
verified the same way: typed "git", clicked Search, the catalog narrowed to exactly `Git`,
cleared afterward. This repair left the machine in a *better* state than before this pass
started — the missing file was real damage from the prior session's own cleanup step, not
something manufactured to test with — so no cleanup was needed afterward for once.

## Still not done, and named

- **T-501 stays 🟡, for exactly one reason now.** `MissingProjectDependency` is
  `NotAssessed` until **CR-44** grants the edge; everything else about the category is
  built and shown.
- **T-303 stays 🟡** (CR-26, unchanged) and **T-308's Project half stays unbuilt** (CR-43,
  unchanged, including the still-unreconciled numbering collision) — both carried forward
  from the prior entry.
- **Wave 4 and Wave 5 are otherwise fully closed** — 5/5 and 2/3 (the third gated on
  CR-44), the first waves in this project to reach that state.


---

# 2026-08-09 — Wave 2 closed: T-208's Discover wired, T-210's dependency check wired; CR-45 raised

**Files:** `IPackageOperationPlanner.cs`, `DeclaredOperationPlanner.cs`, `PackagesViewModel.cs`,
`PackagesView.xaml`, `IDeclaredDependencySource.cs` (new), `DeclaredDependencySource.cs` (new),
`IPackageOperations.cs`, `PackageManagerModule.cs`, `ProblemCodes.cs`, `Strings.resx`/
`Strings.ar.resx`/`Strings.cs`, `PackagesViewModelTests.cs`, `DeclaredDependencySourceTests.cs`
(new), `FakeDeclaredDependencySource.cs` (new), `OperationPlanningTests.cs`,
`14-SOLUTION_ARCHITECTURE.md`, `15-TASK_BOARD.md`, `16-PROGRESS_LOG.md`

The same pattern the last two entries already named repeated itself once more: reading Wave 2
against the running code before writing anything found the board already wrong about four of
its seven rows — T-209, T-211, T-212 and T-214 were fully built and reachable, corrected in
place in the prior pass (Rule 7). What was genuinely left was T-208 (Discover) and T-210
(pre-install dependency check), plus T-213's stale doc comment, closed across this pass and the
one before it.

## T-208 — Discover

`IPackageOperationPlanner.PlanDiscovery` and `DeclaredOperationPlanner`'s implementation existed
from an earlier slice but were never wired to anything a user could reach. Added a Discover
command to `PackagesViewModel`, a button on `PackagesView.xaml` enabled exactly when nothing is
selected (mirroring the existing enablement pattern the screen already uses for Install), and
routed its result through the same `PlanResult` → approval → apply pipeline every other
operation on this screen already uses — no new pipeline invented for the one command that
happened to be missing.

**What Discover cannot honestly do.** A discovered installation is a read: `Root`,
`ExecutablePath`, `Source`, an optional `Version` — not the `InstallationRecord` this
application would need to *manage* what it found (`DeclarationRevision`, `InstalledAt`,
`CreatedPaths`). Making the find "stick" would mean inventing those three facts about
something this application did not do, which is exactly what `InstallationRecord`'s own doc
comment calls out as the bounded exception it is not meant to be stretched to cover. **CR-45**
raised rather than worked around: discovery stays a pure, honest, read-only query; a user who
wants a find adopted runs Install or Repair deliberately, which already produces a real record.
Not blocking — Discover is a complete answer either way the owner decides it.

## T-210 — dependency check before approval

`IDeclaredDependencySource` (new, Category A, the same shape `IDeclaredRequirementSource` and
`IDeclaredValueSource` already establish per `14` §5.6) projects `dependsOn`/`incompatibleWith`
off a Package's own declaration. `IPackageOperations.VerifyOwnDependenciesAsync` wires it into
`PackageManagerModule`, and `PackagesViewModel.InstallAsync` calls it before an install reaches
approval — refusing early, with the specific missing or conflicting Package named, rather than
letting an install proceed only to fail later inside the service it depends on. Verified against
the declarations this build actually ships (`DeclaredDependencySourceTests`, driven from the real
catalog the same way `OperationPlanningTests` already is), not a hand-built sample.

## The one test the new coverage broke, and what it was actually testing

`Nothing_can_be_selected_and_discovery_is_not_offered` failed against a single-Package catalog —
not a regression in the new code. `ApplyChoicesAsync`/`Publish` (`PackagesViewModel.cs`) both
auto-select the sole row on a load with exactly one Package, `Packages.FirstOrDefault(row =>
row.PackageId == previous) ?? Packages.FirstOrDefault()` — legitimate, pre-existing UX,
unrelated to Discover. The test's premise was wrong, not the ViewModel: rewritten against an
empty catalog, the actual "nothing to select" case, with an explicit `Assert.Null(SelectedPackage)`.

## Read live, not only under the suite

`dotnet build --no-incremental`: 0 warnings, 0 errors. `dotnet test`: **1408/1408 passing**, no
skips. Live UI-Automation verification against the running `DevServer.exe` was not performed
this pass — `computer-use` access was requested and denied earlier in this session, a standing
limitation reported here rather than a live pass fabricated to close the row.

## Still not done, and named

- **CR-45 stays open**, not blocking — discovery's read-only shape is already a complete
  answer; the CR records the option for the owner to accept or reject formally.
- **Wave 2 is now 15 of 15** on the board's own count. Live UI-Automation confirmation of
  T-208/T-210 specifically (as opposed to the build+test evidence above) remains outstanding
  for the same `computer-use` reason named in the entry above — carried forward, not silently
  dropped.
- **T-303 stays 🟡** (CR-26) and **T-308's Project half stays unbuilt** (CR-43) — both
  unchanged, carried forward from prior entries.
- The Wave-0 CR narrative's stale prose (counts and "answered and built" claims that
  contradict the CR register table beneath them) was found but left uncorrected here — flagged
  for a separate pass rather than folded into this one's scope.

---

# 2026-08-13 — the stale-pointer pass: a withdrawal reversed, and CR-46 raised

**No behaviour changed today.** Every edit below moves a document, a comment or an identifier
onto the code that was already there. That is the whole of the work, and it is worth an entry
because the defect it corrects is the one this project is most exposed to: a **status that
points at something answered**, which is worse than a status pointing at nothing, since a reader
follows the pointer, finds a closed decision, and cannot tell whether the row is stale or the
answer is.

## The withdrawal that was itself the error

The previous entry closed by flagging the Wave-0 CR narrative's "stale prose … for a separate
pass". This is that pass, and the finding is the opposite of the one that was expected.

Commit `0077dde` had met a conflict — a narrative saying **CR-36, CR-37, CR-39 and CR-42 were
answered and built on 2026-08-02**, and four register rows in `15` still reading *"not blocking
— raised"* — and resolved it by rewriting the narrative to match the rows, restoring the counts
to `30 answered / 10 open`. **It reconciled downward, and the rows were the stale side.** Three
independent records say so and the code is the fourth:

- `14` §21 marks all four **ANSWERED by the owner 2026-08-02** — and §21's own stated convention
  is that the register table *retains each request's original wording* and answers are **never
  restated in the table**, so a row that still reads as raised is not evidence of anything.
- `16`'s entry of that date logs the build at **`1288 → 1313 passing`**.
- The answers are on disk: `JobObject.cs` (CR-37's `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`),
  `InstallRootAccess.cs` (CR-36), `defineService`'s `environment` map in `php.json` (CR-42),
  `DeclaredRuntimeAddressSource.cs` (CR-39).

Corrected in the direction the code supports: the four rows are now ✅ in the board's own
*"Original request follows. ⬜ **Was:** …"* convention, the Status Summary is back to **34
answered**, and the paragraph explaining it now says plainly that the withdrawal was the error
rather than leaving a future reader to re-derive it. The same commit's **CR-31 reclassification
was checked independently and is correct** — it stays.

`14` §21's own **"Answered so far"** list was stale in the same direction and had been for
longer: it omitted **CR-32, CR-33, CR-36, CR-37, CR-39, CR-41 and CR-42**, all answered in the
sections above it. Since the convention makes that list the *only* index of what is settled, it
was reading 27 where the truth is 34. Fixed, with a sentence stating the convention explicitly
so the next reader does not have to infer it from a row's appearance.

## CR-46: the gap that had been standing under an answered request's number

**T-309's Gate column read `CR-2 ✅, **CR-3**` — and CR-3 was answered on 2026-08-01.** The
refusal it explains is *correct*; `IEnvironmentOperations.ActivateAsync` and `DeactivateAsync`
still return `environment.activation_unavailable`, and they should. But the reason on the board
had been wrong for twelve days, and the Wave 3 preamble was worse: *"CR-3 remains the wide one …
four rows below wait on it"*, in a wave whose own T-308 row has read `CR-3 ✅` the whole time.

The contract's remarks had **already** been corrected to the true reason and simply had no
number to cite. It is now **CR-46**: an Environment supplies *several* Packages
(`DevelopmentEnvironment.Supplies`), so activation is an ordered start of several services, and
nothing states **the order** (`SuppliedPackage` carries no rank), **what is reported when the
third of four fails** — `05`'s five states are closed and none of them says "partly running" —
or **whether the two that started are stopped again**. Raised, not answered: choosing any of the
three here would be Rule 10's *added on assumption*, in the module least able to report what it
had done.

**CR-46 is not CR-43 in different words**, and the register says so in both places. CR-43 asks
*which module may obtain* the `InstallationRecord` and configuration a `ServiceSubject` needs;
CR-46 asks *what the workflow does with them*. Answering either alone leaves T-309 unbuildable.

Renamed with it, so no identifier outlives its reason: `RefuseWhileCR3IsOpen` →
`RefuseWhileCR46IsOpen`, `Activation_is_refused_while_CR3_is_open` →
`…_while_CR46_is_open`, the `ProblemCodes.EnvironmentActivationUnavailable` doc comment (which
still argued that "whether a service is a child process … is undecided" — decided, by CR-3), and
`ProjectStatus`'s three *"Unreachable while CR-3 is open"* remarks, now naming CR-43 and CR-46.

## One more row correcting itself

**CR-43's board mark was ⬜ "not blocking" while its own final sentence read "Gates T-308's
Project half"** and `14` §21's blocking column read *"Yes — Phase 3 (slice 3.8, Project half)"*.
A row cannot gate a slice and block nothing. Marked ⛔ with the contradiction recorded inline;
Wave 0 is now **seven blocking and five not**, of **46**.

## Read live, not only under the suite

`dotnet build --no-incremental`: **0 warnings, 0 errors**. `dotnet test`: **1408/1408 passing**,
no skips — unchanged from the previous entry, which is the expected result when a pass renames
identifiers and edits prose and nothing else. Live UI verification was not performed and is not
claimed: nothing user-visible changed.

## Still not done, and named

- **CR-46 is open and blocking**, and so are CR-43, CR-8, CR-21, CR-26, CR-31 and CR-44. T-309
  and T-308's Project half remain 🟡 for reasons that are now correctly numbered — which is the
  only thing this pass improved about them.
- **CR-38 remains the one *invented* value still open** — no other not-blocking decision is a
  default an implementation chose in a document's silence.
- The live UI-Automation confirmation carried forward from the previous two entries
  (`computer-use` access denied) is **still outstanding**, carried forward again rather than
  quietly dropped.

# 2026-08-13 — CR-43 and CR-46 answered by the owner, and a four-day-old numbering collision closed

## What the owner decided

Both of Wave 3's blocking decisions were answered in one sitting, and the answers are recorded
in `14` §21 above the register, where §21's own convention puts them.

**CR-43 — which module resolves a Project's supplied Packages into startable services.** The
third option, the one the request recommended: a **Category A capability contract belonging to
no module**, `IProjectServiceResolver`, in the shape `IDeclaredServiceSource` already uses.
`ModuleEdgeTests.PermittedEdges["ProjectManager"]` therefore stays at its three entries and
§6.11 gains no line. The two rejected options were rejected for what they cost — two more edges
turns the module `02` scoped narrowest into one of the widest, and a Package Manager member
resolving both facts at once puts Configuration Manager knowledge inside the Package Manager in
order to avoid drawing a line on a diagram.

**CR-46 — what activating an Environment actually means.** Answered in three parts.

1. **Order is derived, not declared.** Topological over the declared dependencies
   `IDeclaredDependencySource` already reports — built for T-210 and already in use for the
   pre-approval dependency check — with the Environment's own `Supplies` order settling ties.
   `SuppliedPackage` gains no rank field: a number a user maintains goes stale the moment a
   declaration changes, and lets a user state an order the declarations contradict.
   Deactivation is the reverse of the same order.
2. **A failure is contained to its dependency closure.** The failing service and everything
   that depends on it stop; everything independent of it starts and stays started. This was
   the owner's own formulation, not one of the three options offered — and it is the better
   answer. A full rollback discards correct work at the moment the user least wants their
   machine churned; a blind continue starts a web server against a database that is not there.
3. **A partly activated Environment reports `Stopped`** — and this part needed no decision at
   all, which is the next section.

## The question I was about to raise, and why I did not

Part 3 looked like it needed a fourth decision. `05`'s five states are closed —
`Invalid · Incomplete · Ready · Running · Stopped` — and `Running` means *every* service is
running while `Stopped` means *none* is, so a contained failure appeared to leave the
Environment in a condition the model cannot name.

It does not. `EnvironmentValidator.Observe` already decides that case, deliberately, with the
reasoning written beside it: a partial observation reports **`Stopped`**, because that is *"the
answer whose next action (activate) is the right one"*, and because reporting `Ready` would
make "looked, and it is half up" indistinguishable from "nobody looked". So the owner's answer
produces no unnameable state, and activating again is exactly the right next step — it retries
what failed and leaves what is already running alone.

**Recorded because the near-miss is the lesson**, not the outcome: the concern was real enough
to stop on, and what dissolved it was reading the derivation rather than reasoning from the
enumeration's doc comment. The five-state list says nothing about partial observations; the
function that consumes it says everything.

## The collision: two requests, one number, four days apart

`14` §21 held a **CR-43** raised 2026-08-06 (which module resolves a Project's Packages) and,
above the register, a section headed **CR-43** describing something entirely different — the
Session 0 service-host defect found 2026-08-02 in a concurrent line of work. `16` recorded the
clash the day it appeared and left it explicitly as *"a loose end for whoever reconciles the
two"*. Answering CR-43 without resolving it would have written a decision against an ambiguous
number.

**The Session 0 defect moved, and is now CR-47.** Three independent facts pointed the same way:
the register table held the 2026-08-06 request and never held the other; `15`, `ProjectStatus`
and §6.10 all cite the 2026-08-06 request *by number*; and it is the one being answered, so
moving it would invalidate a decision at the moment it was made. CR-47 gained the register row
it never had, marked answered — the recommended option was taken and **built**, confirmed by
reading `ChildProcessSupervisor` rather than recalling it: `ConsoleAllocationTimeout` is three
seconds, the allocation runs on a pooled thread and is abandoned at the bound, and the stop
relay degrades to the CR-37 Job Object's termination. Three `CR-43` references in that file
were renumbered.

**The register total went 46 → 47 without a question being asked.** A request that always
existed is now counted. Answered went 34 → 37 (CR-43, CR-46, CR-47); blocking went 7 → 5.

## Stale pointers this pass found in code, not in documents

Answering a request makes every sentence calling it *open* wrong, and four places said so:

- `ProjectStatus.cs` still explained its three unreachable members with *"whether a service is
  a child process this application owns or a registered Windows service is **CR-3**, still
  open"* — CR-3 was answered on 2026-08-01, twelve days earlier. Rewritten to what is actually
  true: the members are unreachable because nothing in this build starts a Project's services,
  and the reason is now code nobody has written rather than a question nobody has answered.
- `EnvironmentManagerModule.RefuseWhileCR46IsOpen` → **`RefuseUntilCR46IsBuilt`**, with the
  owner's three-part answer recorded on it. Renamed once, and the remark says plainly that it
  will be deleted rather than reworded again.
- `ProblemCodes.EnvironmentActivationUnavailable` carried the same "is open" claim.
- `EnvironmentTests.Activation_is_refused_while_CR46_is_open` →
  `Activation_is_refused_until_CR46_is_built`.

`IProjectOperations` was the one that had it right — its "two edges out" paragraph now records
that CR-43's answer is precisely that the list never grows.

## What is still not done, and named

**Nothing was built for either answer, and no row turned green.** T-308's Project half and T-309
are **no longer blocked on a decision — they are unbuilt**, which is a different mark and a
different kind of work; both stay 🟡. `ActivateAsync` still returns
`environment.activation_unavailable` and the test asserting it still passes; no
`IProjectServiceResolver` exists. What remains is the contract and its implementation, the
topological ordering, the containment, the deactivation counterpart, and the UI reachability
`13` §5.3 rule 5 requires before either slice can be called done.

The live UI-Automation confirmation carried forward from the previous three entries
(`computer-use` access denied) is **still outstanding**, carried forward again rather than
quietly dropped.

# 2026-08-13 (second entry) — both answers built, and Wave 3 closed

The entry above ends *"Nothing was built for either answer, and no row turned green."* This one
is the other half of the same day: **T-308's Project half and T-309 are now ✅**, built in the
order the owner's answers had to be built in — the contract, its implementation and its
registration; the topological order; the containment; the deactivation counterpart; then the UI
reachability `13` §5.3 rule 5 requires before either could be called done.

## Two capability contracts, and no new module edge

CR-43's answer said the permitted-edge list never grows, so nothing here grows it.
**`IProjectServiceResolver`** (`Core/Abstractions`) turns a Project's supplied Packages into the
`ServiceSubject`s a start needs — the `InstallationRecord` from the Version Manager and the
resolved values from the Configuration Manager — and belongs to no module, exactly as
`IDeclaredServiceSource` does. **`ISuppliedServiceControl`** is the second, for the verb itself:
start, stop, and *is it running*.

`ModuleEdgeTests.PermittedEdges["ProjectManager"]` is unchanged at its three entries, and §6.11
gained no line. That is not an accident of implementation — it is the decision, and the
conformance test is what holds it.

**Both readings are one type.** `ServiceOutcome` reads a `ServiceReport` into an
`OperationResult` once, for the Project half and the Environment half alike. Two readings would
look, to a user, like an Environment that activates cleanly and a Project that will not start
over the same three services.

## The order is derived, and it is public

**`StartOrder`** (`Core/Domain`) is a topological sort over what `IDeclaredDependencySource`
already reports — built for T-210's pre-approval check, reused rather than re-derived — with the
Environment's own `Supplies` order settling ties, and the reverse of the same order used to stop.
`SuppliedPackage` gained no rank field, per the answer's own reasoning.

It is public and directly tested (`Domain/StartOrderTests.cs`, twelve cases) because the order is
the part a reader most needs to be able to check: a cycle, a dependency on something the
Environment does not supply, and a tie are three different situations and each has one right
answer.

## Containment, and the fifth outcome nobody had a word for

`ServiceSweep` implements CR-46(b): the failing service and everything that depends on it stop;
everything independent of it starts and stays started.

Writing it surfaced **a defect in the reporting, not in the walking**. A dependent that is taken
back down is a *warning* — the caller arranged it. But a take-down that is **refused** is the
opposite fact, and the first version reported it as reversed anyway. That would have told the
user a service is down while it is running against a dependency that never came up — the one
state in the whole sweep that nothing else corrects, and the one they most need named.

So the outcome has five lists rather than four. **`Stranded`** is separate from `Reversed`
because they are opposite answers to the same attempt, and separate from `Failed` because
nothing about that member's own *start* went wrong. It is reported as an **error**, with its own
codes in both languages — `environment.activation_stranded` and `project.service_stranded` — and
`ProjectServiceStopped`'s remarks were corrected along with it, because they had documented the
bug as the intent (*"reported whether or not the stop itself succeeded"*).

A stop sweep returns `Stranded = []` and says why in a comment: it attempts every member, so
nothing is contained and a refusal there is simply failed.

## What the screens do with a partial result

`ProblemText` says what went wrong; it cannot say that four of six services are running and two
are not. **`OperationText`** (new, `App/Presentation`) does, and names the Packages — `17` §3.1
keeps identifiers out of prose *about a Package*, and this is not that: it is the list of which
ones the user must now attend to.

The Environments screen gained **Activate** and **Deactivate**; the Projects screen's Start, Stop
and Restart now reach the real module. **An Environment reads as running only when the machine
says its supplies are** — the screen asks `IsRunningAsync` per supply and hands the answers to
`StatusAsync` as `EnvironmentStatusRequest.ServiceStates`, which is what that member was always
for and why this needs no Service Manager edge either. **A supply whose state cannot be read is
left out rather than counted as stopped**: "nothing observed" and "observed to be stopped" are
different answers and only one of them would be true.

## A second defect, found by a test that could not be written

Both `ControlAsync` methods restored their status message after reloading, unconditionally. A
control that succeeded therefore wrote an *empty* message over whatever the reload had reported
— so a refresh that failed after a successful start left the user reading a stale list that
looked freshly confirmed. Now the restore happens only when the control had something to say.

It was found because a screen test could not be arranged, not because anything failed: four
behaviours had no way to be set up in the doubles, and closing that gap is what exposed it.
`FakeEnvironmentOperations` now records every `StatusRequest` and derives Running/Stopped from
the states it was handed when no report is arranged — so a test can tell an *observation* from a
remembered flag. `FakeSuppliedServiceControl` gained `Unreadable`, `FakeProjectOperations` gained
`StopRefusal`, and a refused stop is now asserted to keep the row reading as running, which is
CR-34 consequence 4 in one test.

## Read live, not only under the suite

`dotnet build --no-incremental`: **0 warnings, 0 errors**. `dotnet test`: **1477/1477 passing**,
no skips — **69 more than the 1408** the previous entries reported, across `StartOrder`, the two
capability suites, the module halves, and the two screens.

**One test failed twice during this pass and it is recorded rather than averaged away.**
`EnvironmentProbeTests.A_probe_that_exceeds_its_timeout_is_reported_not_thrown` failed with
`UnauthorizedAccessException: Access to the path 'tool.exe' is denied` on two consecutive full
runs, then passed. The sequence was: pass, pass, **fail, fail**, pass — and the two failures fell
inside a window where the same `--no-incremental` build went from **11 seconds to 8m50s** and the
same suite from **22 seconds to 4m27s**, a roughly twelvefold slowdown with nothing in the
solution changed but Markdown. Run in isolation immediately afterwards the file's nineteen tests
passed three times for three, in two to four seconds each.

**What it is.** `CopyRunnableTool` copies a real `System32` executable into a fresh temporary
directory and the probe then runs it. The denial is on the *copy*, into a directory created
moments earlier by the same test, so it is not a leftover lock from a previous run — it is
something outside this process holding a newly written `.exe`, which is what a real-time scanner
does and what the concurrent slowdown independently points at.

**Why it is written down anyway.** It is **Working Rule 12's exact shape** — machine state
deciding a test outcome — in a suite that reaches the real filesystem and launches a real
process. Nothing in this pass touched `Discovery` or the probe, so it is neither caused by nor
evidence about the work above; the honest statement is that this test is not hermetic, has now
been seen to fail for a reason that has nothing to do with the behaviour it asserts, and has not
been fixed. Reporting five runs as "1477 passing" without this paragraph would be reporting the
runs that agreed with the conclusion.

**Fixed 2026-08-14, and what that word is worth here.** `CopyRunnableTool` is gone. A
`RunnableTools` class fixture now copies each distinct `System32` component **once for the whole
class** — two copies a run instead of eight, so six of the eight chances to meet a scanner
holding a newly written `.exe` no longer exist — and the one remaining copy retries five times
with a growing backoff, failing with *"This machine refused to place ping.exe…"* rather than
surfacing a raw exception that reads like a defect in the probe. **What repeats is arrangement,
never an assertion:** each test still runs the probe once and reads its answer once, so nothing
here can turn failing behaviour into a passing test. The class doc's claim that nothing depends
on the machine was corrected rather than left standing. Build `--no-incremental`: **0 warnings,
0 errors**; suite **1477/1477**, no skips, and the count is unchanged because no test was added
or removed. **One green run does not prove an intermittent failure gone** — the honest claim is
narrower: the step that failed now happens a quarter as often and says whose fault it is when it
does. It ran green inside the same slow window that produced the failures (the build still took
7m27s), which is evidence, not proof.

## What is still not done, and named

- **CR-48 raised, not answered.** CR-24 permits several Projects to share one Environment, so
  stopping one Project can take another's runtime down with it. Today Stop stops them plainly,
  which is `08` Workflow 5's honest reading and what CR-4 already does at exit. Not blocking, not
  a regression, and recorded rather than assumed either way.
- **`ServiceSweep` does not observe the cancellation token.** It forwards it to the delegates and
  never checks it, so with delegates that ignore it a cancelled activation still starts every
  remaining service. Found while writing the sweep's tests; no test asserts behaviour that does
  not exist, and it is named here rather than left in a comment.
- **Both `ControlAsync` reloads pass `CancellationToken.None`**, so the generated cancel command
  cannot stop them, and `IsBusy` clears before the reload begins — `IsIdle` is briefly true while
  a refresh is pending.
- ~~**`EnvironmentProbeTests` is not hermetic**, per the two failures above. Either the probe
  tests get a stand-in executable this repository controls instead of a copied `System32`
  binary, or the copy retries and the suite says plainly that it was the machine — but a test
  that fails on antivirus timing is a test that will be re-run until it agrees, which is the
  habit the flake note under Wave 5 already exists to prevent.~~ **Taken on 2026-08-14, by the
  second of the two routes named** — the copy retries and says it was the machine, and it now
  happens twice a class instead of eight times a run. See the correction above for what is and
  is not being claimed. The first route — a stand-in executable this repository controls — is
  still the stronger fix and is still not taken; it needs something buildable that this suite
  can run, which is a bigger change than the failure justified.
- **The live UI-Automation confirmation is still outstanding** (`computer-use` unavailable),
  carried forward for a fourth entry rather than quietly dropped. T-308 and T-309 were marked ✅
  on structural reachability — buttons bound to commands in views already in the navigation — the
  build, and the suite. Not on a person clicking them.

---

# 2026-08-14 — T-603 started: read, not watched, and one theme defect fixed

Slice 6.3 asks for four things verified across every screen: accessibility, display scaling at
100/125/150% including a monitor change while the window is open, both themes, and RTL. This
entry is the half of that reachable without a person watching a screen, and says so on the
board rather than folding it into a claimed ✅.

## Why nothing was watched this time either

`computer-use` was requested for the running application. Unlike the earlier "server
disconnected" entries, the server answered — but the access dialog it raises needs a user present
to click Allow, and this session has none. A control sanity check confirmed it: a request for
Notepad, an application that certainly exists, came back `user_denied` rather than granted. Same
outcome as before — nothing rendered was seen — for a different, now-precise reason.

## What reading the code instead of the screen found

Every `<Button` across all nine views in `DevServer.App/Views` was checked for an accessible name:
eight of nine carry visible `Content`; the one icon-only button (`PackagesView.xaml`, the catalog
browse action) carries `AutomationProperties.Name` and a `ToolTip`, matching the rule its own
style's doc comment states (`IconButton`, `Controls.xaml`: *"A view using this MUST set
AutomationProperties.Name... without it the control is unreachable by name to a screen
reader"*). Every templated interactive control — buttons, `ValueInput`, `SegmentedOption`,
`NavigationList` and `SelectionList` rows — sets an explicit `IsKeyboardFocused` trigger that
paints a visible ring; the default WPF dashed-rectangle focus indicator these custom templates
would otherwise silently drop is replaced by something visible on purpose, and each site says so
in a comment rather than assuming it. RTL is a full window rebuild
(`App.xaml.cs.ShowShell`) on a language change, not a live `FlowDirection` mutation — deliberately
the harder path, because `x:Static`-bound strings do not refresh under a live mutation and a
rebuild reparses the XAML fresh from the new culture. `app.manifest` declares `PerMonitorV2`,
correctly wired via `<ApplicationManifest>` in the csproj — a comment there already records an
earlier miss on this exact axis (an `ApplicationHighDpiMode` property that only means something
in WinForms, sitting in a WPF project with no effect). Every icon in the application is vector
`StreamGeometry`; none is raster.

## The one real defect, found by computing rather than assuming

`Themes/Dark.xaml`'s own comment claims 4.5:1 contrast for every text colour, matching `11`.
Computing the pairings by the sRGB alpha-composite WPF actually renders with, every one cleared
it at ≥5.3:1 except one: `SuccessBrush` text on `SuccessMutedBrush` (alpha `0x33`) composited over
`SurfaceAltBrush` — the background `PackagesView.xaml`'s own comment confirms these status chips
sit on — landed at roughly 4.6:1. `Light.xaml` uses `0x22` for the same two muted brushes;
`Dark.xaml` had drifted to `0x33` without a reason recorded anywhere. Lowered both
`SuccessMutedBrush` and `WarningMutedBrush` in `Dark.xaml` to `0x22`, matching `Light.xaml`:
the Success pairing recomputes to roughly 5.3:1 against `SurfaceAltBrush` and roughly 4.8:1
against `SurfaceHoverBrush` (the lighter background the same chip sits on while hovered — checked
because a fix that only holds in the resting state is not a fix). One token value changed, no
behaviour. Build `--no-incremental`: 0 warnings, 0 errors. Suite: 1477/1477, unchanged.

## What is still not done, and named

- **Scaling at 125%/150% including a live monitor change, both themes and RTL, actually rendered
  and read by a person — none of it happened this pass.** The manifest and the focus triggers say
  it should work; a manifest has been wrong on this exact axis before (see above), which is the
  reason this slice exists rather than being assumed from the code reading correct.
- **T-603 is 🟡 on the board, not ✅**, for the same reason T-308 and T-309 were marked on
  structural reachability rather than a click: what was checked was checked honestly, and what
  was not checked is named rather than implied.

---

# 2026-08-15 — the presentation layer rebuilt: one dictionary became ten, and three defects fell out of it

**Tasks:** T-110, T-111, T-112 re-executed · **Build:** `--no-incremental`, 0 warnings, 0 errors ·
**Tests:** 1477/1477, unchanged

Slices 1.10, 1.11 and 1.12 were satisfied before this and are satisfied after it. Nothing on the
board moved. What changed is what satisfies them, and the reason it is written down is that three
real defects were sitting inside the thing being replaced — one of them on a screen two other
tasks are marked against.

## What replaced what

`Resources/Controls.xaml` held 645 lines: every style in the application, in one file, in the
order they happened to be needed. It is gone. Ten dictionaries stand in its place, each named for
the role it carries — **Tokens, Icons, Typography, Surfaces, Buttons, Inputs, Selection,
Navigation, Menus, Pages** — and `App.xaml` merges them in **dependency order**, which is a
functional constraint and not a preference: a `StaticResource` inside a merged dictionary resolves
only against what is already above it in the collection, so moving an entry up or down that list
is a change that fails at load and takes the window with it. `App.xaml` merged four dictionaries
before (Tokens, Controls, PackageIcons, StatusIcons) and merges twelve now — the ten above plus
the two icon sets that were already there and did not need touching.

`Themes/Dark.xaml` and `Themes/Light.xaml` came out of this commit declaring **35 keys each, and
the same 35**: a
seven-level surface hierarchy on warm charcoal rather than neutral grey, a four-step text ramp,
accent states, semantic and muted pairs, two line weights, and an **overlay pair** — one hover
brush and one pressed brush that every control composites over its own surface. That last one is
the difference between a design system and a pile of styles: before, each control decided for
itself what "hovered" looked like, and a new control had to be told again.

**The part that can be counted: 253 literal margins across the nine views, now zero.** `git grep`
finds a hard-coded `Margin` on 252 lines at `711adfc` and on none at this commit. Spacing comes
from a ranked ladder — **tight 4, stack 8, item 12, block 16, group 24, section 32** — and layout
from named page-composition roles: `PageStack`, `PageTitle`, `PageDescription`, `SectionHeading`,
`CardHeading`, `GroupHeading`, `SectionCard`, `LeadCard`, `StackedCard`, `ListRow`, `ControlLabel`,
`ActionRow`, `RowList`, `StatusLine`, `EmptyState`. A view now says what a thing **is**. It used to
say how far that thing sits from the last one, which is a number nobody can check and everybody
copies.

Eleven controls got Fluent templates they did not have: toggle switch, combo box, check box, radio
button, search field, context menu, menu item, tooltip, dialog, toast, tabs. The navigation rail
was rebuilt as icon plus label at 40px with a subtle selected surface and an accent indicator bar.
And `WindowTitleBar` applies the theme to the window caption via `DwmSetWindowAttribute` — **the one
part of a window a resource dictionary cannot reach**, so it is P/Invoke or it is a light caption
above a dark application.

## Three defects the rebuild found, and none of them was cosmetic

**`DiagnosticsView`'s "Not assessed" and "Recent runs" sections could never appear.** Both styles
set `Visibility="Collapsed"` as their default, and each carried exactly one trigger — on
`NotAssessed.Count` and `RecentRuns.Count` being **0** — whose setter was `Collapsed` again. There
was no path through either style that produced `Visible`. That screen is what closed T-501's UI
half and T-503, and it is what T-502's "reviewable after the fact" is marked against; the run
history the 2026-08-09 entry describes reading back has never been on screen. **The suite could
not see it and never could**: nothing in this solution loads a view.

**Cards shrink-wrapped instead of filling the reading column.** Five views carried
`<StackPanel MaxWidth="{StaticResource Size.ContentMaxWidth}" HorizontalAlignment="Left">` — a
`MaxWidth` and a left alignment together, so every card inside collapsed to the width of its own
text instead of the width of the column, and a card with a short heading and no body sat as a
stub. The `MaxWidth` was doing its job; the alignment beside it was undoing it.

**`Dark.xaml`'s muted chip fills were at `0x33` alpha.** Success text on its own muted fill,
composited over `SurfaceAltBrush`, computes to **4.35:1** against `11`'s 4.5:1 floor. All four
muted brushes — Success, Warning, Danger, Info — moved to `0x22`, which is what `Light.xaml`
already used, and the pairing recomputes to **4.99:1** at rest and **4.71:1** while the chip is
hovered, which is the tighter of the two and therefore the one that governs. **This overlaps the
T-603 entry above, which reports different figures**; the two were computed against two different
palettes and the discrepancy is worked out under T-603 on the board rather than resolved by
deleting one of them.

**Corrected 2026-08-27.** The figure first written here was 4.1:1. It was wrong, and wrong in the
direction that flattered the decision — a worse-looking defect makes the fix look more necessary.
Recomputing gives 4.35:1, still under the floor, so nothing about the change was wrong; only the
evidence for it was softer than it was made to sound. Recorded rather than quietly edited, because
the failure here was not arithmetic. It was writing a number into a document without re-deriving
it, in an entry whose whole claim was that the numbers had been derived.

## The one place the design brief was not followed

The brief asked for the deep Windows blue, `#0078D4`, as the accent in both themes. **Dark keeps a
light blue, `#4CC2FF`.** Windows itself inverts its accent for dark, and `#0078D4` does not clear
`11`'s contrast floor against these surfaces at body size — so following the brief would have
meant failing a numbered requirement in order to match a colour. Recorded here rather than
absorbed silently, because a deviation nobody wrote down is indistinguishable from a mistake the
next reader will "fix".

## Loaded and rendered, not watched

`dotnet build --no-incremental`: **0 warnings, 0 errors**. `dotnet test`: **1477/1477**, unchanged.
**The unchanged count is the honest headline, not the reassuring one** — no test in this solution
reaches the presentation layer, so a green suite says nothing whatsoever about nine rewritten
views. It says only that nothing else broke.

What stood in for it: **every view's XAML was loaded against the real merged dictionaries, in both
themes, by a throwaway WPF harness.** A `StaticResource` that no dictionary declares **compiles
cleanly** and throws only when the screen is opened, which is the exact failure mode a rebuild
this size produces and the exact one the build cannot report. Then pages were rendered to PNG from
the real view XAML with stand-in data contexts, in both themes, and looked at as images.

## What is still not done, and named

- **Nothing was seen by a person on a screen.** Same outcome as the T-603 entry above, and for the
  same reason it gives. The renders are static images: **hover, pressed, focus and every animation
  in this rebuild are unverified**, which matters more here than usual, since the overlay pair
  described above exists specifically to make those states uniform.
- **Scaling at 125% and 150%, and a monitor change while the window is open** — untouched by this
  pass, exactly as T-603 records.
- **Full RTL in Arabic on every screen** — untouched. The ladder and the roles should behave, since
  a margin token mirrors where a literal `Margin="0,0,12,0"` does not, but should is not did.
- **Runtime theme switching, and the themed caption bar on a real window** — the caption is the one
  piece of this that no harness and no render can reach at all, because it is drawn by the desktop
  window manager and not by this application.

---

# 2026-08-27 — glyphs on the buttons, the last stock control templated, and the forms put in order

**Tasks:** T-110, T-112 continued · **Build:** `--no-incremental`, 0 warnings, 0 errors ·
**Tests:** 1477/1477, unchanged

The rebuild above left the system coherent and incomplete. This entry is the finishing of it, and
one of the four items in it is a localization defect rather than a matter of taste.

## A button names a picture; the template owns everything else

Fourteen new icon geometries, and a **`Glyph.Data` attached property** that the button template
reads. A view says which picture; the template decides its size, its gap from the label, and its
colour — the fill is the button's **own `Foreground`**, so a glyph on a destructive button is the
danger colour without anyone saying so and cannot drift from its label. **46 buttons across the
nine views carry one.** Link buttons deliberately do not: a link is a sentence the user reads, and
a picture in front of it makes it a control.

`ProgressBar` was **still on WPF's stock template** — square bordered track, a hard-coded glassy
gradient and a sliding highlight, none of which a brush setter can reach, so it had been quietly
immune to both themes since Wave 1. It has its own template now, and it was the last control in
the application still drawing itself that way.

One `<Style TargetType="CheckBox">` in `PackagesView` had **no `BasedOn`**, so it replaced
`FluentCheckBox` outright and drew the system's own blue box in the middle of a themed screen.
Based on `FluentCheckBox` now. **This is the shape the design system cannot defend against**: an
implicit style is inherited, an explicit one without `BasedOn` is a silent opt-out, and the two
look identical in a diff.

## The form pass, and the defect in it

Forms were given one field width. `TextInput` was split from `ValueInput`, and that split is the
defect: `ValueInput` pins `FlowDirection="LeftToRight"` by design (CR-29b, `14` §7.2 rule 12), which
is right for a port, a path or anything written into a tool's own configuration file — and **wrong
for a name the user typed**. Every text field in the application was using it, so **an Arabic
project name rendered backwards.** The rule was correct and its application was indiscriminate.
User-authored text now follows the shell's direction; machine values stay pinned.

Three smaller things in the same pass: the type-identification warning moved below the field it is
about rather than above it, configuration key/value boxes were labelled in both languages instead
of being two unlabelled boxes the user guesses at, and assigning an Environment became a drop-down
rather than free text.

`Icon.Nav.Projects` was renamed `Icon.Folder`, because both the navigation rail and the Browse
button use it and one of those two is not navigation.

## What caught the one thing that would have broken the application

The harness from the entry above, run again: **the rename left a stale `Icon.Nav.Projects`
reference in `ShellWindow.xaml`.** That is a `StaticResource` with no declaration — it compiles, it
passes 1477 tests, and it throws when the shell is constructed, which is to say **at launch, every
time, for every user**. Nothing else in this repository would have found it before someone started
the application. Fixed before the commit; `git grep` finds no `Icon.Nav.Projects` anywhere and
`Icon.Folder` in the rail, the Browse button and the icon dictionary.

Build `--no-incremental`: 0 warnings, 0 errors. Suite: 1477/1477. Pages rendered to PNG again, both
themes.

## What is still not done, and named

- **The glyph work is exactly the kind that needs watching and did not get it.** A glyph that
  inherits `Foreground` is correct in every render and can still be wrong on hover, where the
  foreground changes — and hover is not in a static image.
- **The RTL fix was not seen in Arabic.** A backwards project name was found by reading the styles,
  and the correction was verified the same way. Turning the application to Arabic and looking at it
  is T-603's, and T-603 has still had no one watching.

---

# 2026-08-27 (later) — every MessageBox replaced by the application's own dialog, and a theme floor put under the ones raised before a theme exists

**Tasks:** T-110, T-102 touched · **Build:** `--no-incremental`, 0 warnings, 0 errors ·
**Tests:** 1477/1477, unchanged · **Not yet committed** at the time of writing

## The dialogs

**Every `MessageBox` in the application is gone.** The word survives on three lines — one in
`App.xaml.cs`, two in `DialogWindow.xaml` — and all three are comments explaining why it used to be
there; at `711adfc` it was on eleven lines of live code across `App.xaml.cs` and
`DialogService.cs`. A themed `DialogWindow` replaces them:
frameless, transparent, carrying the `Dialog` role from the rebuild — 12px radius, a shadow, and
the design system's own buttons. The confirming button is drawn **destructive** (outlined, danger
colour) or **primary**, decided by what is being asked rather than by the caller remembering to say.

**Cancel is the default and holds initial focus.** That is the part worth the entry. A `MessageBox`
with `MessageBoxResult.No` as its default was already doing this, and the replacement had every
opportunity to lose it: Enter pressed out of habit over a dialog nobody read must not approve
destroying something. **C23 — silence is a refusal** — and a dialog whose default answer acts is a
dialog that manufactures consent from a keystroke.

**The folder picker deliberately stays the operating system's own.** It carries the user's pinned
places, their recent folders and their search, and a hand-drawn imitation would be a worse file
browser wearing the right colours. **Theming stops where the operating system's competence
begins**, and this is the entry that says so, since the alternative decision would have looked more
thorough.

One new localized string in both languages: `Common_Cancel`.

## The theme floor, and why the MessageBox was not simply an oversight

Every colour in this application is a `DynamicResource`, which **resolves to nothing** until a
theme dictionary is merged, and `ThemeService` merges one only after several startup stages that
can fail. So a fatal error raised before that point had used `MessageBox` for a reason: the
application's own dialog would have rendered as unstyled text on an unpainted surface — **an
invisible report of the thing that went wrong.** Replacing the call without fixing that would have
traded a working ugly dialog for a broken pretty one.

A **theme floor** is now merged as the first act of `OnStartup`, before anything that can fail and
therefore before anything that can need to report failing. Dark, because it is the primary theme.
`ThemeService` **replaces** the dictionary whose source names `/Themes/` rather than adding to it,
so the user's stored choice still wins and is still the first theme they see — the floor is
idempotent by construction rather than by a flag someone has to maintain.

## The indeterminate progress bar, which had a number in it

The travelling band of the new `ProgressBar` ran `From="-80" To="900"` — a distance in pixels,
against the widest place one of these was expected to appear. **A bar wider than 900px has a band
that stops short and reads as a stall**, which is the worst thing an indeterminate progress
indicator can do, since its entire job is to say the application is not hung. It is now a scale
about a moving relative origin: the band is a third of the bar and sweeps its whole length, and
**both numbers are proportions**, so there is no width at which it is wrong.

## Verified the same way, with the same gap

Build `--no-incremental`: **0 warnings, 0 errors**. Suite: **1477/1477**, unchanged — and, again,
unchanged because nothing here is reachable from a test in this solution. Every view loaded against
the real dictionaries in both themes; the dialog itself rendered to PNG in both themes alongside
the pages.

## What is still not done, and named

- **The dialog's focus behaviour was read, not pressed.** Cancel being the default and holding
  initial focus is the whole justification for the paragraph above, and what was checked is the
  XAML that says so — **not a key pressed into a running window.** For a control whose purpose is
  to survive a user who is not paying attention, that gap is worth naming plainly rather than
  leaving inside the general T-603 list.
- **The indeterminate bar's animation was never seen running.** A static render cannot show a
  sweep. The pixel number is gone from the file, which is checkable; that the replacement looks
  like motion is not.
- **The theme floor was not seen doing its job**, because that would mean forcing a fatal failure
  in an early startup stage and watching the dialog appear. It is exactly the path that has never
  had a user in front of it.
- **This entry's verification covers the dialog, the theme floor and the progress bar only.** The
  working tree carried further presentation work in progress from a concurrent effort while this
  was written — among it an `Expander` template and a Mica backdrop (`Services/WindowBackdrop.cs`,
  a `NavVeilBrush` in both themes, wired from `ShellWindow.xaml.cs`) — and **none of it is covered
  by the build, suite, harness or renders reported above.** Named rather than folded in, because a
  verification claim that quietly extends to whatever else was in the tree is not a verification
  claim. **One piece of it overlaps what the 2026-08-15 entry records**: the backdrop sets the
  dark-caption attribute itself rather than leaving it to `WindowTitleBar`, so the caption story
  told above is already being rewritten and the next entry, not this one, should say how it ends.

---

# 2026-08-27 (third entry) — the application watched running, and the watching earned its keep: three defects a build cannot show

**Files:** `Services/WindowBackdrop.cs`, `Resources/Strings.cs`, `Services/LocalizationService.cs`,
`Views/ShellWindow.xaml`, `Views/DialogWindow.xaml`, `Themes/Dark.xaml`, `Themes/Light.xaml` ·
**Tasks:** T-603's axes moved; no new task numbers · **Build:** 0 warnings, 0 errors ·
**Tests:** 1477/1477, unchanged · **Not yet committed** at the time of writing

Every earlier entry that left T-603 🟡 gave the same reason: nobody had watched this application
run. This session someone finally did — first this side, driving it with a capture tool, then
**the user, whose watching found what the tool's could not.** All three defects below were
invisible to the build, the suite, the harness renders and the static captures that every earlier
verification claim was built on. That is not an argument against those checks; it is the measure
of what the missing one was worth.

## A claim made here was wrong, and the user's screenshot is what corrected it

The first live capture showed the navigation rail as a black rectangle, and this side reported it
as a `PrintWindow` artifact — Mica is composited by DWM behind the window, a self-drawn capture
cannot contain it, so a dark hole where the veil is translucent seemed accounted for. **The user
then sent an actual screenshot: the rail was black on screen too, in the light theme.** The
convenient explanation had been available, plausible, and wrong.

The cause was a missing third step. `WindowBackdrop` set the backdrop attribute and cleared both
the WPF background and the composition target — the two steps whose absence is the documented
failure mode — but never called `DwmExtendFrameIntoClientArea`. Without it the compositor draws
the material only where it already owns pixels, which is the caption bar. That fit every observed
fact at once: the title bar showed the wallpaper-tinted material (which had been read as proof of
success), and the client area was transparent over nothing, and transparent over nothing is
black. The fix asks for the sheet-of-glass extension **first** — if the compositor refuses it
there is no point requesting a material to draw on a surface that will not exist, and `TryApply`
returns false so the rail keeps its opaque brush.

**The veil itself was also rebuilt, for the failure that already happened rather than the one
designed for.** It was a bare wash — 8% white in dark, 6% black in light — which is a veil over
the material and a black rectangle over nothing. It is now `NavBrush`'s own colour at 70% alpha
in both themes: over Mica it reads as the rail with a hint of wallpaper, over nothing it reads as
approximately `NavBrush`. The worst case changed from *a rail nobody can read* to *a rail that
looks slightly wrong*.

**Resolved from the previous entry's warning:** the shipped `WindowBackdrop` does **not** set the
dark-caption attribute. `WindowTitleBar` remains that attribute's only owner, is subscribed to
`SourceInitialized` before the backdrop is, and is what `ThemeService` re-runs on a theme change;
the backdrop's comment records the ownership decision. The caption story told on 2026-08-15
stands unchanged.

## An Arabic rail beside an English page, and the three innocent suspects cleared first

The user reported pages staying English while the shell was Arabic. Three plausible causes were
checked and acquitted with evidence before the real one was touched: the two `.resx` files carry
**identical key sets** (587/587); the **compiled satellite** — asked key by key through the real
`ResourceManager` under `ar-IQ` — answers Arabic for 583 of 587, the four exceptions being names
(`DevServer`, `English`, `العربية`, and a format skeleton); every ViewModel is **transient**, so
no cached instance could be serving old text; and `x:Static` was probed directly — the same
compiled view built twice in one process under two cultures returns two languages — so BAML
static resolution caches nothing that matters here.

**The cause was the lookup's authority.** `Strings.Get` asked `CultureInfo.CurrentUICulture` —
the *thread's* answer. The rail was built during startup, on the path that had just applied the
culture; the page was built later, from a dispatcher operation carrying a different one. Same
table, same process, two answers in one window. No arrangement of the resource files or the view
models could fix that, because none of them was broken.

The display language is now **one fact about the application, not a property of whoever asks**:
`Strings.Display`, a single static `CultureInfo` written by `LocalizationService` (which owns the
choice) and read by every lookup and every `Format`. Unset, it defers to the thread — right for
the moment before a language exists, and for tests that never apply one. The probe states the fix
as a test: a thread claiming `en-US` while the application holds `ar-IQ` reads `Nav_Environments`,
`Environments_Title` and `Environments_Field_Name` — the exact keys the failing window showed
side by side — and all three come back Arabic; switching `Display` to English flips them back.

## The digits that changed script depending on which control held them

The user's instruction: **all digits Latin, everywhere, in both languages.** The Arabic build was
showing ٢٤١٨٥١ on a button whose own card said 24.18.1 three lines up. The reason only some
digits turned is the interesting part, and it was reproduced in isolation before being fixed: WPF
gives `TextBlock` and `Control` **different defaults for the same property** — a bare text run
takes its number substitution from the text's language, a `Control` takes it from the thread's
culture. A version inside an Arabic sentence stayed European; the same version alone as a
`RadioButton`'s content, on an `ar-IQ` thread, became Arabic-Indic. The fix is one attached
property — `NumberSubstitution.Substitution="European"` — set on `ShellWindow` and `DialogWindow`
and inherited by everything in both, and the probe renders the exact failing shape (a `Control`
holding only digits, inside an ancestor that sets the property) to show the inheritance is what
does the work.

## The capture tool itself took a wrong turn worth recording

The first version of the capture tool found its window by title and copied the screen. The title
matched a different window — an editor open on a folder that shares the application's name — and
the raise that should have brought the application forward is exactly the call Windows silently
refuses from a background process, so the capture contained the user's own work. The image was
deleted the moment it was seen and the user told. The rewrite is structural, not apologetic:
windows are matched **by owning process**, never by a string any other window can also hold, and
capture goes through `PrintWindow`, which asks the target to draw itself — no other window's
pixels can enter the result, whatever is in front of it. The cost is that Mica cannot appear in a
self-drawn capture, which is why the user's screenshots, not this side's, are the evidence for
the rail above.

## Evidence, and the boundary of it

Build clean at 0/0; suite **1477/1477**, unchanged — all three fixes live in territory the suite
does not reach, which is the recurring shape of this phase and the reason the probes exist. The
user's own session log shows the language switched live in both directions and the theme switched
three times with **no exception in the entire day's log**. The user's `settings.json` was switched
to Arabic for the verification runs and **restored afterward** (English, Light). Still open and
still named: hover, pressed, focus and every animation; 125%/150% and a monitor change; and the
fixed build watched again by a person in both languages — the mechanism of each fix is proven by
its probe, but only the user's eyes close the loop the same way they opened it.

---

# 2026-12-22 — the first page ever served, and what had been stopping it

**Decisions:** CR-31, CR-49, CR-50, CR-51 · **Roadmap:** `22`, phase 0

**1477 tests were passing and nobody could run a site.** All four PHP downloads answered 404, and
the application looked for the service host in the wrong folder, so it refused every service
before asking for permission. The tests faked both steps. Fixed, and each has a test now.

**Services run as the user (CR-49).** The first page served through a Windows service reported
itself as `nt authority\system`. Services are now the user's own programs, started without a
prompt by `UserServiceRegistry`.

**Running it found three more that no test could:** PHP 8.5 refused to start beside another copy
of the same version (shared OPcache, fixed with `opcache.cache_id`); PHP could not open any
`https://` address (no certificate list, now shipped); and the Services page stayed empty until
Refresh was pressed.

**The user's settings survive.** Everything below a dividing line in `php.ini`, and in the MariaDB
and MySQL `my.ini`, is carried byte for byte through a repair and into the next version. Proven on
real PHP: 8.4.24 repaired and then updated to 8.5.9, `memory_limit` kept each time. A file whose
line was deleted is kept as `.old`. nginx has no such section; that waits for per-project sites.

**A moved file no longer blocks an install.** Every version but Git's has a second address. The next
one is tried after an error, a web page, a wrong size or digest, or 60 seconds of silence. The
digest is the same whichever address answered.

**`DevServer.exe --shutdown`** closes the window and stops every service. The installer runs it
before an update and an uninstallation, because running services hold the service host's files.

**Proven live, under the user's account:** PHP writing to MariaDB through nginx, stopped, started
again, data still there.

**The proof is permanent now.** `tests/DevServer.EndToEnd` installs the real MariaDB, PHP and nginx,
loads a page that writes a row, restarts, repairs, removes, and checks nothing is left: 42 checks in
about 18 seconds once the files are cached.

**Not proven:** the same flow through the application's screens, a clean machine, and the compiled
installer.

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
