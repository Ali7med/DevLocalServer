# 14 - Solution Architecture

Version: 1.2
Status: CORRECTED — AWAITING RE-APPROVAL

Revision 1.1 corrected the defects found by review of revision 1.0. Revision 1.2
corrects the defects that revision 1.1 itself introduced — chiefly an approval
gate that froze all six phases at once, and two validation gates declared passing
on mechanisms that had been described rather than built. The full list of
corrections, the current gate status and the approval gate are in Section 22.
Read that section first if you approved an earlier revision.

---

# Index of the decisions

Every decision has a number (CR) and its text in Section 21. A later one that changes an earlier one is named beside it.
**Open** means that the owner has not answered; [`15`](15-TASK_BOARD.md) lists those with the rest of the open work.

Text and comments that name `13`, `18`, `19`, `20` or `21`, a task (T-308), or an entry of the log before 2026-12-23 mean the files in
[`docs/history`](docs/history/README.md). Their numbers and sections are unchanged.

| # | Decision | State |
|---|---|---|
| [CR-1](#cr-1) | What a Package declares: a closed set of step kinds, in [`17`](17-PACKAGE_DECLARATION.md) | Built |
| [CR-2](#cr-2) | The Environment Manager is a tenth module | Built |
| [CR-3](#cr-3) | Services are registered Windows services | Replaced by [CR-49](#cr-49) |
| [CR-4](#cr-4) | On exit, only what the application started is stopped | Built; [revision 2](#cr-4-revision-2): servers go on running |
| [CR-5](#cr-5) | Configuration is JSON, a Package's inside its own version folder | Built; [corrected](#cr-5-corrected) |
| [CR-6](#cr-6) | Files come from the vendor, and are checked against an index shipped with the application | Built; new versions: [CR-54](#cr-54) |
| [CR-7](#cr-7) | Arabic and English, with right-to-left layout | Built |
| [CR-8](#cr-8) | Installer, signing and self-update | Installer built, self-update built ([CR-52](#cr-52)). **Open:** the Windows certificate |
| [CR-9](#cr-9) | There is a test project | Built |
| [CR-10](#cr-10) | An invalid declaration is left out and reported, and the rest of the catalogue works | Built that way. **Open:** never confirmed |
| [CR-11](#cr-11) | Serilog writes the log | Built |
| [CR-12](#cr-12) | Operation History and the log are two records, and the history is bounded | Built |
| [CR-13](#cr-13) | The application runs as a standard user | Built; [revision 2](#cr-13-revision-2): a separate helper asks for administrator rights |
| [CR-14](#cr-14) | Removing a Package deletes its version folder and nothing else | Built |
| [CR-15](#cr-15) | When a Project fits an Environment | Built |
| [CR-16](#cr-16) | A service starts because the user asked, and web servers are set up by a written configuration file | Built |
| [CR-17](#cr-17) | Copies already on the computer are looked for first and asked for their version second | Built; more places: [CR-86](#cr-86) |
| [CR-18](#cr-18) | One instance for each user | Built |
| [CR-19](#cr-19) | SQLite is used directly, without a mapping library | Built that way. **Open:** never confirmed |
| [CR-20](#cr-20) | The toolchain | .NET 10 then, [.NET 11](#net-11) now |
| [CR-21](#cr-21) | Development Profiles: what they are and which module has them | **Open**, nothing built |
| [CR-22](#cr-22) | One contract for getting files, from the first phase on | Built |
| [CR-23](#cr-23) | Restore points protect repair and removal | Built; [corrected](#cr-23-corrected): not updates |
| [CR-24](#cr-24) | Many Projects can use one Environment | Built |
| [CR-25](#cr-25) | An update carries the user's settings over and names those it cannot | Built |
| [CR-26](#cr-26) | The kinds of Project are shipped data | Built |
| [CR-27](#cr-27) | Whether the download folder can be moved | Refused today and said so. **Open** |
| [CR-28](#cr-28) | A repair downloads what it needs, under one approval | Built |
| [CR-29](#cr-29) | Who knows what depends on a Package, and where its data is | Built |
| [CR-30](#cr-30) | A Package is placed as `shared` or `managed` | Built, except that an update of a shared tool leaves old files behind |
| [CR-31](#cr-31) | MySQL is checked against Oracle's signature | Built |
| [CR-32](#cr-32) | The user's `PATH` loses to a machine-wide installation, so the helper can write the machine's | Built |
| [CR-33](#cr-33) | Redis has no official Windows build | [Deferred](#cr-33-answered), then answered with Garnet: [CR-71](#cr-71) |
| [CR-34](#cr-34) | One service host runs every server program | Built |
| [CR-35](#cr-35) | PHP is bound to a web server by a configuration file | Built |
| [CR-36](#cr-36) | The folder of a privileged service is locked against its user | Nothing left to protect since [CR-49](#cr-49); its code is gone since [CR-94](#cr-94) |
| [CR-37](#cr-37) | A killed host takes its program with it | Built |
| [CR-38](#cr-38) | Suggested ports that no document names | In use. **Open:** never confirmed |
| [CR-39](#cr-39) | PHP's address is offered instead of asked for | Built |
| [CR-40](#cr-40) | PHP declares a service of its own | Built |
| [CR-41](#cr-41) | Apache comes from Apache Lounge | Deferred 2026-08-01, reopened 2026-12-22 and built |
| [CR-42](#cr-42) | A service can be given environment variables | Built |
| [CR-43](#cr-43) | A contract outside the modules finds the services of a Project | Built |
| [CR-44](#cr-44) | Whether the Health Manager may ask the Project Manager | **Open**: one kind of problem is not looked for |
| [CR-45](#cr-45) | Whether a copy that was found can be registered | Never adopted today. **Open:** never confirmed |
| [CR-46](#cr-46) | The order in which an Environment starts, and what a failure stops | Built |
| [CR-47](#cr-47) | The service host does not wait for a console in Session 0 | Built |
| [CR-48](#cr-48) | Stopping a Project leaves what another one needs | Built |
| [CR-49](#cr-49) | Services run under the user's own account | Built. Replaces [CR-3](#cr-3); the old code is gone since [CR-94](#cr-94) |
| [CR-50](#cr-50) | Local addresses: `.localhost` first, `.test` second | Built ([CR-53](#cr-53), [CR-70](#cr-70)) |
| [CR-51](#cr-51) | Local sites and local HTTPS are part of Version 1 | Built ([CR-53](#cr-53), [CR-55](#cr-55)) |
| [CR-52](#cr-52) | DevServer updates itself from GitHub releases | Built |
| [CR-53](#cr-53) | One site for each Project | Built |
| [CR-54](#cr-54) | New versions come from each Package's own provider | Built |
| [CR-55](#cr-55) | Ports 80 and 443, and local HTTPS | Built |
| [CR-56](#cr-56) | PostgreSQL, phpMyAdmin and Adminer | Built |
| [CR-57](#cr-57) | A Project is given its Environment | Built |
| [CR-58](#cr-58) | A terminal with the Project's own tools | Built |
| [CR-59](#cr-59) | The details of a Package, and settings that take effect | Built |
| [CR-60](#cr-60) | The PHP version is chosen on the Project | Built |
| [CR-61](#cr-61) | A service is controlled on its own row | Built |
| [CR-62](#cr-62) | PHP's extensions and Xdebug are switches | Built |
| [CR-63](#cr-63) | One page for the logs | Built |
| [CR-64](#cr-64) | Mailpit keeps the mail a site sends on this computer | Built |
| [CR-65](#cr-65) | A new Laravel or WordPress project in one step | Built |
| [CR-66](#cr-66) | Databases are backed up on a schedule and restored | Built |
| [CR-67](#cr-67) | Sites and databases are brought over from XAMPP and Laragon | Built |
| [CR-68](#cr-68) | What would fix a failure is a button beside it | Built; [CR-100](#cr-100): one question for all |
| [CR-69](#cr-69) | One file describes what a Project runs on | Built |
| [CR-70](#cr-70) | Projects also answer at `.test` | Built |
| [CR-71](#cr-71) | MongoDB, and Garnet for what uses Redis | Built |
| [CR-72](#cr-72) | What pages show with `dump()` is read in DevServer | Built |
| [CR-73](#cr-73) | A Project's site can be opened to others for a while | Built; corrected: [CR-89](#cr-89) |
| [CR-74](#cr-74) | AI tools can look after the Projects | Built |
| [CR-75](#cr-75) | Projects first, updates within a line, and a list that can be scanned | Built; the menu: [CR-99](#cr-99) |
| [CR-76](#cr-76) | PHP 7.4, 8.0 and 8.1 for old projects | Built |
| [CR-77](#cr-77) | A Node.js version for each Project | Built |
| [CR-78](#cr-78) | Commands that run with a Project | Built |
| [CR-79](#cr-79) | Node.js and other programs have an address | Built |
| [CR-80](#cr-80) | Laravel for Rust | Built |
| [CR-81](#cr-81) | Search, file storage, and the command line of WordPress | Built |
| [CR-82](#cr-82) | Active services are the active ones | Built; its place: [CR-99](#cr-99) |
| [CR-83](#cr-83) | One card for each application, whatever versions it has | Built |
| [CR-84](#cr-84) | A key of its own for a server every web page can reach | Built |
| [CR-85](#cr-85) | Everything that is downloaded, on one page | Built |
| [CR-86](#cr-86) | What is on the computer already, and a tray icon that answers | Built; changed: [CR-93](#cr-93), [CR-102](#cr-102) |
| [CR-87](#cr-87) | What is running is seen everywhere, and a download can be paused | Built; the place of the mark: [CR-99](#cr-99) |
| [CR-88](#cr-88) | A project that is being made says so, and the Projects page shows one thing at a time | Built; adding a folder: [CR-101](#cr-101) |
| [CR-89](#cr-89) | A web server answers only names it knows, and a project is removed with one question | Built |
| [CR-90](#cr-90) | Stop ends the work, and never what puts it right | Built |
| [CR-91](#cr-91) | DevServer does not close in the middle of its work | Built |
| [CR-92](#cr-92) | A database keeps its character set, an import says what is missing, and every push is tested | Built |
| [CR-93](#cr-93) | One answer to what is installed, and a setting that says what it is | Built |
| [CR-94](#cr-94) | A server keeps to its own files, Stop means stopped, and a report for who helps | Built |
| [CR-95](#cr-95) | What a user reads first is tested, and a server speaks for itself | Built |
| [CR-96](#cr-96) | A project from a repository says what it lacks, and its own log is read | Built |
| [CR-97](#cr-97) | After a start the site is asked whether it answers | Built |
| [CR-98](#cr-98) | Databases are made, brought in, taken out and deleted on their page | Built |
| [CR-99](#cr-99) | The menu has six entries, and Projects is the first | Built; the menu itself: [CR-104](#cr-104) |
| [CR-100](#cr-100) | One question for everything that is installed together | Built |
| [CR-101](#cr-101) | A folder is enough to open a project | Built |
| [CR-102](#cr-102) | DevServer can live beside the clock | Built |
| [CR-103](#cr-103) | Going back to an earlier version loses nothing, and two processes take turns | Built |
| [CR-104](#cr-104) | Home is the dashboard again, and Packages, Services and Downloads have entries of their own | Built. Replaces the menu of [CR-99](#cr-99) |
| [CR-105](#cr-105) | The version, a look for updates when asked, and starting with Windows are in Settings | Built |
| [CR-106](#cr-106) | The Downloads page shows the files that stayed, and removes the unused ones | Built |
| [CR-107](#cr-107) | A server that somebody else installed is used, and never installed, repaired or removed | Built for SQL Server. An exception to [CR-45](#cr-45) |
| [CR-108](#cr-108) | The databases of a server with damaged files are read into new files | Built for MySQL and MariaDB |
| [CR-109](#cr-109) | The user says how a database server is signed in to, and adds servers of their own | Built for MySQL, MariaDB, PostgreSQL and SQL Server |
| [CR-110](#cr-110) | The databases of MongoDB are listed, backed up, restored, moved and deleted | Built |
| [—](#net-11) | Every project is built with .NET 11 | Built |

---

# 1. Purpose

## 1.1 Purpose of This Document

This document defines the **software solution architecture** used to implement
Version 1.

It is the bridge between the approved specifications (`00`–`12`) and the actual
implementation. The specifications describe **what** the product must do and
**which rules** govern it. The implementation plan (`13`) describes **in which
order** it is built. This document describes **how the software itself is
organized** so that the specifications can be satisfied without violating the
architectural rules.

It answers exactly one class of question: *where does a given responsibility
live, what is it allowed to depend on, and what is it forbidden from touching.*

## 1.2 Relationship to the Approved Specifications

| Document | Contribution to this architecture |
|---|---|
| `00-ARCHITECTURE_RULES.md` | The binding constraints. This architecture is a mechanism for enforcing Rules 1, 2, 3, 4, 5, 6, 8, 12, 13, 14 and 17 structurally rather than by discipline |
| `01-PRODUCT_VISION.md` | Defines the Version 1 capability set that the architecture must accommodate — and nothing beyond it |
| `02-SYSTEM_ARCHITECTURE.md` | **Authoritative** module set and module relationships. This document does not add, remove, merge or re-wire modules |
| `03-PACKAGE_SYSTEM.md` | The Package concept, states and lifecycle that the Package layer must express |
| `04-PROJECT_SYSTEM.md` | The Project concept and operations that the Project module must express |
| `05-CONFIGURATION_SYSTEM.md` | The three configuration levels and their isolation and validation rules |
| `05-ENVIRONMENT_SYSTEM.md` | The Environment concept — architecturally unassigned, see CR-2 |
| `06-REPOSITORY_SYSTEM.md` | The repository abstraction and its transport-independence requirement |
| `07-DIAGNOSTICS_AND_REPAIR.md` | The diagnostics and repair pipeline and the approval requirement |
| `08-APPLICATION_WORKFLOW.md` | The workflows the architecture must be able to execute |
| `09-IMPLEMENTATION_ROADMAP.md` | The build order this structure must remain buildable in |
| `10-TECHNOLOGY_STACK.md` | The approved platform, UI framework, pattern and storage strategy |
| `11-NON_FUNCTIONAL_REQUIREMENTS.md` | Quality attributes the structure must make achievable |
| `12-TEST_ACCEPTANCE_SPECIFICATION.md` | Verification that the architecture must not obstruct |

## 1.3 What This Document Does Not Do

- It introduces no feature.
- It modifies no approved architecture. The nine modules of
  `02-SYSTEM_ARCHITECTURE.md` and their relationships are reproduced, not
  redesigned.
- It redefines no requirement.
- It contains no code, no project files, no folder structures, no classes and no
  database schema. It defines **no interface members and no signatures**; Section
  6.13 names the contract surface and its home only, which is what makes C7 and
  G1 checkable without turning this document into a header file.
- Where an architectural decision cannot be made from the approved
  specifications, **no assumption is made**. A numbered Clarification Request is
  raised instead (Section 21), and the affected area is explicitly marked
  undetermined.

---

# 2. Architecture Overview

## 2.1 Architectural Style

The solution is a **layered, modular monolith with an inverted dependency
direction and a technology-neutral core**.

Four characteristics define it:

**1. Single process, single deployable.**
One native Windows desktop application (`10-TECHNOLOGY_STACK.md`). There is no
service boundary and no runtime plugin loading in Version 1.

The single-process property is a **consequence of the requirements, not an
independent constraint.** It holds only while the application performs no action
that requires elevation. If **CR-13** is answered such that elevation is
required, exactly two dispositions are architecturally admissible — the whole
application runs elevated, or a minimal elevated helper performs the privileged
operations on request — and the second introduces a process boundary. Neither is
chosen here. This paragraph exists so that the answer to CR-13 is treated as an
architecture input rather than as a violation of a sentence written before the
question was asked. See Section 19.5, C46.

**2. Layered.**
Responsibilities are stratified (Section 5). A layer may depend only on layers
beneath it. This gives every responsibility exactly one home (Rule 1) and makes
the permitted call directions explicit.

**3. Modular within the layers.**
The nine modules of `02-SYSTEM_ARCHITECTURE.md` are the units of decomposition.
Each is independent, each communicates only through published contracts, and the
module-to-module edges are exactly those `02` lists — no others (Rule 2).

**4. Dependency-inverted around a neutral core.**
The innermost layer — the domain and the module contracts — depends on nothing.
Everything technological (UI, storage, transport, processes, the operating
system) depends *inward* onto it and is reached only through contracts the core
declares. The core never depends outward.

## 2.2 The Central Structural Idea

Two rules stand in apparent tension:

- Rule 3: the Core must contain no technology-specific knowledge, and must know
  nothing about PHP, Apache, Nginx, MySQL, MariaDB, Redis, Node.js, Python,
  Composer or Git.
- Rule 4: every installable development tool is a Package, and the Core manages
  Packages generically.

The architecture resolves this by making per-technology knowledge **declared
data interpreted by generic code**, positioned at the outer edge of the system:

- The **Domain layer** knows only a generic Package with a generic lifecycle.
- The **Package Definition layer** knows the *shape* of a package declaration and
  how to interpret one — but not the content of any particular declaration.
- The **declarations themselves** are configuration data, not code, and live in
  JSON per `10-TECHNOLOGY_STACK.md` (Package Templates).

Consequence, and the test of whether the architecture is being honored:

> **Adding support for a new development tool is a data addition whenever its
> operations compose from the declared step kinds. A tool that needs a step kind
> which does not exist requires adding that kind — a code change, reviewed as an
> architecture change under Rule 15.**

If supporting a new tool ever requires a branch keyed on that tool's **identity**,
the architecture has been violated. A branch on a declared **kind** is not that
violation; see Section 5.6.

The detailed content of a package declaration is not defined by any approved
document — **CR-1**.

**This claim was proven, and the proof corrected it.** `17-PACKAGE_DECLARATION.md`
demonstrates the format against three tools chosen because they fail a naive
uniform format in three different ways: an archive to unpack, a tool that must
initialize its own data directory and have a configuration file written before it
will start at all, and a vendor installer executable.

The outcome was the **second** of the two that were admissible: the format
generalizes through a **closed, enumerated set of six step kinds**, and the
interpreter dispatches on kind. That is why the claim above now has two halves
instead of one. The original wording — "a data addition, not a code change",
unqualified — was too strong, and a slogan that the first genuinely novel tool
falsifies quietly is worse than no slogan: it is falsified by a branch someone
adds under deadline, and nothing catches it.

What remains inadmissible, and is enforced rather than promised: a declaration
that carries a command line or a script for the interpreter to execute. That
converts the declaration file into an execution engine and breaches Section 18.3
and C47 directly — with whatever privilege the application holds. The six kinds
name executables *inside the package's own installed root* and pass arguments as
a list; there is no shell, so there is nothing to escape and nothing to inject.

**CR-1 and CR-17 are answered** (Section 21). The specification is
`17-PACKAGE_DECLARATION.md`; the demonstration is its Section 4.

## 2.3 Why This Architecture Was Selected

| Requirement | Why this style satisfies it |
|---|---|
| Rule 1 — Single Responsibility | Layer + module decomposition gives each responsibility exactly one owner |
| Rule 2 — Modular Architecture | Modules interact only through published contracts; unrelated modules cannot reference each other |
| Rule 3 — Core Independence | The Domain layer cannot reference platform technology **at all**, so violations become build failures rather than review findings |
| Rule 4 — Package-Based Design | The Core handles one generic Package abstraction; specificity lives in data |
| Rule 5 — Configuration Separation | Configuration is loaded data behind a contract, never compiled constants |
| Rule 6 — Workflow Consistency | Each operation has one orchestrating path in the Application layer; there is no second way to reach the same effect |
| Rule 8 — Simplicity First | A single process with four production projects — no distribution, no message bus, no plugin host, no premature abstraction |
| Rule 12 — Predictable Behavior | Explicit dependencies, no ambient state, no service location, no hidden singletons |
| Rule 13 — Recoverability | Workflows are single, ordered and observable, so partial completion is detectable and reportable |
| Rule 14 — Maintainability | Structure is readable and boundaries are enforced by the compiler |
| Rule 17 — Windows First | No cross-platform abstraction layer is introduced |
| `11` — Maintainability, Scalability | New capability is added by extending a layer, not by reshaping the system (Section 18) |
| `12` — Acceptance verification | Modules are reachable and substitutable below the UI, so behavior can be verified without driving the interface |

## 2.4 Styles Considered and Rejected

| Style | Rejected because |
|---|---|
| Single-project application | Rule 3 could then only be enforced by review; nothing structural would prevent technology knowledge from entering the Core |
| Plugin/module host with runtime-loaded assemblies | No requirement in `00`–`12`; loading third-party code is a security decision with no driver in Version 1. Rule 8, Rule 10 |
| Service-oriented or multi-process design | `10` mandates a native desktop application; process boundaries add complexity with no requirement behind them. Rule 8 |
| Event-bus-centric architecture | `02` defines explicit module relationships; replacing them with broadcast messaging would make the mandated dependency graph invisible and unverifiable. Rule 2, Rule 12 |

---

# 3. Solution Structure

## 3.1 The Solution

One Visual Studio solution containing **four production projects** and **one test
project**. The split is driven by dependency enforcement, not by taste: each
boundary exists because it prevents a specific rule violation.

| # | Project | Layer(s) owned | Platform surface |
|---|---|---|---|
| 1 | `DevServer.Core` | Domain, Application (workflows), cross-cutting abstractions | None — platform-neutral |
| 2 | `DevServer.Packages` | Package Definition | None — platform-neutral |
| 3 | `DevServer.Infrastructure` | Infrastructure / platform adapters | Windows |
| 4 | `DevServer.App` | Presentation + Composition Root | Windows + WPF |
| 5 | `DevServer.Tests` | Verification and architecture conformance (authorized — CR-9 answered) | Test host |
| 6 | `DevServer.EndToEnd` | Verification by running the real programs; not part of `dotnet test`, never shipped | Windows |

`DevServer.Core` and `DevServer.Packages` are deliberately built without access to
Windows-only or UI APIs. This is the structural enforcement of Rule 3 described
in Section 2.2.

---

## 3.2 Project 1 — DevServer.Core

**Name:** `DevServer.Core`

**Purpose:**
Hold the technology-independent heart of the system: the domain concepts defined
by the specifications, the contracts of the nine modules, and the ordered
workflows that Rule 6 requires. It is the only project every other project
depends on, and it depends on nothing.

**Responsibilities:**
- Express the domain concepts of `03`, `04`, `05-CONFIGURATION_SYSTEM.md`,
  `05-ENVIRONMENT_SYSTEM.md` and `07`: Package, Package Type, Package State,
  Project, Project Type, Project Status, Environment, Environment Status,
  Configuration Level, Diagnostic Result, Severity, Repair Operation, Operation
  Result.
- Declare the contract of each of the nine modules of `02`.
- Declare the contracts for every capability the modules need from the outside
  world — persistence, configuration storage, file system, process control,
  transport, logging, time — without knowing how any of them is realized.
- Own the ordered workflows required by Rule 6: Install, Update, Repair, Remove,
  Start, Stop, Diagnose.
- Own the validation rules that are independent of storage and presentation.
- Own the operation-result and error model that every layer above reports
  through.

**Public responsibilities** (what other projects may rely on):
- The domain vocabulary — the single shared language of the solution.
- Module contracts, consumed by the Presentation layer.
- Outward-facing capability contracts, implemented by Infrastructure and
  Packages.
- Workflow entry points that guarantee Rule 6 ordering.
- The operation-result and error model.

**Internal responsibilities** (not visible outside the project):
- Workflow step sequencing and internal state.
- Domain invariant enforcement and internal validation logic.
- Internal helpers shared between workflows.

**Forbidden:** any reference to WPF, SQLite, HTTP, the file system, the Windows
registry, the process API, the service control manager, or any named development
tool.

---

## 3.3 Project 2 — DevServer.Packages

**Name:** `DevServer.Packages`

**Purpose:**
Define how a Package describes itself, and turn a declared description into the
generic steps a Core workflow can execute. This is the only place where knowledge
about *the shape of technology-specific declarations* is permitted to live, and
it holds that knowledge generically — as an interpreter, never as one code path
per tool.

**Responsibilities:**
- Define the Package Template model — what a declaration must contain for a
  Package to be identifiable, installable, startable, repairable and removable.
- Validate declarations, and reject malformed ones with a clear report rather
  than failing later during an operation.
- Load and expose the declarative catalog: Package Templates and Repository
  Definitions (`10-TECHNOLOGY_STACK.md`, JSON responsibilities).
- Resolve a declared operation into the ordered generic steps that a Core
  workflow invokes.
- Express declared dependency and compatibility information in the generic form
  the Package Manager consumes (`03`).

**Public responsibilities:**
- The catalog: available package declarations and their versions.
- The resolved, generic step sequence for a requested operation.
- Declaration validation results.

**Internal responsibilities:**
- The parsing and interpretation of the declaration format.
- Template versioning and forward/backward tolerance.
- Internal catalog indexing and lookup.

**Forbidden:** performing platform work. This project decides *what steps are
required*; it never executes them. Execution belongs to Infrastructure. It must
also contain no per-tool branching.

**Undetermined:** the declaration format itself — **CR-1**.

---

## 3.4 Project 3 — DevServer.Infrastructure

**Name:** `DevServer.Infrastructure`

**Purpose:**
Implement every Core contract that requires the outside world. This project is
where the operating system, the disk, the network and the database exist, and it
is the only project where they exist.

**Responsibilities:**
- Operational persistence in SQLite (`10`).
- Human-editable configuration persistence in JSON, with atomic replacement and
  corrupt-file recovery (`10`, `11`).
- File system operations: install locations, versioned layout, artifact
  placement, path resolution and containment validation.
- Process and service control for local services (mechanism undetermined —
  **CR-3**).
- Environment inspection used by Package Discovery and Diagnostics.
- Retrieval transport for package artifacts, isolated so that
  `06-REPOSITORY_SYSTEM.md`'s transport-independence requirement holds.
- Concrete logging sink configuration behind the Core logging abstraction.
- Execution of the generic steps resolved by `DevServer.Packages`.

**Public responsibilities:**
- Implementations of Core contracts, consumed only through those contracts.
- Registration groupings that the Composition Root composes.

**Internal responsibilities:**
- Connection lifetime, transactions, and schema versioning.
- Serialization details, temporary-file and replacement mechanics.
- Retry, timeout and cancellation handling for external operations.
- Platform-specific detection techniques.

**Forbidden:** UI types of any kind; business decisions. This project performs
what it is asked and reports the outcome. A decision made here is a decision
taken away from the module that owns it (Rule 1).

---

## 3.5 Project 4 — DevServer.App

**Name:** `DevServer.App`

**Purpose:**
The WPF application — presentation, and the single composition root of the
solution.

**Responsibilities:**
- Views: layout, bindings, styles, templates (`10`: WPF + MVVM).
- ViewModels: UI state, commands, orchestration of module calls, presentation
  formatting, busy/error/progress state.
- The design system: tokens, typography scale, spacing system, component styles,
  Light and Dark themes.
- Application services that exist only to serve presentation: navigation,
  dialogs and confirmations, notifications, theming (Section 8).
- The Composition Root: dependency registration, lifetimes, startup sequence
  (Section 14), shutdown sequence (Section 15), global error handlers.

**Public responsibilities:**
- None. Nothing in the solution depends on this project. It is the top of the
  graph and the application entry point.

**Internal responsibilities:**
- View–ViewModel association and navigation.
- The concrete dependency graph — the only place in the solution that names
  concrete implementation types.
- Presentation-level state, formatting and culture handling.

**Forbidden:** business logic in views or code-behind; domain rules in
ViewModels; direct construction of Infrastructure types anywhere outside the
Composition Root.

---

## 3.6 Project 5 — DevServer.Tests

**Name:** `DevServer.Tests`

**Purpose:**
Automated verification of Domain, Application-workflow and Package-Definition
behavior, and of Infrastructure adapters exercisable without a live environment.

**Responsibilities:**
- Verify workflow ordering and Rule 6 conformance.
- Verify domain rules and validation.
- Verify declaration interpretation.
- Verify that operation results correctly report success, failure and partial
  completion (Rule 13).

**Public responsibilities:** none.

**Internal responsibilities:** substitute implementations of Core contracts;
fixtures; verification helpers.

**Status:** authorized. `12-TEST_ACCEPTANCE_SPECIFICATION.md` places unit and
integration tests outside its own scope and calls them implementation decisions,
so the project required a decision; **CR-9 is answered** (Section 21) and the
project exists.

**Mandatory content — architecture conformance.** Section 4.6 records that the
nine modules mostly live inside one project, so the compiler cannot enforce their
edges. C6, C7 and C9 are therefore enforced by **executable tests in this
project**, not by review: forbidden project references, forbidden layer
dependencies, module edges outside those `02` permits, and the appearance of any
named development tool inside `DevServer.Core` **or `DevServer.Packages`**
(Section 5.6). Section 6.14 supplies the code-level mapping that makes the module
and layer checks computable. A violation fails the build. This is the
only mechanism in the solution that makes Section 20.4's per-phase re-validation
repeatable rather than dependent on a reviewer's memory.

---

# 4. Project Dependency Diagram

## 4.1 Dependency Direction

Dependencies point **inward, toward `DevServer.Core`**, and never outward. The
Core is the most stable element in the solution and the one every other project
agrees on.

## 4.2 Diagram

```
                        ┌──────────────────────────┐
                        │      DevServer.App       │
                        │  Presentation + Root     │
                        └───────────┬──────────────┘
                                    │
                 ┌──────────────────┼──────────────────┐
                 │                  │                  │
                 v                  │                  v
   ┌──────────────────────────┐     │     ┌──────────────────────────┐
   │ DevServer.Infrastructure │     │     │    DevServer.Packages    │
   │   Platform adapters      │─────┼────>│   Package definition     │
   └───────────┬──────────────┘     │     └───────────┬──────────────┘
               │                    │                 │
               │                    v                 │
               │      ┌──────────────────────────┐    │
               └─────>│      DevServer.Core      │<───┘
                      │ Domain · Contracts ·     │
                      │ Workflows                │
                      └──────────────────────────┘
                            depends on nothing
```

Arrows denote "references". All arrows terminate at `DevServer.Core`, directly or
transitively. There is no path from `DevServer.Core` to any other project.

## 4.3 Reference Matrix

| From ↓ / To → | Core | Packages | Infrastructure | App |
|---|:--:|:--:|:--:|:--:|
| **DevServer.Core** | — | ✗ | ✗ | ✗ |
| **DevServer.Packages** | ✓ | — | ✗ | ✗ |
| **DevServer.Infrastructure** | ✓ | ✓ | — | ✗ |
| **DevServer.App** | ✓ | ✓ | ✓ | — |
| **DevServer.Tests** | ✓ | ✓ | ✓ | ✓ |

## 4.4 Justification of Each Permitted Reference

| Reference | Why it is permitted |
|---|---|
| Packages → Core | Package declarations are expressed in the domain vocabulary and implement Core contracts |
| Infrastructure → Core | Infrastructure exists to implement Core contracts; it must see them |
| Infrastructure → Packages | Executing a package operation means executing the generic steps that the Package layer resolved |
| App → Core | ViewModels consume module contracts and the domain vocabulary |
| App → Packages | The Composition Root registers catalog services |
| App → Infrastructure | The Composition Root registers concrete implementations |

## 4.5 Justification of Each Prohibition

| Prohibition | Why |
|---|---|
| Core → anything | Rule 3. If the Core can see a technology, sooner or later it will use one |
| Packages → Infrastructure | Would let declaration interpretation perform IO, merging two responsibilities (Rule 1) and making package behavior untestable without a machine |
| Infrastructure → App | Would invert the graph and pull UI concerns into services |
| Any → App | `DevServer.App` is the top of the graph; anything depending on it would create a cycle through the Composition Root |
| Any cycle, at any level | Prohibited by `02-SYSTEM_ARCHITECTURE.md` |

## 4.6 Module-Level Dependency Rule

Project-level acyclicity is necessary but not sufficient: the nine modules mostly
live inside one project, so the compiler cannot enforce their edges. The
permitted module-to-module edges are **exactly those listed in
`02-SYSTEM_ARCHITECTURE.md`** and reproduced in Section 6.11. No other edge may be
created. A need for a new edge is an architecture change and requires a document
change first (Rule 15).

---

# 5. Layered Architecture

## 5.1 The Layers

Six layers plus one cross-cutting concern. Numbering runs from the outside in and
is a **naming convention only**. It is deliberately *not* the dependency rule:
L2 and L1 both depend on L3, which is a lower number depending on a higher one.
The authoritative dependency rules are the per-layer "allowed / forbidden" lists
in Sections 5.2–5.9, summarized in Section 5.10 and reflected at project level in
the matrix of Section 4.3. C9 refers to those lists, never to the numbering.

| # | Layer | Owning project |
|---|---|---|
| L6 | Presentation — View | `DevServer.App` |
| L5 | Presentation Logic — ViewModel | `DevServer.App` |
| L4 | Application — module workflows and orchestration | `DevServer.Core` |
| L3 | Domain — concepts, rules, contracts | `DevServer.Core` |
| L2 | Package Definition | `DevServer.Packages` |
| L1 | Infrastructure — platform adapters | `DevServer.Infrastructure` |
| CR | Composition Root | `DevServer.App` |
| X | Cross-cutting abstractions — logging, error model, results | `DevServer.Core` |

L2 and L1 sit *below* L3 in project terms but *outside* it in dependency terms:
they depend on the Domain and implement its contracts. The Domain never depends
on them. This is the dependency inversion that makes Rule 3 structural.

---

## 5.2 L6 — Presentation (View)

**Responsibility:** render state and route user intent. Layout, bindings, styles,
templates, visual behavior, theming, accessibility. Code-behind is limited to
view wiring — initialization, focus, scroll position.

**Allowed dependencies:** L5 (through binding and commands only); the design
system resources.

**Forbidden dependencies:** L4, L3, L2, L1 — a view never calls a module, a
workflow or a service. Also forbidden: business logic, application state,
decisions of any kind, and hardcoded visual values (`11`, Usability).

---

## 5.3 L5 — Presentation Logic (ViewModel)

**Responsibility:** hold UI state; expose commands; call module contracts;
translate domain results into presentation state; expose busy, progress, error
and validation state; enforce that long operations remain cancellable.

**Allowed dependencies:** L4 and L3 (module contracts and the domain
vocabulary); application services from Section 8 through their contracts;
cross-cutting abstractions.

**Forbidden dependencies:** L1 and L2 directly — a ViewModel never touches
storage, the file system, processes, transport or the catalog. Also forbidden:
any UI framework type (windows, dialogs, message boxes, brushes), and any domain
rule that belongs to a module.

---

## 5.4 L4 — Application (Module Workflows)

**Responsibility:** orchestrate. This layer owns the nine modules of `02` and the
ordered workflows Rule 6 requires. It decides *what happens in what order*,
verifies preconditions, invokes outward capabilities through contracts, assembles
results, and guarantees that partial completion is reported (Rule 13).

**Allowed dependencies:** L3 (domain concepts and contracts); cross-cutting
abstractions; other modules **only along the edges `02` permits**.

**Forbidden dependencies:** L5 and L6 — a workflow never knows a view exists, is
never given a UI callback, and never blocks on user interaction except through a
declared approval contract (`07`, Repair Approval). Also forbidden: L1 and L2
concrete types — only their contracts.

---

## 5.5 L3 — Domain

**Responsibility:** the vocabulary and the invariants. Concepts, states,
transitions, validation rules, the result and error model, and the contracts that
every other layer speaks through.

This includes the **interaction contracts a workflow itself requires** — first
among them the repair-approval contract of `07-DIAGNOSTICS_AND_REPAIR.md`. Such a
contract is declared here, in L3, because its consumer is an L4 workflow inside
`DevServer.Core`, and L4 may not depend on L5. An interaction contract declares
*what decision the workflow needs* and carries no UI type, no dialog, no window
and no presentation vocabulary; L6 realizes it. See Sections 6.12, 7.2 rule 5 and
8.2 Category C.

**Allowed dependencies:** the base class library only.

**Forbidden dependencies:** everything else — every other layer, every external
library, and every named development tool (Rule 3). This layer is where an
accidental reference does the most damage and where it is easiest to prevent.

---

## 5.6 L2 — Package Definition

**Responsibility:** the shape of a package declaration, its validation, the
catalog, **the composition of the request a package operation takes**, and the
resolution of a declared operation into generic ordered steps.

**Resolution happens in two moments, not one.** An operation whose steps act on a
retrieved artifact is *planned* before approval and *resolved* after retrieval,
because Section 12.5 places retrieval after consent and no resolved step can exist
before the artifact does. The plan the Core holds carries identity, revision and a
projection of what will happen — never the declaration. This is not a refinement:
the earlier shape, in which a caller handed the Core already-resolved steps, could
not be satisfied by any caller, because the artifact path a step needs is produced
inside the operation that consumes the step.

**Allowed dependencies:** L3 and cross-cutting abstractions. This layer may also
name the request and report types published by a module's contract where a contract
declared in L3 requires it — the position `IProjectStore` already occupies. It never
depends on a workflow.

**Forbidden dependencies:** L1 (no IO), L4, L5, L6. Also forbidden: any branch
keyed on a specific tool's identity. If such a branch is ever needed, the
declaration format is insufficient and must be revised — the fix belongs in the
format, never in the interpreter.

Two clarifications, because this rule is the one most likely to be read too
loosely or too strictly:

- **A branch on a declared *kind* is not a branch on a tool.** CR-1 resolved to the
  closed-set outcome of Section 2.2, so this layer **does** select among a finite,
  enumerated set of generic step kinds — six of them, defined in
  `17-PACKAGE_DECLARATION.md` §3.5. What remains forbidden is any branch whose
  condition names a tool: its identifier, its executable, its service name or its
  vendor. The test is textual and mechanical: no tool name appears in this layer.
  The scan of Section 3.6 therefore covers **both** `DevServer.Core` and
  `DevServer.Packages`. Restricting it to the Core would leave it unenforced in
  the one layer where a per-tool branch is most tempting, which is the layer this
  rule exists for.
- **A declaration is interpreted, never executed.** This layer resolves a
  declaration into ordered *step descriptions* that L1 carries out. It never
  produces a command string for a shell, and a declaration that carries one is
  invalid — Section 18.3, C38.

---

## 5.7 L1 — Infrastructure

**Responsibility:** everything outside the process — storage, files, processes,
services, network, operating-system inspection, logging sinks. Implements L3
contracts and executes L2-resolved steps.

**Allowed dependencies:** L3, L2, cross-cutting abstractions, approved external
libraries.

**Forbidden dependencies:** L4, L5, L6. Also forbidden: making business
decisions, choosing between alternative outcomes, or suppressing failures.
Infrastructure reports; it does not decide.

---

## 5.8 CR — Composition Root

**Responsibility:** assemble the application. Register every contract to its
implementation, apply lifetimes, initialize logging and error handling, run the
startup sequence, run the shutdown sequence.

**Allowed dependencies:** all layers — this is the only place with that
privilege, and it exists precisely so that no other place needs it.

**Forbidden:** containing any logic other than composition. A decision made in
the Composition Root is a decision that has escaped its module.

---

## 5.9 X — Cross-Cutting Abstractions

**Responsibility:** logging, the operation-result model, the error model,
cancellation and progress reporting. Declared in L3 as abstractions so that every
layer can use them without depending on any implementation.

**Allowed dependencies:** none beyond the base class library.

**Forbidden:** naming a concrete logging product, storage technology or UI type.
Their implementations live in L1 and are wired in the Composition Root — this is
what keeps `10`'s "logging technology is implementation-defined" genuinely true.

---

## 5.10 Layer Dependency Summary

```
   L6 View
     │ (binding / commands only)
     v
   L5 ViewModel
     │
     v
   L4 Application (modules, workflows)
     │
     v
   L3 Domain  <───── implemented by ─────  L2 Package Definition
     ^                                            ^
     └────────── implemented by ─────────── L1 Infrastructure

   CR Composition Root ──── wires all of the above (one direction only: it
                            knows them; none of them knows it)
   X  Cross-cutting abstractions declared in L3, used by all, implemented in L1
```

---

# 6. Module Organization

The modules are those of `02-SYSTEM_ARCHITECTURE.md`, unchanged. Section 6.1–6.9
restates each one's contract position; Section 6.12 lists the supporting
architectural components that are not modules.

## 6.1 Project Manager

**Purpose:** manage local development projects (`04-PROJECT_SYSTEM.md`).
**Responsibilities:** registration; import of existing projects without modifying
project files; project type identification with manual fallback; per-project
configuration isolation; required-package verification before start; start, stop,
restart; status reporting; removal without deleting user files unless explicitly
requested.
**Owner layer:** L4, on L3 concepts. Persistence and project inspection are L1.
**Dependencies:** Package Manager, Service Manager, Environment Manager (per `02`, CR-2).

**~~Edges declared in this build: two — the Package Manager and the Environment
Manager.~~ Corrected 2026-08-13 — all three permitted edges are now drawn.** `02`
permits the first two named above; the third, to the Environment Manager, is CR-2's
own (§6.10), drawn for the first time by `ProjectEnvironmentAssigner`. The Service
Manager edge was permitted from the start and had no caller until CR-43 was
answered; `ProjectStarter` is now that caller, and it is deliberately the edge —
not the capability contract — that starts and stops, because the edge is what
carries `ServiceRequester.ForProject` on every start, the record CR-4 reads at exit
to stop only what this application started. The edge list itself did not grow: that
was the whole point of CR-43's answer (§21). The Package Manager edge is what required-package
verification needs (slice 3.7), and it carries **a question, not a command**: of
that module's nine operations this one uses `StatusAsync` alone, so nothing on any
path here can install, update, repair or remove a Package. `04` asks for Packages
to be *verified* before a Project starts, and a module able to install them would
eventually be asked to. The Environment Manager edge is the same shape: it uses
`CanAssignAsync` alone, reusing CR-15's compatibility answer rather than
re-deriving it.

**Not implemented, and why:**

| Responsibility | State |
|---|---|
| Registration, import without modification, per-project configuration, **required-package verification**, **Environment assignment (CR-24)**, removal | Built |
| **Project type identification** | **Built 2026-12-23** — CR-26. The marks are shipped data in `Content/ProjectTypes.json`, tried in order. It suggests; the user decides. |
| Start, stop, restart | **Workflow built 2026-08-13** — `ProjectStarter`, on CR-43's answer (`IProjectServiceResolver` resolves the Project's services) and CR-46's (`ServiceSweep` derives the order and contains a failure). What remains is not a decision and not a workflow: it is reachability from a screen, which is what `13` §5.3 rule 5 requires of a Kind C slice before 3.8 may be called finished |
| Status reporting | **Three of `04`'s four states as of 2026-08-13.** `Registered`, `Running` and `Stopped` are answered, observed from the Service Manager rather than remembered from a start — a stored status is wrong the moment anything else touches the machine. `Failed` remains unreachable in this build, kept in the enumeration because `04` is locked, documented as unreachable, and asserted so by a test rather than left to be noticed |

**Verification is published as its own operation rather than folded into starting.**
`04` says required Packages are verified *before* the Project starts; slice 3.7 is
the verification and slice 3.8 is the start. Separating them is what lets the answer
exist at all with CR-3 open — a user can be told their Project cannot run, and
exactly which Packages are missing and why, months before anything can run it.

The answer is deliberately **not** a Project status. `04`'s four states are
Registered, Running, Stopped and Failed, and none of them means "cannot run yet" —
an Environment has `Incomplete` for that and a Project does not. Reporting `Failed`
for unmet requirements would say something went wrong when nothing has happened at
all. It also reuses `PackageRequirement`, `UnmetRequirement` and `UnmetReason`
rather than describing the same finding a third time: one definition of "a usable
version" for the installed check, the Environment's compatibility check (CR-15) and
this one, so a user is never told a version is usable in one screen and not another.

**~~A Project's requirements are stored, and a Project's Environment is not.~~
Corrected 2026-08-06 — both are now stored.** `04` says a Project references the
development environment required to run it, and CR-24 settled the direction (a
Project knows its Environment); what was missing was never the decision, only the
field, and `ProjectEnvironmentAssigner` is where it landed — asking
`CanAssignAsync` through the edge above and, on a compatible answer, writing
migration 7's `RegisteredProject.EnvironmentId` (nullable, because a Project is
registered before it is assigned one). This closes the gap this paragraph used to
record. What CR-24 answered and this build never revisited: whether the reference
runs the other way. It does not — an Environment still holds no reference to a
Project, and reading "which Projects use this Environment" stays a query,
never a stored back-reference (§6.10).

The type is an **opaque validated identifier**, not an enumeration of PHP, Node.js
and the rest. `04` introduces its four types with "Examples include", and a closed
enumeration would put tool names in the Core — Rule 3, which the conformance suite
checks and which rejected the first shape written here. Supporting another kind of
Project is therefore a data addition (§2.2), as it already is for a Package.

## 6.2 Package Manager

**Purpose:** manage the Package lifecycle (`03-PACKAGE_SYSTEM.md`).
**Responsibilities:** install, remove, update, repair; version identification;
health status reporting; dependency verification; compatibility checking;
discovery of tools already installed on the operating system; enforcement of the
Rule 6 workflow for every operation without exception.
**Owner layer:** L4, consuming L2 declarations and L1 execution through
contracts.
**Dependencies:** Version Manager, Configuration Manager, Repository Manager
(per `02`).

## 6.3 Service Manager

**Purpose:** control local services.
**Responsibilities:** start, stop and report the state of the controllable
services a Package exposes; detect unexpected termination; report state
transitions.
**Owner layer:** L4 contract and policy; L1 mechanism.
**Dependencies:** none among the modules — it is a leaf in the module graph, and it stays
one: everything it needs about a Package arrives as an argument, and everything it needs
from the machine is an outward capability.
**Mechanism — CR-3, answered 2026-08-01:** a controllable service is a **registered Windows
service**. It may start at boot and it keeps running after this application closes.
Registration and deregistration go through the elevated helper and nowhere else, and are
acts of the *operation* that owns them — an installation, a repair, a removal — never of
this module, which `02` gives no edge from the Package Manager to.
**Trigger — CR-16, answered 2026-08-01:** nothing starts implicitly. There is a control,
the user uses it, and this module **records who asked** — the fact CR-4 needs, established
at the start rather than reconstructed at the end.
**On exit — CR-4 revision 2:** a registered service is **left alone**. Windows owns its
lifetime and its start type belongs to the user; §15.4 records what that makes stage 4.
**Crash detection — CR-34 consequence 4:** the host is watched, not trusted to be alive.
A service this session started and that the machine now reports stopped is reported as
having terminated unexpectedly, because a screen saying "running" over a dead service is
worse than one that never started.

## 6.4 Version Manager

**Purpose:** manage multiple versions of a Package.
**Responsibilities:** enumerate installed versions; keep versions isolated so an
operation on one never disturbs another; resolve which version a consumer
receives; report version state.
**Owner layer:** L4 rules; L1 on-disk layout and persistence.
**Dependencies:** used by Package Manager; depends on no module.

## 6.5 Configuration Manager

**Purpose:** manage the three configuration levels
(`05-CONFIGURATION_SYSTEM.md`).
**Responsibilities:** load on demand; validate before applying; persist across
sessions; reject invalid values; report invalid configuration without applying
it; maintain isolation between projects and between packages.
**Owner layer:** L4 policy and validation; L1 storage.
**Dependencies:** used by Package Manager and Health Manager; depends on no
module.
**Undetermined:** the authoritative store for Project and Package configuration —
**CR-5**.

## 6.6 Repository Manager

**Purpose:** discover and retrieve Packages (`06-REPOSITORY_SYSTEM.md`).
**Responsibilities:** search configured repositories; list available versions;
retrieve artifacts; report availability and failures; never install, configure,
start or modify anything.
**Owner layer:** L4 contract; L2 repository definitions; L1 transport and cache.
**Dependencies:** used by Package Manager; depends on no module.
**Undetermined:** the definition of the Official Repository — **CR-6**.

## 6.7 Health Manager

**Purpose:** diagnose the environment (`07-DIAGNOSTICS_AND_REPAIR.md`).
**Responsibilities:** detect problems in the five specified categories; produce
results carrying description, severity, affected component and recommended repair
where one exists; never modify anything.
**Owner layer:** L4 rules; L1 probing.
**Dependencies:** Configuration Manager, Service Manager, Package Manager
(per `02`).

## 6.8 Repair Manager

**Purpose:** repair supported problems.
**Responsibilities:** execute supported repairs scoped strictly to the components
related to the reported issue; require explicit user approval before any
environment-modifying operation; verify afterwards whether the issue was
resolved; on failure, preserve the environment as safely as possible and report.
**Owner layer:** L4 workflow; L1 execution.
**Dependencies:** Health Manager, Package Manager, Service Manager (per `02`).

## 6.9 Logging Manager

**Purpose:** record application events and operations.
**Responsibilities:** receive events from every module; record them in structured
form; remain replaceable.
**Owner layer:** abstraction in X/L3; sink in L1; initialization in the
Composition Root.
**Dependencies:** none. Every module depends on the logging abstraction; the
Logging Manager depends on no module. This is what keeps `02`'s "receives events
from all modules" from becoming a dependency cycle.

## 6.10 Environment Manager

**Purpose:** define, validate and report Development Environments
(`05-ENVIRONMENT_SYSTEM.md`).
**Responsibilities:** create and name an Environment; hold the Packages and versions
it supplies; validate that those are installed and usable; report its status; decide
whether a Project is compatible with it; activate and deactivate it. ~~Never
installs, configures or starts anything.~~ **Corrected 2026-08-13 — it never
installs or configures anything, and it does start:** `05` always listed Activate
and Deactivate, and CR-46's answer made them buildable (below).
**Owner layer:** L4 contract; L1 storage.
**Dependencies:** Package Manager, for the one question it cannot answer itself —
whether a required Package is installed at a usable version. Used by the Project
Manager. Starting and stopping go through a capability contract rather than a
second edge — `ISuppliedServiceControl`, below.

**CR-2 is answered: a tenth module, not a responsibility folded into the Project
Manager.** The reason is CR-24's answer. An Environment is **shared** — several
Projects may reference one — and a thing several Projects share cannot be a part of
any one of them. Folding it into the Project Manager would give that module two
subjects and make "start this Project" and "activate this Environment" the same code
path, when deactivating an Environment affects every Project that references it.

`02-SYSTEM_ARCHITECTURE.md` is approved at version 1.0 and lists nine modules. This
section is the tenth, recorded here rather than by editing a locked document; `02`
needs a revision to match, and until it has one **this section is the authority for
the Environment Manager's edges** and the conformance suite checks against it.

**~~Activation is not implemented.~~ Corrected 2026-08-13 — CR-46 was answered and
the workflow was built the same day.** `05` lists Activate and Deactivate, and both
mean starting and stopping the services the Environment's Packages expose. What was
missing was never the mechanism — CR-3 settled that, and the Service Manager can
start a registered Windows service — but the three things an *ordered start of
several* needs and no document stated. All three now have answers, and
`EnvironmentActivator` is where they land: the order is derived topologically from
the declared dependencies (CR-46(a)), a failure stops the failing service and its
dependency closure while everything independent of it keeps running (CR-46(b)), and
a partly activated Environment reports `Stopped` through the mapping
`EnvironmentValidator.Observe` already made (CR-46(c)). The refusal code
`environment.activation_unavailable` was **retired** with the answer, because it
existed only to say this question was open; the outcome now carries codes that name
what actually happened.

**What activation cost this module, and what it deliberately did not.** §6.11 gives
the Environment Manager exactly one edge — the Package Manager — and starting a
service is not it. Rather than granting a second edge, activation acts through
`ISuppliedServiceControl`, a Category A capability contract belonging to no module,
taking the `PackageId` and version a `SuppliedPackage` already carries so that no
Service Manager type appears in this module at all. That contract is a **disclosed
consequence of CR-43's answer, not something the owner named** — it is recorded as
such in §21. The alternative remains one line of `ModuleEdgeTests` away if the owner
would rather draw the edge. The responsibilities above still hold: this module
starts and stops what its Environment supplies, and installs and configures nothing.

**~~A Project's requirements are stored, and a Project's Environment is not… it is
a gap in `13`, not a decision.~~ Corrected 2026-08-06 — closed.** The reference now
has a place to live: `RegisteredProject.EnvironmentId` (migration 7), written by
`ProjectEnvironmentAssigner` (§6.1) through `CanAssignAsync` above — the same
question this section already answered, kept to one definition rather than
re-derived at the Project Manager. What was still open, and named rather than
assumed, was **CR-43**: assigning is not starting, and starting a Project's
components through its Environment needs facts (an `InstallationRecord`, resolved
configuration) that live behind edges §6.11 does not grant the Project Manager.
**Answered 2026-08-13** — those facts arrive through a Category A capability
contract, `IProjectServiceResolver`, belonging to no module, so §6.11 stays as
drawn and the Project Manager gains nothing. ~~Unbuilt, and no longer undecided.~~
**Corrected 2026-08-13 — built the same day**, in `ProjectStarter` (§6.1), which
resolves through that contract and then acts through the Service Manager edge §6.11
had always granted. The remaining distance to a finished slice is a screen, not a
decision: `13` §5.3 rule 5 keeps slices 3.8 and 3.9 open until a user can reach
this in the running application.


**Unassigned is not unscheduled.** Not knowing *which* module owns these
responsibilities does not reduce the amount of work they represent, and leaving
them out of the plan makes Phase 3 look smaller than it is. The scope is fixed by
`05-ENVIRONMENT_SYSTEM.md` regardless of the owner:

- **Five operations** — create, assign to a Project, validate, activate,
  deactivate.
- **Five states** — the full set that document defines, including the running and
  stopped states. Section 14.5 of `docs/history/13-IMPLEMENTATION_PLAN.md` previously listed
  only the three validation outcomes; that was an omission, now corrected.
- **Validation before Project start**, which `04` and `08` Workflow 4 both
  require.

`docs/history/13-IMPLEMENTATION_PLAN.md` therefore carries these as a **conditional Phase 3
slice**: sized and sequenced now, assigned to a module the moment CR-2 is
answered. What CR-2 decides is the owner, not the existence of the work.

## 6.11 Module Relationship Diagram (reproduced from `02`)

```
   Project Manager ──> Package Manager ──> Repository Manager
        │                    │
        │                    ├──> Version Manager
        │                    └──> Configuration Manager
        └──> Service Manager

   Health Manager ──> Configuration Manager
                 ├──> Service Manager
                 └──> Package Manager

   Repair Manager ──> Health Manager
                 ├──> Package Manager
                 └──> Service Manager

   Logging Manager  <── events from all modules (abstraction only, no
                        reverse dependency)
```

These are the **only** permitted module-to-module edges `02` grants — `02` predates
the Environment Manager entirely, so it has no opinion on it either way, and `02`
still needs the revision §6.10 already flags. Until then, the tenth module's edges
are §6.10's own text, not this diagram, and are added here only for the reader who
came to this section looking for the whole graph in one place:

```
   Project Manager ──> Environment Manager ──> Package Manager
```

`Project Manager ──> Environment Manager` is CR-2's edge, drawn for the first time
by `ProjectEnvironmentAssigner` (§6.1); `Environment Manager ──> Package Manager`
is the one question the tenth module cannot answer itself (§6.10). Conformance is
checked against `ModuleEdgeTests.PermittedEdges`, which is authoritative over both
blocks above — a diagram is read by people, that dictionary is read by the build.

## 6.12 Supporting Architectural Components

Not modules, and not features — the structural elements the specifications imply.

| Component | Purpose | Owner layer |
|---|---|---|
| Persistence | Operational data access, transactions, schema versioning | L1 |
| Configuration Store | JSON read/write, atomic replacement, corrupt-file recovery | L1 |
| File System Services | Install roots, versioned layout, path resolution and containment | L1 |
| Process Services | Launch, observe, terminate external processes | L1 |
| Transport | Artifact retrieval, isolated per `06`'s transport-independence rule | L1 |
| Catalog | Declaration loading, validation, lookup | L2 |
| Composition Root | Registration, lifetimes, startup, shutdown | CR |
| Shell & Navigation | Single-window shell and view switching behind a contract | L5/L6 |
| Design System | Tokens, typography, spacing, component styles, both themes | L6 |
| Dialog / Notification | Presentation-initiated interaction behind contracts, so L5 stays free of UI types | L5 contract, L6 realization |
| **Workflow interaction (approval)** | The decision an L4 workflow must obtain before it may proceed — repair approval above all (`07`) | **L3 contract**, L6 realization |
| Backup / Restore point | Capture and restore of the state a modifying operation is about to change, so Rule 13's "safe recovery" has a mechanism | L3 contract, L1 realization |

The last two rows are corrections, and each fixes a defect rather than adding a
feature:

- **Approval is not a dialog service.** Its consumer is the Repair Manager, an L4
  workflow inside `DevServer.Core`; L4 cannot depend on L5 (Section 5.4), and
  `DevServer.Core` cannot reference `DevServer.App` (Section 4.3, C2). Declaring
  approval in L5 left the one contract `07` mandates with nowhere legal to live,
  and the practical result would be a ViewModel that asks the user *before*
  calling the workflow — making the destructive path the only unverifiable one,
  which is exactly what Section 7.2 rule 5 forbids. It is an L3 interaction
  contract (Section 5.5).
- **Rule 13 needs a mechanism, not an adjective.** `07` requires the environment
  to be "preserved as safely as possible" on failure and Rule 13 requires safe
  recovery. Preservation with no captured prior state is a wish. What must be
  captured, and for which operations, is **CR-23**.

## 6.13 Published Contract Surface

C7 requires that modules communicate **only through published contracts**, and
G1 requires that no requirement is left unowned. Neither is checkable while the
contracts are referred to collectively and never enumerated: "published" has no
meaning if nothing was ever published.

This section closes that gap. It names each contract, its responsibility and its
home. It deliberately does **not** give members, signatures or types — that
remains outside this document's scope (Section 1.3). The purpose is that a
reviewer can ask "which contract owns this requirement?" and get an answer, and
that a contract appearing in code without appearing here is visible as an
undocumented architectural decision (Rule 15, C34).

**One contract per module (L3, `DevServer.Core`), consumed by L4 and L5:**

| Module | Contract responsibility |
|---|---|
| Project Manager | Register, import, identify, configure, validate, start, stop, restart, report and remove a Project |
| Package Manager | Install, update, repair, remove, discover, verify dependencies and report the state of a Package, each through its Rule 6 workflow |
| Service Manager | Start, stop and report the state of a controllable service exposed by a Package |
| Version Manager | Enumerate installed versions, select the resolved version, keep versions isolated |
| Configuration Manager | Load, validate, apply and persist each of the three configuration levels of `05-CONFIGURATION_SYSTEM.md` |
| Repository Manager | Search, list versions, report availability and retrieve an artifact — never install, configure, start or modify (`06`) |
| Health Manager | Execute the five diagnostic categories of `07` and produce findings with severity, affected component and recommended repair |
| Repair Manager | Execute an approved repair restricted to the affected components, then verify with the detection rule that produced the finding |
| Logging Manager | Record structured events; consumed by every module as an abstraction, with no reverse dependency (Section 6.9) |

**Outward capability contracts (declared L3, implemented L1 — Section 8.2
Category A):** operational store, configuration store, file system, process
control, transport, environment inspection, clock, logging sink, **user search
path** (CR-30 — the user's own `PATH`, written under `HKEY_CURRENT_USER`),
**machine search path** (CR-13 revision 2 and CR-32 — written through the elevated helper)
and **service registry** (CR-3 — registering, deregistering, reading, starting and stopping
a Windows service; the first two go through the elevated helper and nowhere else).

**Two more were added 2026-08-13, both on CR-43's answer** (§21), and both registered by
`AddCapabilities` alongside the rest: **project service resolution**
(`IProjectServiceResolver` — given a Project, the services it runs on, in start order) and
**supplied service control** (`ISuppliedServiceControl` — start or stop the service one
supplied Package exposes, named by identity and version). They are listed here rather than
among the modules above because they are deliberately not modules; reading them as an
eleventh and twelfth is the misreading §6 is arranged to prevent. The second was **not named
by the owner** — it is a disclosed consequence of the first, recorded as such in §21, because
the Environment Manager has no Service Manager edge either and CR-46's activation must start
what an Environment supplies.

The service registry is a capability rather than the Service Manager's own contract, and the
distinction is load-bearing rather than tidy. CR-3(a) requires a **removal** to deregister,
removal is the Package Manager's, and §6.11 draws no edge from the Package Manager to the
Service Manager. A capability both modules may use is the arrangement the search path already
has; an edge invented to make the work fit would be the erosion the conformance suite exists
to catch.

**Cross-cutting contracts (L3, Section 5.9):** operation result and error model,
progress reporting, cancellation.

**Interaction contracts (L3, Section 5.5):** workflow approval — a decision the
workflow must obtain from a person before it may proceed.

**Recovery contracts (declared L3, implemented L1):** restore-point capture and
restore (subject to **CR-23**). These are not interaction contracts: nobody is
asked anything. They are outward capabilities in the sense of Category A, listed
separately only because Rule 13 gives them a status the other capabilities do not
have — an operation that modifies state may not proceed without one.

**Package definition contracts (L2, Section 8.2 Category B):** catalog access,
declaration validation, resolution of a declared operation into ordered generic
steps, and the **projections** this layer owes the Core because only it may read a
declaration — the ports an installation will bind, the requirements it declares, the values
its operations substitute, and **the controllable service it exposes** (CR-3). A projection
answers in the Core's own vocabulary and never in the declaration's, which is what keeps
Rule 3 structural rather than observed.

**Application service contracts (L5, Section 8.2 Category C):** navigation,
dialog, notification, theming, presentation culture. These serve the user
interface only; no workflow depends on them.

**Rule.** A contract that does not appear in one of these groups does not exist
architecturally. Adding one is an architecture change and is documented here
first (Rule 15).

## 6.14 Module Identity in Code

Section 4.6 records that the nine modules mostly live inside one project, so the
compiler cannot enforce their edges, and Section 3.6 requires C6, C7 and C9 to be
enforced by executable checks instead. Those two statements do not compose: a
check cannot ask "does Repair Manager call Repository Manager" unless something
tells it which code *is* Repair Manager. Without this section, C6 and C7 are
constraints with the appearance of a mechanism, which is worse than constraints
with none — the gate passes and the erosion continues.

This section supplies the missing mapping. It is a **structural convention, not
code**: it says where a module lives, not what it contains.

**Rule 1 — one namespace per module.** Each of the nine modules of `02` occupies
exactly one namespace, named for the module, plus namespaces nested beneath it.
No type belonging to a module lives outside that namespace, and no type belonging
to another module lives inside it. The nine names are those of `02`, unchanged.

**Rule 2 — contracts are separated from realizations by position.** A module's
published contract (Section 6.13) lives directly in the module's namespace. Its
workflow and internal types live in a nested namespace. Anything reached from
outside the module is therefore in a single, enumerable place.

**Rule 3 — the outward capability contracts live outside the module
namespaces.** They belong to no module; every module may depend on them
(Section 8.2 Category A). Their home is one named cross-cutting namespace,
alongside the result and error model of Section 5.9.

**Rule 3a — the domain vocabulary belongs to no module either.** Package,
Project, Environment, the states, the diagnostic result, severity — these are L3
concepts shared by every module (Section 3.2), and they live in one named domain
namespace outside all nine. Without this the convention contradicts itself: a
Service Manager contract that speaks of a service "exposed by a Package"
(Section 6.13) would reference a type inside the Package Manager namespace and
raise a module-edge violation for code this document requires. Shared vocabulary
is not a dependency between modules.

**Rule 3b — the presentation layers are named namespaces too.** L5 and L6 share
one project, so the compiler separates neither. Each gets its own namespace, and
a reference from the L5 namespace to any user-interface framework type is a C9
violation — which is what makes rule 7.2/2 ("a ViewModel never owns a UI type")
detectable rather than aspirational. This is the check that catches a confirmation
dialog opened from inside a ViewModel, the exact defect Sections 5.5, 6.12 and
8.2 were corrected to prevent.

**Rule 4 — a dependency is any type reference across a module namespace
boundary.** This is what makes C6 computable: the edge set of the running code is
the set of cross-namespace references between module namespaces, and it must be
exactly the set drawn in Section 6.11 — no more, and no reversed direction.

**Rule 5 — a cross-module reference to anything other than the target's
published contract is a C7 violation.** Combined with Rule 2 this is decidable —
but only if the module namespace root is *closed*, which Rule 5a supplies.

**Rule 5a — the root of a module namespace contains its published contract and
nothing else.** Position alone cannot define "published", because a developer who
needs to reach an internal type could satisfy the check by promoting that type one
namespace level and the violation would disappear. The check therefore compares
the root of each module namespace against **Section 6.13**: one contract per
module, by name. A type that appears in a root without appearing in that table
fails the build, and adding it means amending Section 6.13 first (Rule 15). This
is what makes C7 falsifiable rather than satisfiable-by-refactoring.

**Consequence.** C6, C7 and C9 become checks over assembly metadata that fail the
build (`13` slice 1.5). Layer rules resolve the same way, because Section 5
assigns each layer to a project or to a namespace already named here. A module
whose types are scattered across namespaces has not been implemented as
specified — that is a defect, not a formatting preference, because it removes the
only mechanism the solution has for detecting the erosion R11 describes.

**Why this belongs in this document.** Rule 15 requires the decision to precede
the code, and Section 1.3 excludes interface members and signatures — not the
question of where a module lives. A naming convention invented in the codebase to
make the tests writable would be exactly the undocumented architectural decision
C34 prohibits.

---

# 7. MVVM Organization

`10-TECHNOLOGY_STACK.md` mandates WPF with MVVM. `08-APPLICATION_WORKFLOW.md`
excludes user interface layout, navigation, visual design, window structure and
screen implementation from specification. This section therefore defines
**responsibility boundaries and communication rules only** — not screens.

## 7.1 Responsibility Definitions

### View

**Owns:** visual structure and appearance. Layout, bindings, styles, templates,
theme resources, animation, accessibility metadata, and view-only behavior such
as focus and scroll position.

**Never owns:** business logic, application state, service or module calls, or
decisions of any kind. If a view is making a choice, the choice is in the wrong
place.

### ViewModel

**Owns:** the state a view binds to, and the intent a view raises. UI state;
commands and their availability; orchestration of calls into module contracts;
translation of domain results into presentation state; busy, progress, error and
validation state; cancellation of long operations.

**Never owns:** domain rules (they belong to L4/L3), platform access (L1), or any
UI framework type. A ViewModel that references a window, a dialog or a brush has
crossed into the View layer and has become untestable in the process.

### Model

**Owns:** in this architecture, the "Model" is L3 + L4 — the domain concepts,
rules and module contracts, plus the workflows.

**Never owns:** presentation concerns. The domain carries no change-notification
obligation, no formatting, no culture handling and no awareness that a UI exists.

## 7.2 Communication Rules

1. **View → ViewModel: binding and commands only.** Data flows through bindings;
   intent flows through commands. A view never calls a ViewModel method
   imperatively when a command can express the action, because a command is
   bindable, testable, and can declare whether it is currently allowed.

2. **ViewModel → Model: contracts only.** A ViewModel calls module contracts. It
   never constructs an Infrastructure type, never opens a connection, never
   touches the file system, and never reaches the catalog directly.

3. **Model → ViewModel: return values and declared progress.** A workflow returns
   a result and may report progress through a declared reporting abstraction. It
   never holds a reference to a ViewModel, never raises UI events, and never
   calls back into presentation.

4. **ViewModel → View: state only.** The ViewModel changes state; the view reacts
   through binding. The ViewModel never manipulates visual elements.

5. **User interaction that a workflow requires is a contract, not a call.**
   `07-DIAGNOSTICS_AND_REPAIR.md` requires explicit user approval before an
   environment-modifying repair. That approval is expressed as an interaction
   contract **declared in L3** (Section 5.5) and satisfied at the presentation
   boundary — never as a dialog invoked from inside a ViewModel or a workflow.
   Otherwise the destructive path becomes the one path that cannot be verified.

   The layer matters, and getting it wrong defeats the rule. The contract cannot
   live in L5: its consumer is an L4 workflow, L4 may not depend on L5, and
   `DevServer.Core` may not reference `DevServer.App`. A contract placed in L5
   forces the ViewModel to obtain approval *before* invoking the workflow, which
   is the very arrangement this rule exists to prevent — the workflow then has no
   way to require approval, only a convention that someone asked first.

   Consequence for verification: a test can drive the workflow with an approval
   contract that refuses, and assert that nothing was modified.

6. **Domain objects are not bound directly to editable UI.** ViewModels expose
   presentation-shaped state. This keeps binding requirements from contaminating
   the domain and keeps accidental edits from reaching persisted state.

7. **No blocking on the UI thread.** All module operations are asynchronous;
   progress is visible; long operations are cancellable (`11`, Performance).

8. **UI-bound collections are mutated only on the UI thread.** Background results
   are marshalled before they reach bound state.

9. **One ViewModel per view**, plus shared bases for common state. A ViewModel
   does not outlive its view, and two open views never share one ViewModel
   instance.

10. **No visual value is hardcoded.** Colors, sizes, spacing and radii come from
    the design system, so **theming** works by construction: switching the theme
    swaps one resource set and no view is touched.

11. **Display scaling is a separate mechanism, and design tokens do not provide
    it.** Tokens make a value *replaceable*, not *scalable*; a token holding a
    fixed size is as wrong at 150% as a literal would be. Correct scaling
    requires three things the design system cannot supply on its own: the
    application declares per-monitor DPI awareness in its manifest, iconography
    is vector rather than raster, and layouts are verified at 100%, 125% and 150%
    including a monitor change while the window is open. `11` requires the
    interface to remain usable across supported displays; this rule is how that
    is met. Verification belongs to Phase 6 (`13`, slice 6.3).

12. **Layout direction and culture are structural, not a translation pass.**
    CR-7 is answered — Arabic and English with full right-to-left support — and an
    answered decision must produce a rule, or it changes nothing. Four
    consequences, each of which is expensive to retrofit and cheap to establish
    first:

    - **No view encodes a direction.** Layouts are expressed in leading/trailing
      terms rather than left/right, so mirroring is a property of the shell, not
      an edit to every screen. A view that positions by absolute side is a defect
      in right-to-left, and the defect is invisible until someone switches
      language.
    - **Direction is applied once, at the shell root**, before any view is
      constructed — never per view, which produces screens that disagree with each
      other.
    - **Culture is applied before the first window exists** (Section 14.2, stage
      8), so no message, date or number is ever briefly rendered in the wrong
      culture, and any startup failure after that stage is reported in the user's
      own language.
    - **Machine-readable values are not culture-formatted.** Paths, versions,
      identifiers, port numbers and log content stay invariant and left-to-right
      regardless of the interface language. A version number reordered by
      bidirectional text is unreadable, and a path reordered by it is wrong.

    No user-facing string is embedded in a view or a ViewModel; strings resolve
    from per-culture resources. This is what makes "the presentation layer decides
    how to say it" (Section 17.3, rule 5) achievable rather than aspirational.

## 7.3 View–ViewModel Association

A single-window shell hosts the current ViewModel; views are associated with
ViewModels declaratively; switching happens behind a navigation contract. The
architectural consequence: **no ViewModel ever creates or references a window**,
so window structure and navigation remain implementation decisions, exactly as
`08` intends.

---

# 8. Service Architecture

## 8.1 What "Service" Means Here

A service is a unit of behavior reached through a contract and supplied by
injection. Services are not modules: modules own domain responsibilities from
`02`; services provide capability. This section describes the service categories
and their lifetimes. It does not implement them.

## 8.2 Service Categories

### Category A — Domain capability contracts (declared L3, implemented L1)

The outward capabilities the modules require: operational persistence,
configuration storage, file system access, process control, transport,
environment inspection, logging, and time.

**Responsibility:** perform one external capability and report the outcome
faithfully. They make no business decision, choose between no alternatives, and
suppress no failure.

**This category is also how a boundary is crossed without granting a module edge**,
and CR-43's answer (§21, 2026-08-13) is the case that made the use explicit. A
module edge licenses one module to ask another arbitrary questions for the life of
the application; a capability contract states one question and answers only it, so
the asking module never learns the answering one exists and the conformance suite
still fails the build if it reaches further. `IDeclaredServiceSource` established
the shape for the Package Definition layer; `IProjectServiceResolver` and
`ISuppliedServiceControl` apply it between modules (§6.13). The test is whether the
contract could be answered by something other than the module that happens to
answer it today — if not, what is wanted is an edge, and it should be drawn and
reviewed as one.

### Category B — Package definition services (L2)

Catalog loading, declaration validation, and resolution of a declared operation
into generic ordered steps.

**Responsibility:** interpret declarations. They perform no IO and hold no
mutable application state.

### Category C — Application services (declared L5, realized L6)

Services that exist only because there is a user interface: navigation, dialogs,
notifications, theming, and presentation-level culture handling.

**Responsibility:** let ViewModels express interaction intent without referencing
any UI type. This is the mechanism that keeps rule 7.1 ("ViewModel never owns a
UI type") enforceable rather than aspirational.

**Excluded from this category: any interaction a workflow requires.** Repair
approval is *not* an application service. Its consumer is an L4 workflow, so
declaring it here would place it beyond the reach of the only code that needs it
(Sections 5.5, 6.12, 7.2 rule 5). The dividing test is who cannot proceed without
the answer: if it is a ViewModel, the contract belongs here; if it is a workflow,
it belongs in L3.

### Category D — Operation services (L4, transient)

A single execution of a workflow: one package operation, one diagnostic run, one
repair execution, one project start.

**Responsibility:** carry the state of exactly one execution, then end. They are
created per execution and never reused, because reuse would carry state between
operations and break Rule 12.

## 8.3 Service Lifetimes

| Lifetime | Applies to | Rationale |
|---|---|---|
| **Singleton** | Stateless services and services owning one application-wide resource: configuration service, logging, catalog, navigation, dialog, notification, theme | One instance is correct and cheap; they hold no per-operation state |
| **Transient** | Category D operation services; database units of work; anything carrying the state of one execution | State must not survive into the next execution (Rule 12) |
| **Per-view** | ViewModels bound to a view instance | A ViewModel must not outlive its view nor be shared between views |

## 8.4 Lifetime Rules

1. **Connections are never singletons.** They are acquired, used and released
   within one operation.
2. **A singleton never captures a transient.** A captured short-lived dependency
   silently becomes application-lived — a correctness defect, not a performance
   detail. Where a singleton needs a short-lived dependency, it receives a
   factory contract instead.
3. **Anything owning unmanaged resources, timers or subscriptions is disposable**,
   and its disposal is honored. A ViewModel that leaves the navigation stack
   while still subscribed is a leak (`11`: avoid unnecessary resource
   consumption).
4. **Service state is never used as a communication channel between modules.**
   Modules communicate through contracts and results, never through shared
   mutable service state — that would be an undeclared dependency (Rule 2) and
   would destroy predictability (Rule 12).

---

# 9. Dependency Injection Architecture

## 9.1 Role in the Architecture

Rule 2 requires independent modules communicating through well-defined
interfaces. Dependency injection is the mechanism that makes this **enforced at
construction time** rather than merely intended: a type declares what it needs,
and it cannot obtain anything it did not declare.

## 9.2 Service Registration

- There is **exactly one composition root**, in `DevServer.App`. It is the only
  place in the solution that names concrete implementation types, decides
  lifetimes, and knows the complete graph.
- Registration is **grouped per project**, so each project declares its own
  services and the root composes the groups. This keeps the root readable as the
  solution grows and prevents one project's implementation details from
  appearing in another project's registration.

| Registration group | Registers |
|---|---|
| Domain / Application | Module workflows and domain services with no platform dependency |
| Package Definition | Catalog, declaration validation, operation resolution |
| Infrastructure | Persistence, configuration store, file system, process, transport, inspection, logging sink |
| Application services | Navigation, dialogs, notifications, theming |
| Presentation | ViewModels |

- **Every contract has exactly one registered implementation** unless the
  specification genuinely requires alternatives — for example the two repository
  types of `06-REPOSITORY_SYSTEM.md`, which are selected through a declared
  resolution order (Section 12), not by ambient discovery.
- Registration is **complete before the first resolution**. Nothing is registered
  later, conditionally, or in response to user action.

## 9.3 Lifetime Rules

As Section 8.3 and 8.4. Restated as architectural constraints:

1. Lifetime is chosen deliberately per service and recorded, because a wrong
   lifetime is a correctness bug.
2. Singletons may not capture shorter-lived dependencies.
3. Operation-scoped services are transient.
4. Disposal is honored for everything disposable.

## 9.4 Resolution Rules

1. **Constructor injection of abstractions only.** A type declares its
   dependencies in its constructor. A type that takes a concrete implementation
   has bypassed Rule 2.
2. **No service location.** No type resolves its own dependencies from the
   container at runtime. Service location hides dependencies from the compiler
   and from the reader, and makes isolated verification impossible.
3. **The container is referenced only by the composition root.** It is not passed
   around, not stored in a static, and not injected into anything.
4. **Runtime-varying dependencies arrive through factory contracts**, declared in
   L3 and implemented at the root — not by reaching into the container.
5. **No circular construction.** A cycle in the object graph indicates a
   module-boundary error and is fixed by correcting the boundary, never by
   deferring resolution or introducing a setter.
6. **No static or ambient state as a dependency channel.** Everything a type needs
   arrives through its constructor, so its dependency set is visible in its
   signature (Rule 12, Rule 14).

## 9.5 Architectural Consequence

Because every dependency is an injected abstraction, each of the nine modules can
be exercised with storage, transport, processes and the file system substituted.
This is what makes the acceptance verification of `12` reachable below the user
interface, and it is a direct consequence of the resolution rules above — not an
extra feature.

---

# 10. Storage Architecture

This section follows the Hybrid Storage Architecture of
`10-TECHNOLOGY_STACK.md` exactly and adds no storage responsibility that `10`
does not list.

## 10.1 Organization

Storage is reached only through contracts declared in L3 and implemented in L1.
No layer above L1 knows whether a given datum lives in a database or a file. This
is what allows the storage split below to be enforced in one place rather than
respected everywhere.

Two stores exist, with disjoint responsibilities.

## 10.2 SQLite Responsibilities — Operational Data

Per `10`, SQLite stores:

- Registered Projects
- Installed Packages
- Package Versions
- Application State
- Operation History
- Diagnostics History

**Characteristics that place data here:** it is produced by the application, it
changes as a result of operations, it is queried and filtered, it grows over
time, and it is not intended for manual editing.

## 10.3 JSON Responsibilities — Human-Editable Configuration

Per `10`, JSON stores:

- Application Settings
- Package Templates
- Repository Definitions
- Development Profiles
- Default Configurations

**Characteristics that place data here:** it is authored rather than produced, it
is meaningful to a human reader, it is read as a whole, and `05-CONFIGURATION_SYSTEM.md`
expects the user to be able to inspect and change it.

## 10.4 Single Source of Truth Policy

`10` states four rules. They are reproduced here as architectural policy because
they constrain every persistence decision in the solution:

1. **Every piece of data has exactly one authoritative storage location.**
2. **Operational data is never stored in JSON.**
3. **Human-editable configuration is never stored in SQLite.**
4. **The same information is never duplicated across SQLite and JSON.**

Architectural consequences:

- **No mirroring.** JSON content is never copied into database tables, and
  database rows are never exported into JSON files as a working copy.
- **Reference, never copy.** Where an operational record must relate to declared
  configuration, it stores an identifier that resolves to the declaration. It
  does not embed the declared values.
- **Read from the source at the time of use.** A declared value needed during an
  operation is read from its authoritative source then, not from a copy captured
  earlier.
- **A proposal to store something in both places is a specification conflict**,
  resolved in the documents and not worked around in code.

**One bounded exception — the installation record.** "Reference, never copy" is a
rule about *configuration*. Applied to the record of what an operation actually
did, it produces a defect. Declarations are shipped product content: they are
replaced on every application update and they are human-editable by design. If
the record of an installed Package holds only an identifier, then removing or
repairing that Package reads **today's** declaration to undo **yesterday's**
installation. A changed layout between versions then means the removal deletes
paths that were never created and leaves behind the ones that were — a direct
breach of Rule 16 (updates preserve what exists), C26 (removing a Package does
not affect unrelated Packages) and Rule 12 (same operation, same result).

Therefore: when a state-modifying operation completes, the operational store
records **what was actually done** — the resolved paths, the resolved version and
the declaration revision in force at the time. This is not a cached copy of
configuration; it is operational data of exactly the kind rule 2 assigns to
SQLite, and it is never read as configuration. Storage rule 4 is not weakened:
the declaration remains the single authority for *what a Package is*, and the
installation record is the single authority for *what happened on this machine*.
Those are different data.

## 10.5 Synchronization Rules

**There is no synchronization between the two stores, by design.**

Synchronization exists to keep duplicated data consistent. This architecture
prohibits duplication, so there is nothing to synchronize. What exists instead
is **resolution**: an operational record holds a reference, and the referenced
declaration is read when needed.

The rules that replace synchronization:

1. **Referential validity is checked at the point of use**, not maintained by
   background reconciliation. A reference that no longer resolves — a declaration
   removed or renamed — is a reportable condition surfaced through diagnostics
   (`07`), not a silent repair.
2. **Neither store repairs the other.** The database never rewrites a
   configuration file, and configuration is never applied by directly editing
   operational records.
3. **Reads are consistent within one operation.** A workflow that reads a
   declaration uses that same resolved value for the whole operation, so a file
   edited mid-operation cannot produce a half-old, half-new result (Rule 12).
4. **A change of authoritative location is an architecture change** and requires
   a document change first (Rule 15).

## 10.6 Integrity and Recovery Policy

From `11` (prevent data corruption; recover gracefully) and Rule 13:

- **JSON writes replace atomically.** A crash mid-write never destroys the
  previous file.
- **A corrupt or unreadable configuration file never prevents startup.** It is
  preserved for diagnosis, the user is notified, and the invalid configuration is
  not applied — `05-CONFIGURATION_SYSTEM.md`, Configuration Recovery.
- **Multi-statement operational changes are transactional**, so a failed
  operation cannot leave a half-written record. This is the storage-level
  expression of Rule 13.
- **Schema evolution is versioned and ordered**, so a store created by an earlier
  build opens in a later one (Rule 16). Schema content is out of scope for this
  document.
- **Configuration carries a version marker**, so files written by an earlier
  version load in a later one.
- **All operational queries are parameterized** (`11`, Security).
- **All externally-supplied paths are resolved and verified to remain inside
  their permitted root** before use (`11`, Security).

## 10.7 Undetermined

`05-CONFIGURATION_SYSTEM.md` requires Project Configuration and Package
Configuration to be independent and persistent, but `10` assigns them to neither
store. Their authoritative location cannot be chosen without violating policy
rule 1 above — **CR-5**.

---

# 11. Configuration Architecture

## 11.1 Organization

Configuration is data reached through a contract (Rule 5). The Configuration
Manager owns loading, validation, persistence and isolation; L1 owns the
mechanics of reading and writing. No other module reads a configuration source
directly.

Three levels exist, exactly as `05-CONFIGURATION_SYSTEM.md` defines them. They
are **independent**, not layered overrides of one another: Package Configuration
is not a specialization of Application Configuration, and Project Configuration
does not inherit from either.

## 11.2 Application Configuration

**Scope:** the application itself. `05-CONFIGURATION_SYSTEM.md` names Language,
Theme, Update Preferences and Download Location.

**Store:** JSON (`10`, Application Settings).

**Isolation:** one set per installation, per user.

**Language — settled.** **CR-7 is answered** (Section 21): Arabic and English,
with full right-to-left support. The architectural consequences are in Section
7.2 rule 12; they are structural, not a later addition.

**Undetermined:** the meaning of Update Preferences, given that no document
specifies application distribution or self-update — **CR-8**, now blocking for
Phase 6.

## 11.3 Project Configuration

**Scope:** one Project. `04-PROJECT_SYSTEM.md` and
`05-CONFIGURATION_SYSTEM.md` require every Project to maintain its own
configuration, and require that changes to one Project never affect another.

**Isolation rule (architectural):** no Project's configuration may be reachable
as a side effect of loading another Project's. Isolation is a property of the
storage layout, not of caller discipline.

**Store: JSON, one file per Project** (**CR-5**, answered in Section 21) — under
the application's own configuration directory, and **never inside the Project's
own directory**. CR-5 fixes the format and the one-file-per-subject rule; the
*location* follows from `04-PROJECT_SYSTEM.md`, which forbids an import from
modifying the project files and forbids a removal from deleting them. A settings
file written into the source tree would breach the first guarantee on the user's
first configuration change, and force a choice between leaving litter behind and
deleting a user file on the second.

Note that this differs from Package Configuration below, which lives *inside* the
versioned root. The two are not inconsistent: an installation root is this
application's to write in, and a source tree is the user's.

## 11.4 Package Configuration

**Scope:** one Package. `05-CONFIGURATION_SYSTEM.md` requires independence, and
`03-PACKAGE_SYSTEM.md` requires that changes to one Package never affect
unrelated Packages.

**Isolation rule (architectural):** as for Projects. Additionally, because a
Package may exist in several versions, configuration isolation must not be
weaker than version isolation (`03`).

**Store: JSON, one file inside the versioned installation root** (**CR-5**,
answered in Section 21). The location is what makes the isolation structural
rather than disciplined: configuration for one version cannot be reached while
holding another version's root, because it is not there. The file also carries
the Package identity and version it belongs to, so a root that was copied rather
than installed is refused instead of read under the wrong meaning — the location
implies the identity, and a store that trusted the implication would be trusting
a path.

`10-TECHNOLOGY_STACK.md` forbids human-editable configuration in SQLite, which is
why the installation *record* and the configuration *values* are in different
stores even though both describe one installed Package.

## 11.5 Configuration Loading Order

Order matters because each stage may fail, and a stage can only be reported by
stages already loaded.

| Stage | Loaded | Failure policy |
|---|---|---|
| 1 | **Shipped Default Configurations** — the read-only defaults delivered with the application (`10`, JSON responsibilities) | A missing or invalid default is a product defect: reported, and the affected area is unavailable rather than silently defaulted |
| 2 | **Application Configuration** — during startup, before any module initializes | Missing → defaults apply. Invalid or corrupt → preserved for diagnosis, user notified, **not applied** (`05-CONFIGURATION_SYSTEM.md`, Configuration Recovery). Startup continues |
| 3 | **Package Templates and Repository Definitions** — the declarative catalog | An individual invalid declaration is reported and excluded; the remaining catalog stays usable. See **CR-10** |
| 4 | **Package Configuration** — on demand, when a Package is operated on | Invalid → reported, operation does not proceed |
| 5 | **Project Configuration** — on demand, when a Project is operated on | Invalid → reported, Project does not start |

**Rules governing the order:**

1. **Load on demand below stage 2.** Only what startup genuinely needs is loaded
   at startup; per-Project and per-Package configuration loads when that Project
   or Package is used (`11`, Performance: start within an acceptable time).
2. **Validate before applying, always.** No configuration value takes effect
   before it has been validated. This is a direct requirement of
   `05-CONFIGURATION_SYSTEM.md`, and it applies at every level.
3. **Invalid configuration is never partially applied.** A configuration set is
   accepted whole or rejected whole; a half-applied set is exactly the partially
   configured state Rule 13 exists to prevent.
4. **No level silently overrides another.** The three levels are independent
   scopes. Where a Project's environment needs a value that a Package also
   defines, the resolution is declared by the Environment, not implied by load
   order — and that resolution is part of the Environment responsibility that is
   currently unassigned (**CR-2**).
5. **Persistence is atomic** (Section 10.6).

---

# 12. Repository Architecture

## 12.1 Organization

The Repository Manager (L4) owns discovery, retrieval, version listing and
availability reporting. Repository Definitions are declarative data (L2).
Transport and cache storage are L1.

`06-REPOSITORY_SYSTEM.md` explicitly forbids the Repository System from
installing Packages, configuring Packages, starting Services, or modifying
Projects. The architecture enforces this by giving the repository contract no
capability to do any of those things: it can locate, list, report and retrieve,
and nothing else.

## 12.2 Repository Abstraction

A single repository contract, declared in L3, expresses the four responsibilities
of `06`:

- discover Packages
- list versions for a Package
- report availability
- retrieve an artifact and make it available for installation

`06` requires the Repository System to remain **independent of the transport
mechanism**, and states that the transport implementation is an implementation
detail. The architecture realizes this by placing transport behind its own L1
contract, so that:

- the repository contract describes *what is retrieved*, never *how*;
- the two repository types of `06` — Official Repository and Local Cache
  Repository — satisfy the same contract and are interchangeable to every
  consumer;
- changing or adding a transport changes one L1 implementation and nothing else.

Per the instruction for this section, download protocols are not described here.

## 12.3 Repository Types and Resolution

`06` defines two types for Version 1: **Official Repository** and **Local Cache
Repository**. `03-PACKAGE_SYSTEM.md` additionally names **Existing Local
Installation** as a Package source, which is a discovery path rather than a
repository — it is owned by Package Discovery, not by the Repository Manager.

**Resolution order:** the Local Cache Repository is consulted before the Official
Repository, so a previously retrieved artifact is reused rather than retrieved
again. This is a direct consequence of `06` naming a cache repository at all; no
other ordering would give it a purpose.

## 12.4 Failure Policy

From `06`:

- **Repository unavailability is a reported condition, not a failure of the
  application.** It surfaces as an outcome the user can act on.
- **The failure of one repository must not corrupt previously installed
  Packages.** Architecturally: retrieval never writes into an installed
  Package's location. An artifact is retrieved to a staging location and becomes
  part of an installation only through the Package Manager's Rule 6 workflow.
- **A partial or failed retrieval never produces a usable artifact.** Integrity is
  verified before an artifact is offered for installation.

## 12.5 Trust Chain

C38 requires that untrusted content is not executed and that artifacts are
verified before use. "Verified" is meaningless until three things are stated:
against what, using a reference from where, and over what transport. The
architecture states them, because the answer is derivable from `11` and does not
require a decision.

1. **Transport is authenticated and encrypted.** Artifacts are retrieved over
   HTTPS with certificate validation enabled. Disabling validation, accepting an
   arbitrary certificate, or falling back to an unencrypted transport on failure
   are all prohibited — a failed retrieval is a reported condition (Section 12.4),
   never a reason to lower the bar.

2. **The integrity reference does not travel with the artifact.** An expected
   hash or signature carried by the same declaration that supplies the download
   location proves only that the file matches what that file said it should be.
   The reference must come from a source the application already trusts — content
   shipped with the application, or a source signed by a key shipped with it.
   What that source is depends on **CR-6**.

3. **Verification precedes use, and "use" includes extraction.** An unverified
   artifact is never unpacked, never executed and never placed in an installation
   location. Extraction targets are resolved and confirmed to remain inside their
   intended root before any entry is written (C37).

4. **Resolution follows verification, and what runs is what was approved.** An
   operation whose steps resolve against the retrieved artifact is described to the
   user from its *declared plan*, then resolved once the artifact is verified. The
   resolved steps are compared against the approved plan before the first of them
   runs; a mismatch refuses the operation with the environment untouched. This rule
   exists because rules 1–3 fix an order — approve, retrieve, verify, run — that
   makes a fully resolved step impossible to produce at the moment the user is
   asked. The consequence is that an approval names a declared target rather than a
   resolved absolute path, and the comparison above is what keeps that from becoming
   consent given under one description and used under another.

Why this is stated at architecture level rather than left to implementation: the
application may run with elevation (**CR-13**). Retrieving a file over an
unauthenticated channel and executing it with administrative privilege is not a
package manager — it is a remote-code-execution path installed on the developer's
machine by design. See C44, C45, C46.

## 12.6 The Two Origins

**CR-6 is answered (Section 21), and it supplies rule 2's trusted source.** The two
origins never coincide:

| | Origin | Shipped with the application |
|---|---|---|
| The artifact | The vendor's own HTTPS distribution point, named per version in the declaration | No |
| Its expected hash | The integrity index, addressed by the declaration's `reference` | **Yes** |

A single origin for both would satisfy the letter of "verify before use" and none of its
purpose. That is why the declaration format carries a *reference into* the index and never
a hash, and why the parser rejects a version that omits it.

The Local Cache Repository is a location, not an origin: **an artifact taken from it is
verified against the same index as one taken from the network.** A cache that skipped
verification would be the cheapest way to get arbitrary content extracted on the machine.

---

# 13. Diagnostics Architecture

Derived from `07-DIAGNOSTICS_AND_REPAIR.md`. Four stages, deliberately separated
so that detection can never modify and repair can never run unapproved.

## 13.1 Detection

**Owner:** Health Manager (L4), using L1 inspection capabilities.

**Organization:** one detection rule per diagnostic category of `07` — missing
Packages, invalid Configuration, port conflicts, missing Project dependencies,
unavailable Services. Each rule is independent, individually executable, and
individually verifiable.

**Rules:**
1. **Detection never modifies anything.** It reads state and reports. A detector
   that fixes something has merged two responsibilities (Rule 1) and removed the
   user's approval (`07`).
2. **Detection is deterministic** (Rule 12): the same environment yields the same
   findings.
3. **A detector that cannot determine a state reports that**, rather than
   reporting a conclusion it cannot support. Diagnostics lose their value the
   moment they assert something false.
4. **A failing detector does not abort the run.** Remaining detectors still
   execute, and the failure is itself reported.
5. Health Manager depends only on Configuration Manager, Service Manager and
   Package Manager, exactly as `02` permits.

## 13.2 Reporting

**Owner:** Health Manager (L4); persistence of Diagnostics History in L1 (SQLite,
per `10`).

Each detected issue carries the four elements `07` requires:

- Problem Description
- Severity
- Affected Component
- Recommended Repair, where one exists

**Rules:**
1. **The affected component is always identified.** "Something is wrong" is not a
   diagnostic result.
2. **A recommended repair is a proposal, never an action.** Producing a
   recommendation must not begin executing it.
3. **User-facing text carries no internals.** Paths, command lines and
   diagnostic internals belong in the log (`11`, Security and Usability).
4. **Results are recorded in Diagnostics History**, so a diagnosis is reviewable
   after the fact.

## 13.3 Repair

**Owner:** Repair Manager (L4), executing through L1.

**Rules:**
1. **Explicit user approval precedes any environment-modifying repair.**
   `07-DIAGNOSTICS_AND_REPAIR.md` states this directly. Architecturally, approval
   is an interaction contract **declared in L3** (Section 5.5) and satisfied at
   the presentation boundary — never a dialog invoked from inside the workflow
   (Section 7.2, rule 5). The Repair Manager depends on that contract, not on any
   application service, which is what allows a refusal to be exercised in a test.
2. **Scope is restricted to the components related to the reported issue.** A
   repair that touches anything else is out of contract.
3. **Repair follows the Rule 6 workflow discipline**, like every other
   state-modifying operation.
4. **On failure, the environment is preserved as safely as possible and the
   outcome is reported** (`07`, Failure Handling; Rule 13). A repair that fails
   silently is worse than one that never ran.

   "Preserved as safely as possible" is a mechanism, not an intention. Before a
   repair alters state that it did not create — a configuration file, a service's
   configured state, an installed layout — the prior state is captured through the
   restore-point contract (Section 6.12), and a failure mid-operation restores it
   or reports precisely why it could not. Without a captured prior state there is
   nothing to preserve, and the failure leaves the developer's environment in a
   condition worse than the fault that was being repaired. What must be captured,
   and for which operation classes, is **CR-23**.
5. Repair Manager depends only on Health Manager, Package Manager and Service
   Manager, exactly as `02` permits.

## 13.4 Validation

**Owner:** Repair Manager (L4), by re-invoking the originating detection rule.

**Rules:**
1. **After a repair, the system verifies whether the reported issue was
   resolved** (`07`, Validation).
2. **Verification uses the same detection rule that produced the finding.** A
   repair that reports success on its own authority verifies nothing.
3. **A repair that completed but did not resolve the issue is reported as
   unresolved**, not as success.
4. **The verification outcome is recorded** alongside the original finding.

## 13.5 Pipeline

```
   Detect ──> Report ──> [ explicit user approval ] ──> Repair ──> Validate
      ^                                                                │
      └────────────────── re-run the originating rule ─────────────────┘

   Detection never modifies.  Repair never runs unapproved.
   Validation never trusts the repair's own report.
```

---

# 14. Startup Architecture

## 14.1 Ordering Principle

The sequence is ordered so that **each stage's failure can be reported by the
stages already completed**. This is why error handling and logging precede
everything else: a failure that happens before its handler exists is a failure
with no trace, and `11` requires troubleshootable behavior.

Each stage declares its own failure policy. "Fatal" means the application reports
and exits deliberately; "degraded" means the application continues with the
affected capability unavailable and the condition reported.

## 14.2 Sequence

> **Corrected in Phase 1 implementation.** The original ordering in this section placed
> the dependency graph at stage 8, after configuration and storage. That cannot be
> implemented as written: the configuration and storage services are resolved *from* the
> container, so the container must exist before the stages that use them. Path
> *resolution* likewise has to precede logging, because the log location comes from it —
> though path *creation* can follow. The ordering below is corrected and is what the
> implementation does. The intent is unchanged: every stage's failure is reportable by the
> stages already completed.

| # | Stage | Purpose | Failure policy |
|---|---|---|---|
| 1 | Process start | The application process begins | — |
| 2 | **Global error handling established** | All failure channels hooked before any other work: user-interface thread, background threads, unobserved asynchronous operations | Fatal — without this, nothing later can be reported |
| 3 | **Application paths resolved** | Locations derived from the platform's user folders. Pure resolution; nothing touches the disk, which is what allows logging to be configured from the result | Fatal — nothing later can proceed without locations |
| 4 | **Logging established** | Sink configured, rolling and retention applied, application start recorded | Degraded — the application continues without file logging, and the condition is surfaced |
| 5 | **Writable directories created and verified** | Configuration, data, cache and log directories created if absent. Nothing is ever written to the installation directory | Fatal — an application that cannot write cannot record what went wrong |
| 6 | **Dependency graph composed** | All registrations applied, lifetimes set, graph built and validated | Fatal — a missing registration is a defect, not a runtime condition |
| 7 | **Application Configuration loaded and validated** | Section 11.5, stage 2 | Degraded — defaults apply, invalid configuration is preserved and not applied, user notified. Startup never fails because of a settings file |
| 8 | **Language and theme applied** | From Application Configuration, before anything is shown, so no other language or theme is ever briefly visible and any later failure is reported in the user's own language | Degraded — defaults apply |
| 9 | **Operational storage opened** | Store opened or created; schema version checked and brought current transactionally | Fatal — the application cannot function without operational storage |
| 10 | **Declarative catalog loaded** | Package Templates and Repository Definitions read and validated. *Phase 2 onwards; Phase 1 has no catalog* | Degraded per declaration — an invalid declaration is excluded and reported; the rest remain usable. See **CR-10** |
| 11 | **Shell presented** | The main window appears in an empty or skeleton state | Fatal if it cannot be presented |
| 12 | **Deferred load** | Registered Projects, installed Packages and current status load asynchronously, with visible progress | Degraded — failures appear in the interface as reportable conditions, not as startup failures |

## 14.3 Startup Rules

1. **No environment scanning, repository access or package discovery before the
   shell is visible.** `11` requires the application to start within an
   acceptable time; work that can wait, waits.
2. **No blocking wait on the user-interface thread at any stage.**
3. **Every stage is logged**, so a startup failure is diagnosable from the log
   alone.
4. **A degraded stage never silently degrades.** The condition is visible to the
   user, not only present in the log.
5. **Stage order is fixed.** Reordering stages changes what can be reported about
   a failure and is an architecture change — which means it is made **here
   first**, then implemented (Rule 15, C34). The correction recorded above is the
   worked example: the ordering as originally written could not be implemented,
   the implementation diverged, and the divergence was carried in a code comment
   rather than in this document. That sequence is the wrong one. A stage order
   that cannot be implemented is a defect in this section, and the remedy is to
   correct this section.

6. **Every stage is resolved from the composed graph, except those that must
   precede it.** Stages 1–5 exist to make failure reportable and to establish
   where things live; they are constructed directly by the composition root and
   registered into the graph as ready instances at stage 6. Nothing is
   constructed twice. A second instance of the configuration service or a second
   connection to the operational store is a Rule 12 defect, not an
   implementation detail (Section 8.4).

---

# 15. Shutdown Architecture

## 15.1 Ordering Principle

Shutdown reverses startup: what was created last is released first. The objective
is that the application never leaves persistent state — operational storage,
configuration, or the development environment itself — in a partially written or
undescribed condition (Rule 13, `11` Reliability).

## 15.2 Sequence

| # | Stage | Purpose |
|---|---|---|
| 1 | **Shutdown requested** | User closes the application, or a fatal condition triggers deliberate exit |
| 2 | **In-progress operations resolved** | Running workflows are cancelled cooperatively or allowed to reach a safe point. A state-modifying operation is never abandoned mid-step |
| 3 | **User consulted if state is at risk** | If an operation cannot be safely interrupted, the user is informed rather than having work terminated silently |
| 4 | **Running services handled** | Child processes the application owns for the length of a session are stopped (**CR-4**); **registered Windows services are left alone** (**CR-4 revision 2**) |
| 5 | **Presentation released** | Views and ViewModels disposed; subscriptions removed; timers stopped |
| 6 | **Application state persisted** | Any pending application state written, atomically |
| 7 | **Storage released** | Outstanding transactions completed or rolled back; connections closed |
| 8 | **Disposable services released** | Container disposal honored, in reverse construction order |
| 9 | **Logging flushed and closed** | Buffered entries written last, so shutdown itself is fully recorded |
| 10 | **Process exits** | — |

## 15.3 Shutdown Rules

1. **Cancellation is cooperative, not abrupt.** Every long operation is
   cancellable by design (Section 7.2, rule 7), which is what makes an orderly
   shutdown possible at all.
2. **Persistence precedes release.** State is written before the resources needed
   to write it are disposed.
3. **Logging is closed last.** Everything that happens during shutdown is
   recorded.
4. **Shutdown is idempotent and bounded.** A second shutdown request does not
   restart the sequence, and a stage that cannot complete does not hang the
   process indefinitely — it is reported and the sequence continues.
5. **An unexpected termination must not corrupt data.** This is why JSON writes
   replace atomically and operational changes are transactional (Section 10.6):
   correctness under abrupt termination is a storage property, not a shutdown
   property.

## 15.4 Service Disposition on Exit

**CR-4 is answered** (Section 21): stage 4 stops the services the application
started, and only those. Services it did not start are never touched, and the user
is not prompted — `08` Workflow 5 already requires stopping a Project to halt the
components that Project started and no others, and exit is that same event for every
Project at once.

Each stop is bounded. A service that has not exited within the bound is reported and
the sequence continues (rule 4 above); it is never terminated mid-write to force the
issue, because an abruptly killed database server is precisely the partially written
state Rule 13 exists to prevent.

**CR-4 revision 2 narrows what that paragraph applies to, and the narrowing is the whole
of stage 4 today.** CR-3 made a controllable service a **registered Windows service**. The
application installed it; Windows owns its lifetime, and its start type is a choice the
operating system records as the user's. Stopping it because a window closed would be this
application overruling that choice — a service the user set to start at boot would stop
every time they close this one. So:

- **Child processes owned for the length of a session are stopped**, exactly as CR-4 says,
  bounded and reporting any that did not stop. **This build owns none**, which is a fact
  about the mechanism CR-3 chose rather than an unfinished stage.
- **Registered services are left alone.** Whether one runs is answered in the Service
  Manager, deliberately, and not as a side effect of closing the window.

**CR-49 changes the mechanism and not this rule.** Services are the user's own programs now, and
they still outlive the window. They end when the user stops them or signs out.

Stage 4 is therefore **empty by decision**, and it is the only stage in this sequence whose
correct implementation is to do nothing. The stage remains in the sequence with the reason
in it, so that nothing owned for the length of a session ever has to invent a place to be
released — and so that its emptiness is not read as the Service Manager having been
forgotten.

---

# 16. Logging Architecture

## 16.1 Organization

Three layers, so that `10-TECHNOLOGY_STACK.md`'s statement that logging
technology is implementation-defined remains genuinely true:

| Layer | Role |
|---|---|
| **Abstraction** (X / L3) | Every module and service records events through a logging abstraction it receives by injection. No module names a logging product |
| **Sink** (L1) | The concrete recording mechanism: destination, format, rolling, retention |
| **Initialization** (Composition Root) | The sink is configured once, at startup stage 4 — after path resolution, because the log location is derived from it, and before every other subsystem (Section 14.2) |

Because only the Composition Root and one L1 implementation know the concrete
mechanism, replacing it affects two places and no module.

## 16.2 Logging Responsibilities

`02-SYSTEM_ARCHITECTURE.md` defines a Logging Manager that receives events from
all modules. Architecturally this is realized as a dependency **from** each module
**onto** the logging abstraction — never the reverse — so the Logging Manager
introduces no cycle into the module graph.

**What is recorded** (from `11`: important operational events for
troubleshooting):

- Application lifecycle: start, each startup stage, shutdown, each shutdown stage
- Every Package operation: start, outcome, affected package and version
- Every Project operation: register, import, start, stop, restart, remove
- Every Service state transition
- Every repository interaction and its outcome
- Every diagnostic run and its findings
- Every repair: approval, execution and validation result
- Every configuration validation rejection
- Every operational failure and every defect (Section 17)

## 16.3 Logging Rules

1. **Structured, not composed.** Events are recorded as a template plus named
   values (operation, component, version, outcome, duration), so logs are
   searchable and comparable. `10` requires structured logging; formatting values
   into a single message string defeats it.
2. **Levels carry meaning.** Developer detail, domain events,
   handled-but-abnormal conditions, failed operations and fatal conditions are
   distinct. If everything is recorded at one level, the log carries no
   information.
3. **Record once, at the point of handling.** One failure recorded at five layers
   reads as five failures.
4. **Bounded on disk.** Rolling with retention. An unbounded log is a defect.
5. **Never beside the executable.** Logs live in the user's application data
   location, because the installation directory is not writable for a standard
   user.
6. **No sensitive content** (`11`, Security).
7. **Logging never breaks the application.** A failure to record is contained and
   never propagates into the operation being recorded.

## 16.4 Library Selection

`10-TECHNOLOGY_STACK.md` states that logging technology is implementation-defined
and requires documented justification for every dependency, so the selection
required a decision. **CR-11 is answered** (Section 21): an external structured
logging sink is approved.

The architecture remains library-neutral in the sense that matters. The selected
product is named in exactly two places — the composition root and the single
Infrastructure type that configures the sink. Every other type in the solution
logs through the L3 abstraction (Section 5.9) and cannot name the product even by
accident, because `DevServer.Core` and `DevServer.Packages` do not reference it.
Replacing the product is a change to those two places. This is what keeps `10`'s
"implementation-defined" genuinely true rather than nominally true.

`docs/history/13-IMPLEMENTATION_PLAN.md` Section 6.1 records the dependency and its
justification.

## 16.5 Relationship to Operation History

`10` assigns Operation History and Diagnostics History to SQLite, while `02`
defines a Logging Manager and `11` requires recording operational events. These
are architecturally distinct: history is **queryable operational data** owned by
the modules that produce it, and the log is **diagnostic output** owned by the
logging abstraction. Whether both are intended, and what retention applies to the
history data, is not stated — **CR-12**.

---

# 17. Error Handling Architecture

## 17.1 Requirements Being Satisfied

Rule 12 (predictable behavior), Rule 13 (recoverability; a partially configured
environment is never left **unreported**), `07` (failure handling and safe
preservation), and `11` (recover gracefully, prevent data corruption, report
recoverable errors, present meaningful messages, expose no internals).

## 17.2 Three Classes of Failure

Distinguishing these three is the whole of the strategy. Collapsing them produces
both silent failures and alarming dialogs about ordinary conditions.

### Class 1 — Expected outcomes

A repository is unavailable; a required Package is missing; a port is in use; a
configuration value is invalid; a dependency is unsatisfied; the user cancels.

The specifications describe these as **reportable conditions**, not errors. They
are represented as **part of the operation's result**, surfaced as a state the
user can act on, and recorded at an informational or warning level. They never
travel as exceptions and never reach a global handler.

### Class 2 — Operational failures

An extraction fails; a process will not start; a file is locked; a retrieval is
interrupted. The operation cannot complete.

The active workflow stops at the failed step, performs the recovery its workflow
defines, and returns a failure result describing **what completed and what did
not** (Rule 13). The attempt is recorded in Operation History. Technical detail
goes to the log only.

### Class 3 — Defects

Anything unanticipated. Caught by the global handlers established at startup
stage 2, across all three failure channels. Recorded in full; the user receives a
generic message and the log location; the application continues or exits
deliberately depending on whether state may be inconsistent.

A defect reaching a global handler is a **bug to be fixed**, not normal
operation. The presence of such entries in a log is itself a finding.

## 17.3 Error Propagation

1. **Expected outcomes propagate as results.** A workflow returns what happened.
   Callers inspect the result; they do not catch it.
2. **Operational failures propagate as results, not as exceptions across layer
   boundaries.** An L1 adapter may fail with an exception internally; it is
   translated into a described failure at the L1/L3 boundary. Above that
   boundary, failure is data.
3. **Defects propagate as exceptions to the nearest boundary** — the workflow
   boundary or a global handler — and are never converted into a normal-looking
   result.
4. **No layer re-wraps a failure it cannot add information to.** Re-wrapping
   without adding meaning makes one failure look like several.
5. **The presentation boundary is where a failure becomes a message.** Domain and
   application layers never format user-facing text; they describe what happened,
   and the presentation layer decides how to say it (this is also what makes
   language support a presentation concern — Section 7.2 rule 12).
6. **Cancellation is not failure.** A cancelled operation reports as cancelled,
   with a defined resulting state.

## 17.4 Recovery Principles

1. **No silent failure.** Suppressing a failure without recording it is a defect.
   A tolerable failure is recorded together with the reason it is tolerated.
2. **Validate before modifying.** Configuration is validated before it is applied;
   required Packages are verified before a Project starts; declarations are
   validated before an operation uses them. Most recovery is avoided by not
   starting.
3. **Report partial completion explicitly.** Rule 13 does not require that
   partial states never occur — it requires that they are never left
   **unreported**. Every state-modifying workflow can therefore describe how far
   it got.
4. **Scope recovery to what the operation touched.** A failed package operation
   never modifies unrelated Packages; a failed repair never touches components
   outside the reported issue (`03`, `07`).
5. **Prefer preservation over automatic correction.** On failure, the environment
   is preserved as safely as possible and the user is informed. Automatic
   correction without approval is precisely what `07` prohibits.
6. **A failure never leaves the store inconsistent.** Transactional operational
   writes and atomic configuration replacement mean recovery at the data level is
   automatic (Section 10.6).
7. **User-facing messages carry no internals.** No paths, no command lines, no
   stack traces, no connection details (`11`, Security and Usability).
8. **Every environment-modifying operation is approved before it runs**, per `07`
   for repairs and by the same discipline for package removal and any project
   removal that deletes files.

---

# 18. Extension Strategy

## 18.1 Purpose and Boundary

`11-NON_FUNCTIONAL_REQUIREMENTS.md` requires that the architecture support future
expansion without major redesign. This section describes **the extension points
that already exist in the Version 1 architecture** as a consequence of its
structure.

It does not design Version 2, does not name a future feature, and does not
reserve capability for one. Rules 9 and 10 apply: anything outside the approved
Version 1 scope is not built, not scaffolded, and not accommodated in advance.

## 18.2 Extension Points Present in Version 1

| Extension point | What can be added | Cost |
|---|---|---|
| **Package declarations** | Support for an additional development tool | Data only. This is the architecture's primary extension mechanism and the direct payoff of Rule 3 + Rule 4 (Section 2.2) |
| **Repository sources** | An additional source satisfying the repository contract | One L1 implementation, one registration. No consumer changes, because `06` already requires transport independence |
| **Diagnostic rules** | An additional detection rule within an existing category | One L4 rule, independent of the others (Section 13.1) |
| **Repair operations** | An additional repair for an already-detected problem | One L4 operation following the existing approve → execute → validate pipeline |
| **Project type identification** | An additional identification rule | One rule; `04` already provides the manual-selection fallback |
| **Presentation** | An additional view over existing capability | One View + one ViewModel + one registration; no layer below changes |
| **Storage evolution** | Additional operational fields | Versioned, ordered schema evolution (Section 10.6), preserving Rule 16 |
| **Logging destination** | A different sink | One L1 implementation; no module changes (Section 16.1) |

## 18.3 What The Architecture Deliberately Does Not Provide

Not because they are undesirable, but because no approved specification requires
them, and Rule 8 prohibits complexity without measurable value:

- No runtime plugin loading and no third-party extension host.
- No scripting or user-supplied executable extension.
- No remote, cloud or multi-machine capability (Rule 7).
- No abstraction layer for a non-Windows platform (Rule 17).
- No general-purpose extension framework of any kind.

## 18.4 Rules for Any Future Extension

1. **Extension follows the same dependency direction.** A new element depends
   inward; nothing may reverse an arrow (Section 4).
2. **A new module-to-module edge is an architecture change** requiring a document
   change first (Rule 15), because `02` defines the permitted edges.
3. **A new capability is checked against Rule 9's four questions before any code
   exists**, and against `01`'s Version 1 scope.
4. **Extension by data is preferred to extension by code**, wherever the existing
   declaration model can express the need.
5. **No extension weakens Rule 3.** If an extension seems to require
   technology-specific knowledge in the Core, the declaration model is
   insufficient and must be revised — the Core is not.

---

# 19. Architecture Constraints

Every constraint below is binding on implementation. Each traces to an approved
document. A violation is a defect, not a style disagreement.

## 19.1 Structural

| # | Constraint | Source |
|---|---|---|
| C1 | No circular dependencies, at project level or module level | `02` |
| C2 | Dependencies point inward only; `DevServer.Core` depends on nothing | Rule 2, Rule 3 |
| C3 | The Core contains no technology-specific logic and no knowledge of any named development tool | Rule 3 |
| C4 | Every installable development tool is represented as a Package, managed generically by the Core | Rule 4 |
| C5 | Each responsibility has exactly one owning module | Rule 1, `02` |
| C6 | Only the module-to-module edges listed in `02` may exist | `02`, Rule 2 |
| C7 | Modules communicate only through published contracts | Rule 2 |
| C8 | The nine modules of `02` are neither added to, removed from, merged nor re-wired | `02` |
| C9 | Layer dependency rules (Section 5) are not violated in either direction | Rule 2, Rule 14 |

## 19.2 Technology

| # | Constraint | Source |
|---|---|---|
| C10 | Approved technology stack only: C#, .NET 11, WPF, MVVM ([changed 2026-12-22](#net-11)) | `10` |
| C11 | Native Windows desktop application; web-based and hybrid desktop technologies are out of scope | `10` |
| C12 | Windows 10 and Windows 11 only; no cross-platform support | Rule 17, `10`, `11` |
| C13 | MVVM only; no alternative presentation pattern | `10` |
| C14 | Forbidden as application dependencies: Electron, Docker as a runtime dependency, Node.js as an application runtime, Python as an application runtime | `10` |
| C15 | No undocumented dependency. Every external dependency carries a written justification and is approved | `10` |
| C16 | Hybrid storage: operational data in SQLite only, human-editable configuration in JSON only, no duplication across the two | `10` |
| C17 | Structured logging is required; the logging library is not selected without approval | `10`, CR-11 |

## 19.3 Behavioral

| # | Constraint | Source |
|---|---|---|
| C18 | Every Package operation follows its defined workflow; no operation bypasses it | Rule 6 |
| C19 | Configuration is never hardcoded; it is loaded, validated data | Rule 5 |
| C20 | Configuration is validated before it is applied, and invalid configuration is never applied | `05-CONFIGURATION_SYSTEM.md` |
| C21 | Behavior is deterministic: the same operation under the same conditions produces the same result | Rule 12 |
| C22 | The environment is never left partially configured without reporting it | Rule 13 |
| C23 | Environment-modifying repairs require explicit user approval | `07` |
| C24 | Removing a Project does not delete user files unless explicitly requested | `04` |
| C25 | Importing a Project does not modify project files | `04` |
| C26 | Removing a Package does not affect unrelated Packages | `03` |
| C27 | Repository operations never install, configure, start or modify anything | `06` |
| C28 | Detection never modifies; repair never runs unapproved; validation never trusts the repair's own report | `07` |
| C29 | The user-interface thread is never blocked; long operations are cancellable and report progress | `11` |
| C48 | No view encodes a layout direction and no user-facing string is embedded in a view or ViewModel; direction and culture are applied once, at the shell root, before any view is constructed, and machine-readable values stay culture-invariant | `11`, CR-7, Section 7.2 rule 12 |
| C30 | No silent failure anywhere in the solution | Rule 13, `11` |
| C43 | An operation that alters state it did not create captures that state first, and a mid-operation failure either restores it or reports precisely why it could not | Rule 13, `07`, CR-23 |

## 19.4 Scope

| # | Constraint | Source |
|---|---|---|
| C31 | No feature outside the approved Version 1 specifications | Rule 9, Rule 10, `01` |
| C32 | Local development environment management only — no production, remote, cloud, CI/CD or container orchestration capability | Rule 7 |
| C33 | The simplest architecture that satisfies the requirements is preferred; complexity without measurable value is prohibited | Rule 8 |
| C34 | Every architectural decision is documented before implementation | Rule 15 |
| C35 | Updates preserve existing Projects and Configurations wherever possible; breaking changes are documented explicitly | Rule 16 |
| C36 | Where the approved specifications are silent, no assumption is made — a clarification request is raised | This document, Section 1.3 |

## 19.5 Security and Data

| # | Constraint | Source |
|---|---|---|
| C37 | External input — files, paths, declarations, retrieved artifacts, project locations — is validated before use | `11` |
| C38 | Untrusted content is not executed; artifacts are verified before use | `11` |
| C39 | Application data and configuration are protected against unintended modification: a configuration file carries a version marker, is validated before it is applied, and a file that fails validation is preserved and reported rather than repaired silently (Sections 10.6, 11.5). Detection, not prevention — `10.3` makes these files human-editable by design | `11` |
| C40 | Nothing is written to the installation directory; user data lives in the user's application data locations | `11` |
| C41 | User-facing messages disclose no internals | `11` |
| C42 | No sensitive value appears in logs or messages | `11` |
| C44 | Artifacts are retrieved over an authenticated, encrypted transport with certificate validation enabled; no downgrade and no validation bypass, on any code path | `11`, Section 12.5 |
| C45 | The integrity reference for an artifact originates from a source trusted independently of the artifact's own declaration; a declaration that supplies both the location and its own expected hash verifies nothing | `11`, Section 12.5, CR-6 |
| C46 | The machine-modification boundary is declared before any code crosses it: what the application may alter outside its own data locations, and whether it runs elevated, is decided (CR-13, CR-16) and recorded here — never inferred from what an operation happens to need | `11`, Rule 10, Sections 2.1, 12.5 |
| C47 | A declaration never carries a command line, script or executable content for the application to run; declarations are interpreted into generic steps, never executed | `11`, Sections 5.6, 18.3 |

---

# 20. Architecture Validation

Validation of this architecture is **mixed, and deliberately so**. Revision 1.0
described it as review only, "since no code exists at this stage" — that was true
when it was written and is no longer true: Phase 1 exists on disk, and the gates
below now depend on checks that run.

- **Reviewed:** ownership, scope, deliverability and traceability — G1, G6, G7,
  G9, G13. No test can judge whether a responsibility has an owner.
- **Executed:** structural conformance — project references, layer rules, module
  edges (Section 6.14) and Core independence. These fail the build or they are
  not enforced at all (Section 3.6, gate G14).
- **Decided:** clarification closure — G12 — which is neither reviewed nor
  executed but answered by the person who owns the decision.

A gate whose evidence does not yet exist is **Pending or Failing, never
Passing**. Declaring a gate passed on the strength of a mechanism that has not
been built is how a review closes a finding without fixing it.

## 20.1 Validation Gates

| Gate | Question | Passes when |
|---|---|---|
| **G1 — Specification traceability** | Does every requirement in `00`–`12` have an owning layer and module here? | Section 20.2's matrix is complete, with no requirement unowned and no element in this document without a source |
| **G2 — Rule conformance** | Does the architecture satisfy all 18 rules of `00-ARCHITECTURE_RULES.md`? | Each rule maps to a structural mechanism (Section 2.3), not merely to an intention |
| **G3 — Module fidelity** | Are the modules and edges exactly those of `02-SYSTEM_ARCHITECTURE.md`? | Section 6 adds, removes, merges and re-wires nothing |
| **G4 — Acyclicity** | Is the dependency graph acyclic at project and module level? | Sections 4.3 and 6.11 contain no cycle |
| **G5 — Core independence** | Can the Core reach any technology or any named tool? | Section 3.2's prohibitions hold, and are structurally enforced by the platform-neutral build surface |
| **G6 — Single ownership** | Does every responsibility have exactly one owner? | Section 6 assigns each one exactly once — **currently failing for the Environment responsibilities, CR-2** |
| **G7 — Storage policy** | Does every datum have exactly one authoritative location, with no duplication? | Section 10 holds — **currently incomplete for Project and Package configuration, CR-5** |
| **G8 — Workflow integrity** | Can any state-modifying operation reach its effect without passing through its workflow? | No path bypasses a workflow (Rule 6) |
| **G9 — Scope conformance** | Does anything here exist for a capability outside `01`'s Version 1 scope? | No element is present without a Version 1 requirement behind it |
| **G10 — Verifiability** | Can the capabilities of `12-TEST_ACCEPTANCE_SPECIFICATION.md` be verified against this structure? | Every acceptance area is reachable below the user interface |
| **G11 — Non-functional support** | Does the structure make `11`'s quality attributes achievable? | Startup ordering, asynchronous operation, isolation, validation and logging are all structurally provided |
| **G12 — Clarification closure** | Are all blocking clarification requests answered? | Section 21 has no unanswered blocking entry **for the phase about to begin**. The authoritative list is Section 21's Blocking column; Section 20.3 restates it and must never disagree with it |
| **G13 — Deliverability** | Can the approved architecture be delivered to a user's machine, and does something in the plan produce that artifact? | A named work item produces an installable, signed artifact and a defined disposition for self-update (CR-8). An architecture that only ever runs from a build output has not been shown to satisfy `09`'s release criteria. The work items exist — `13` slices 6.4–6.6 — but **the gate fails until CR-8 answers what the deliverable is, whether it is signed, and whether self-update is in scope** |
| **G14 — Enforcement** | Is every structural constraint enforced by something other than a reviewer's attention? | C2, C3, C6, C7 and C9 are covered by executable checks in `DevServer.Tests` (Section 3.6). Section 20.4 rule 5 requires re-checking per phase; a gate re-checked only by reading is a gate that erodes silently |

## 20.2 Traceability Matrix

| Specification | Owning elements in this architecture |
|---|---|
| `00` Rules 1–18 | Section 2.3, Section 5, Section 19 |
| `01` Version 1 scope | Section 6 modules; Section 19.4 |
| `01` Development Profiles | **Unassigned — CR-21.** `01` requires this capability, `10` assigns its storage to JSON, and no module in Section 6 owns it. It is the one Version 1 capability that had neither an owner nor a question until this revision |
| `02` Modules and relationships | Section 6, Section 6.11 |
| `03` Package System | Package Manager (6.2), Package Definition layer (5.6), Version Manager (6.4) |
| `04` Project System | Project Manager (6.1), Section 14 lifecycle ordering |
| `05-CONFIGURATION_SYSTEM.md` | Configuration Manager (6.5), Section 11 |
| `05-ENVIRONMENT_SYSTEM.md` | **Unassigned — CR-2** |
| `06` Repository System | Repository Manager (6.6), Section 12 |
| `07` Diagnostics and Repair | Health Manager (6.7), Repair Manager (6.8), Section 13 |
| `08` Workflows 1–8 | L4 workflows (5.4); Sections 12, 13, 14 |
| `09` Roadmap | Buildability confirmed in Section 20.3 |
| `10` Technology Stack | Sections 3, 7, 10, 16; constraints C10–C17 |
| `11` Non-functional requirements | Sections 8, 14, 15, 16, 17; constraints C29–C30, C37–C42 |
| `12` Acceptance specification | Gate G10; Section 9.5 |

## 20.3 Buildability Against the Roadmap

> **As it stood on 2026-07-31.** The requests called open here are answered, except CR-8 and CR-21. See the [index](#index-of-the-decisions).

The architecture is checked against `09-IMPLEMENTATION_ROADMAP.md` to confirm no
phase requires an element scheduled later:

**This table restates Section 21's Blocking column. It is not an independent
list.** Where the two disagree, Section 21 governs and this table is the defect —
an earlier revision of this table omitted four blocking requests, which made the
G12 gate pass on an incomplete reading.

| Phase | Required elements | Blocking requests (from Section 21) | Available |
|---|---|---|---|
| 1 Foundation | Composition Root, logging, error handling, configuration, storage, shell, localization, shutdown | CR-7, CR-9, CR-11, CR-20 — **answered**. CR-4, CR-13, CR-18 — **open** | Slices naming none of the open three may proceed; the phase cannot close |
| 2 Package Management | Package Definition layer, Package Manager, Version Manager, retrieval contract, restore-point mechanism, approval contract, Operation History | CR-1, CR-6, CR-12, CR-14, CR-17, CR-22, CR-23 — all open | Slices naming none of these may proceed; the phase cannot close |
| 3 Project Management | Project Manager, Service Manager, Configuration Manager, Environment, Package Configuration, Development Profiles | CR-2, CR-3, CR-4, CR-5, CR-15, CR-16, CR-21 — all open | Slices naming none of these may proceed; the phase cannot close |
| 4 Repository | Repository Manager, transport, cache, version listing, package update | none of its own — inherits CR-6 from Phase 2 | Proceeds once CR-6 is answered for Phase 2 |
| 5 Diagnostics and Repair | Health Manager, Repair Manager, diagnostics pipeline, approval contract, restore points | none of its own — inherits CR-23 from Phase 2 | Proceeds once CR-23 is answered for Phase 2 |
| 6 Stabilization | All of the above, plus packaging, signing and distribution | CR-8 | Slices other than 6.4–6.6 may proceed; the phase cannot close |

Two entries changed status and the reasons are worth stating, because both were
previously read as safe:

- **Phase 1 is blocked by CR-13 and CR-18**, both moved forward from later
  phases. Elevation determines the application manifest and the process model,
  and both are Phase 1 artifacts: a Phase 1 that ships a manifest chosen by
  default has answered CR-13 by accident, and reversing that answer later
  invalidates the composition root, Section 2.1 and Section 14. CR-18 decides
  whether the operational store is opened under an exclusive lock — stage 9 of
  Section 14.2 declares a storage failure fatal, so two instances is not a
  preference but a startup-behavior decision.
- **Phase 3 gained CR-4, CR-15, CR-16 and CR-21.** The first three were already
  marked blocking for Phase 3 in Section 21 and were simply missing here. CR-21
  is new: `01` requires Development Profiles and no module owns them.
- **Phase 2 gained CR-14 and CR-17**, promoted from non-blocking. Both had been
  named as gates on individual slices in `13` while this register called them
  optional — a third list, which is the defect the consolidation existed to
  remove. Promoting them is the correct resolution rather than deleting the
  gates: detection method determines the structure of the discovery slice, and
  removal semantics determine what the removal slice does with files and
  configuration. Neither slice can be built against an unanswered question.
- **Phases 4 and 5 have no blocking requests of their own.** Revision 1.1 of this
  table listed CR-6 under Phase 4 and CR-23 under Phase 5; Section 21 marks both
  for Phase 2, where they are first needed. A request is listed against the
  earliest phase that needs it, and later phases inherit the answer.

**Blocking is per slice, not per phase.** A phase with an open request is not
frozen: the slices that name that request wait, the rest proceed, and the phase
cannot be *closed* until every request it carries is answered. Reading it as
whole-phase blocking would have frozen all six phases at once, including work
already completed. See Section 22.

## 20.4 Validation Method

1. **Document review** against every gate in Section 20.1, recorded per gate.
2. **Clarification closure**: each blocking request in Section 21 answered and the
   affected section updated.
3. **Approval** of this document.
4. **Structural verification at the start of Phase 1**: once the solution exists,
   the dependency direction of Section 4 is confirmed to be enforced by the build
   before any module code is written. A structure that permits a forbidden
   reference has not been implemented as specified, regardless of whether the
   reference exists yet.
5. **Per-phase re-validation**: gates G3, G4, G5, G6, G8, G9 and G14 are
   re-checked at the end of every phase, because architectural erosion is
   incremental and is never visible in a single change.

   Because erosion is invisible per change, re-checking it by reading does not
   work — a reviewer comparing one commit against `02` will not see the fifth
   small edge added over four months. G3, G4, G5 and the module-edge half of G8
   are therefore carried by the executable conformance checks of Section 3.6, and
   the per-phase activity is confirming those checks still cover the constraints,
   not re-deriving them by hand. What genuinely needs human review is G6, G9 and
   G13 — ownership, scope and deliverability — which no test can judge.

6. **Correction discipline.** When implementation reveals that a section of this
   document cannot be implemented as written, the document is corrected and
   re-approved *before* the implementation diverges from it. A divergence
   recorded only in a code comment is an undocumented architectural decision
   (C34), regardless of how well it is explained there.

---

# 21. Clarification Requests

Per the rules governing this document, no assumption has been made where the
approved specifications are silent. Each item below is a request for a decision,
not a proposal. Items marked **BLOCKING** must be answered before the named
phase begins.

**Answered on 2026-07-31, before Phase 1 implementation began:**

| # | Decision |
|---|---|
| <a id="cr-7"></a>**CR-7** | Arabic **and** English, with full right-to-left support. Implemented in Phase 1: string resources per culture, culture applied before any window is created, `FlowDirection` and `Language` set at the shell root, machine-readable values (paths, versions) pinned left-to-right. |
| <a id="cr-9"></a>**CR-9** | A test project is authorized. `DevServer.Tests` exists; test-only dependencies never ship with the application. |
| <a id="cr-11"></a>**CR-11** | Serilog is approved as the structured-logging sink. It is named only in the composition root and in one Infrastructure type; every other type logs through `ILogger<T>`. |
| <a id="cr-20"></a>**CR-20** | .NET SDK 10.0.302 with the Windows Desktop runtime 10.0.10, confirmed present. The repository path contains `#`, which was smoke-tested against a WPF build before the solution was created. **Since 2026-12-22 it is [.NET 11](#net-11).** |

**Answered on 2026-07-31, closing the Phase 1 gates:**

| # | Decision |
|---|---|
| **CR-13** | **The application runs as a standard user and never requests elevation**, and its machine-modification boundary is the current user's own scope. See below. |
| **CR-18** | **Single instance per user.** A second launch activates the running instance and exits. See below. |
| **CR-4** | **On exit, the application stops the services it started, and only those.** No prompt. See below. |

<a id="cr-13"></a>

**CR-13 — standard user, user-scoped boundary.**

What the application may do:

| Area | Permitted | Not permitted |
|---|---|---|
| Install locations | The user's own application data and a user-chosen download location | The installation directory, `Program Files`, anything machine-wide |
| Ports | Any free port, 80 and 443 included: Windows has no privileged ports (corrected 2026-12-23, CR-55) | A port another program holds |
| Services | Child processes owned by the session that started them | Registering Windows services |
| Registry | `HKEY_CURRENT_USER` only, and only if a Package declares it | `HKEY_LOCAL_MACHINE`, machine environment variables |
| System files | One certificate in the user's own trusted list, and only when they turn on local HTTPS (CR-55) | The hosts file, firewall rules, any other certificate |

Why this answer and not the alternative:

1. **`11` weighs directly against elevation by default**, and Rule 10 forbids adding
   a capability on assumption. Nothing in `01`–`12` requires machine-wide
   installation; the product manages *one developer's* local environment.
2. **Elevation would compound with the trust chain.** Section 12.5 exists because
   this application downloads archives and executes installers. Doing that with
   administrative privilege turns a package manager into a remote-code-execution
   path on the developer's machine — the risk R7 names, at its maximum severity.
3. **The alternative reopens the architecture.** Elevation admits only two shapes:
   the whole application runs elevated, or a separate elevated helper does the
   privileged work. The first is (2). The second introduces the process boundary
   Section 2.1 does not have, and would reopen Sections 3, 4, 5, 14 and 15 — Rule 8
   rejects that complexity when no requirement demands it.
4. **The cost is real and acceptable.** Port 80 is unavailable, so a local web
   server defaults to 8080 and a developer who wants port 80 configures it and
   grants the reservation themselves. That is a smaller price than the security
   posture in (2), and it is reversible: adding elevation later is an edit, whereas
   shipping elevated and withdrawing it changes install locations and the process
   model.

**Consequences elsewhere.** A Package whose vendor installer requires elevation
cannot be installed automatically in Version 1; the application reports that rather
than silently prompting. This constrains **CR-3** without answering it — a Windows
service cannot be registered without elevation, so the service-control mechanism is
child processes unless CR-3 is answered by revisiting this decision. It also settles
the Section 2.1 question: the single-process property holds, and C46's
machine-modification boundary is the table above.

<a id="cr-18"></a>

**CR-18 — single instance per user.**

A second launch signals the running instance to activate its window, then exits
without starting.

This is not a preference. Section 14.2 stage 9 opens the operational store and
declares failure there fatal; two instances sharing one store and controlling the
same child processes would break C21 (determinism), C22 (no unreported partial
state) and Rule 12 directly — two windows could start and stop the same service
while each believes it owns it. The mutual exclusion is per user, not per machine,
because the store lives in the user's own application data: two different users on
one machine have separate stores and may each run an instance.

The check runs at stage 1, before the store is opened and before any window exists,
so the second process consumes nothing it would have to release. Activation uses a
named event — a signal, not a channel, which is why it does not reintroduce the
service boundary Section 2.1 rules out.

<a id="cr-4"></a>

**CR-4 — stop what was started; leave the rest.**

On exit the application stops the services it started, waits a bounded time for each,
and reports any that did not stop. Services it did not start are never touched. The
user is not asked.

1. **It is the rule the product already has, applied at exit.** `08` Workflow 5
   requires stopping a Project to halt "all components started for that Project — and
   only those". Exit is the same event for every Project at once; a different policy
   at exit would be a second rule for the same question.
2. **Leaving them running is a defect, not a convenience.** The user closes the
   window and a database server keeps holding its port with no interface left to
   stop it. The next launch then reports a port conflict — a diagnostic category in
   `07` — caused by the application's own previous run.
3. **Asking is worse than either.** A prompt on every exit is a prompt on a routine
   action, and Rule 12 requires a defined, predictable answer rather than one the
   user re-decides each time.
4. **Bounded, per Section 15.3 rule 4.** A service that does not stop within the
   bound is reported and shutdown continues. Shutdown never hangs on a process that
   will not exit, and never terminates one mid-write to force the issue.

Version 1 has no services yet — they arrive with the Service Manager in Phase 3.
What Phase 1 owes is the shutdown *sequence* with this policy recorded in it, so
that Phase 3 fills a stage that already exists rather than inventing one.

**Answered on 2026-07-31, opening Phase 2:**

| # | Decision |
|---|---|
| **CR-1** | **A dedicated specification was produced and its format demonstrated before approval: `17-PACKAGE_DECLARATION.md`.** The outcome is the closed-set one — six generic step kinds. Declarations are shipped product content; a user may not supply their own in Version 1. |
| **CR-17** | **Detection is two-stage.** Locate read-only from three declared sources — a standard folder plus relative path, the user's `PATH`, or an `HKEY_CURRENT_USER` key. Then confirm by invoking the located executable with a declared version argument, bounded and captured. |

<a id="cr-1"></a>

**CR-1 — what the demonstration changed.**

The format was not approved on argument. `17` §4 expresses install, update, repair,
remove, discovery and diagnostics for three tools chosen to break a naive format in
three different ways — an archive, a server that initializes its own data directory
before it will start, and a vendor installer. All three compose from the same six
step kinds with no branch on identity.

**The proof corrected the claim it was testing.** Section 2.2 previously read "adding
a tool must be a data addition, not a code change", unqualified. That is true for a
tool whose operations compose from existing kinds and false for one that needs a new
kind. The wording is now explicit about both halves, because the unqualified version
would have been falsified the first time someone met a novel tool under deadline —
quietly, by a branch, with nothing to catch it.

One limit is recorded rather than hidden (`17` §4.4): a tool that stores state inside
its own program directory would need a step kind that relocates it. That kind is not
being invented now, because no Version 1 tool needs it and Rule 8 rejects complexity
without measurable value. The point of a closed set is that adding the seventh kind
is a visible, reviewed change.

**Declarations are not user-supplied in Version 1.** A declaration selects executables
to run and paths to write; accepting one from an arbitrary location would make
Section 12.5 decorative, because the file naming what to verify would itself be
unverified. Nothing in the format prevents a signed third-party catalog later — that
is a Version 2 question with its own trust decision.

<a id="cr-17"></a>

**CR-17 — why the two stages are separated.**

They carry different risk and deserve different rules. Locating is read-only and may
scan; confirming executes something. Separating them means the executing half touches
exactly one thing — the candidate the user already installed, already on their own
`PATH` — invoked with separated arguments, no shell, no window, and a timeout.

`HKEY_LOCAL_MACHINE` is deliberately not a source. CR-13 confines this application to
the user's scope, and a machine-wide registration describes an installation it must
not assume it may manage.

A candidate that is found but cannot be confirmed is reported as **found, version
unknown** — never guessed. Section 13.1 rule 3: a detector that asserts what it
cannot support does more damage than one that admits uncertainty.

**Answered on 2026-07-31, mid-Phase 2:**

| # | Decision |
|---|---|
| **CR-12** | **Distinct records, bounded by count.** Operation History is a structured, queryable record of state transitions; the log is a diagnostic stream. They differ in audience, schema and lifetime. The history keeps at most **1000 entries application-wide**, pruned oldest-first **at startup**. An entry is never pruned while a live restore point references it, nor while it is the most recent entry for a Package that is still installed. |
| **CR-14** | **Removal deletes the versioned root and nothing else.** Configuration this application rendered inside that root goes with it. Anything outside it — a data directory, the user's own configuration, project files — is **retained and reported as retained**. Removal is recorded, not erased. A Package that something else depends on is not blocked from removal, but the approval names every referrer. |
| **CR-23** | **Restore points protect update, repair and remove — not install.** Captured: the installation record, the rendered configuration under the versioned root, and the declared service definition. Not captured: the artifact payload, and any data directory outside the versioned root. A point is released on success, retained on failure, bounded at five per Package, and survives restart. A failed restore is **fatal and reported** (Section 17.2 class 3). |

<a id="cr-12"></a>

**CR-12 — why two records rather than one.**

The log is written for whoever is diagnosing; the history is written for the user, and
for the application itself on the next start. That difference decides the rest:

1. **Different consequences of loss.** A missing log line costs a clue. A missing
   history row costs the answer to "what did this application do to my machine, and
   did it finish". So a history write that fails is an operation failure; a log write
   that fails is not, and must never be.
2. **Different schema guarantees.** The log may change format between builds. The
   history is queried by the application, so its shape is a contract.
3. **Different reduction policy.** Logging may be turned down to warnings without
   losing a capability. History may not be turned down at all — it *is* the capability.

**The schema, one row per operation attempt** — not per step:

`OperationId` · `StartedAt` / `CompletedAt` (UTC) · `PackageId` · `Version` ·
`Operation` · `Outcome` · `ProblemCode` · `DeclarationRevision` · `RestorePointId` ·
`StepsCompleted` / `StepsTotal`.

`Outcome` distinguishes **Declined** from **Refused**: declined is the user answering
no; refused is the application declining to run at all. Conflating them would make an
application that protected the user indistinguishable from a user who changed their
mind — and the second needs no investigation while the first does.

`StepsCompleted` / `StepsTotal` are stored because Rule 13's partial-completion report
has to outlive the process that produced it. A partial state the user only learns about
in a dialog they already dismissed is not a report.

`ProblemCode` is a stable code and never a sentence (Section 17.3 rule 5), which is what
lets a history row written in one language be read in the other.

**Retention is by count, not by age.** A machine used twice a year would lose its whole
history under a ninety-day rule while a machine used daily would keep a week of it. The
bound has to track the thing that actually grows, and what grows is entries.

Two entries are exempt from pruning, each because pruning it breaks something specific:
one a **live restore point references** — the point would become unexplainable — and the
**most recent entry for a Package still installed**, which is the record of how the thing
on disk got there.

**Pruning runs at startup, not on write.** A write path that also deletes is a write
path that can fail while deleting — and the operation reported as failed would then be
the one the user just asked for, for a reason that had nothing to do with it.

<a id="cr-14"></a>

**CR-14 — removal stated as a boundary, not as a list.**

Removal deletes exactly one **versioned root** — the path the Version Manager derives
from identity and version. It is the same derivation installation used, so "removal does
not affect unrelated Packages" (`03`) holds by construction rather than by care.

1. **Configuration inside the root goes with it.** `renderTemplate` targets
   `{root}/…`, so it was produced by the install and is reproduced by the next one.
2. **A data directory is retained, and the retention is reported.** A database server's
   data directory is user work that the Package merely hosted; deleting it because a
   Package was removed would destroy the one thing on the machine that cannot be
   downloaded again. Silence would be nearly as bad — the user would find the disk
   unchanged and have no idea why, and would delete it by hand without knowing what it
   was.
3. **Retention wins over the root boundary when the two disagree.** A declaration may
   place its data directory *inside* the versioned root, and deleting the root would
   then take it. So the boundary is not the last word: the data directory is retained
   whichever side of the root it falls on, the rest of the root is removed around it,
   and the root itself is left in place when something survives inside it. This is the
   one place where removal is deliberately incomplete, and it is reported as such rather
   than reported as success. `17` §4.4 already records the related limit — a tool that
   keeps state in its own program directory needs a step kind that relocates it — and
   until that kind exists, retaining is the only behaviour that does not destroy work
   the user cannot get back.
4. **Nothing under a Project is touched**, per `04`.
5. **Dependants are named, not blocked.** Verification runs before approval, and every
   Package that requires the target is listed in the approval. It is the user's machine;
   what they may not have is a removal that happens without saying what it breaks.
6. **Removal is recorded.** `Removed` is a state, not the absence of a record — which is
   why a Package that was never installed reports `Available` instead.

What a removal's restore point captures follows from this, rather than the reverse:
the installation record and the rendered configuration, because **restoring a removal
means installing again from a verified source, not un-deleting the payload.**

<a id="cr-23"></a>

**CR-23 — restore points, and why install is excluded.**

1. **Install has nothing prior to preserve.** It creates a root that did not exist, and
   its undo is deleting that root — derived, bounded, and requiring nothing to be
   captured first. The other three change state the user already had, which is the
   entire distinction. This is also why the pipeline already refused exactly update,
   repair and remove while this request was open.
2. **What is captured is what cannot be re-derived**: the installation record, the
   rendered configuration, and the declared service definition. Everything else in the
   blast radius is reproducible from the declaration plus a verified artifact.
3. **What is deliberately not captured.** The extracted payload: copying an installation
   in order to protect an installation doubles the disk cost of every update and
   protects nothing a re-download would not. The data directory: too large to copy and
   too important to copy badly — it is excluded from the *operation* instead (CR-14),
   which is a stronger guarantee than backing it up.
4. **Released on success, retained on failure.** Bounded at five per Package, oldest
   released first, and **surviving restart** — recovery that does not survive a crash is
   absent exactly when it is needed.
5. **A failed restore is fatal and reported.** The alternative is logging it and
   carrying on, which leaves a Package the application believes it repaired. The Package
   becomes `Failed`, the report names what was and was not restored, and the point is
   retained rather than released so a second attempt is still possible.

**Answered on 2026-07-31, closing Phase 2's remaining gates:**

| # | Decision |
|---|---|
| **CR-5** | **The seam is editability, not subject.** Configuration — Project or Package — is **JSON**, and SQLite holds none of it. A Package's configuration is one JSON file **inside its versioned root**, so it is version-isolated by construction, captured by the restore point (see **CR-5 — corrected, 2026-08-02**), and removed with the version. SQLite holds the *installation record* only: what was created, where, from which declaration revision. The rendered technology file (`php.ini`, `server.ini`) is a **derived artifact**, not an authoritative one. |
| **CR-6** | **The Official Repository is the vendor's own HTTPS distribution point, declared per version. The trust root is a separate integrity index shipped with the application.** Nothing is hosted by this project. The Local Cache Repository is the application's own download directory, consulted first — and a cache hit **never** skips verification. |
| **CR-22** | **Yes — one Core contract, realized once now and extended later.** Phase 2 builds the whole retrieval-and-verification path behind `IArtifactSource`. Phase 4 adds what `06` also requires and Phase 2 has no consumer for: search, cross-repository version listing, availability reporting, repository definitions as configuration. Phase 4 extends the surface; it does not replace the implementation. |

<a id="cr-5"></a>

**CR-5 — why `10` already decided this, and what was being read wrongly.**

`10` assigns *Registered Projects*, *Installed Packages* and *Package Versions* to SQLite,
and *Package Templates*, *Repository Definitions* and *Default Configurations* to JSON.
"Package" appears on both lists, which is what made this look undecided. It is not: the
lists are not split by subject, they are split by the two rules underneath them —
**operational data never in JSON, human-editable configuration never in SQLite.**

Package Configuration is the thing a developer opens and edits. That settles it, and it
settles Project Configuration the same way.

| Datum | Authoritative location |
|---|---|
| Package Configuration values — port, data directory, declared-default overrides | **JSON**, one file inside the versioned root |
| The rendered `php.ini` / `server.ini` | **Derived.** Produced by `renderTemplate` from the values above; authoritative nowhere |
| Installation record — root, created paths, declaration revision, installed at | **SQLite** |
| Project Configuration | **JSON**, one file per Project |
| Project registration — identity, path, state | **SQLite** |

**Inside the versioned root, not beside it.** Three properties follow that no other
location gives all of: two installed versions can carry different ports without
interfering (`03` isolation, by construction); a failed repair or removal restores the
file from the restore point that captured it; and removing the version removes its
settings, which is what CR-14 rule 1 already says happens to configuration inside the
root. Put the file beside the root instead and each of those three has to be arranged by
hand, correctly, every time.

<a id="cr-5-corrected"></a>

**⚠️ CR-5 — corrected, 2026-08-02. The second property was asserted before it was true.**
The sentence above originally read that "Section 12.5's restore point already captures the
configuration under that root" — and the live-rollback run on 2026-08-02 proved it false.
The restore point captures the files a plan *names*, and the authoritative file's name
(`devserver.config.json`) is a constant private to the Infrastructure configuration store:
no layer permitted to plan may read it (Rule 3), so it was on no `ConfigurationFiles` list,
in no restore point on any machine. A removal deleted it and restored nothing, silently
discarding the user's chosen port. Made true rather than merely re-claimed: the L1
restore-point realization now captures the file directly, beside the rendered ones — the
configuration store and the realization are both Infrastructure, so one may know the
other's file without crossing a layer (§6.13). Left beside the original wording rather than
overwriting it, so a reader cannot mistake a claim that was corrected for one that always
held. (The same sentence said "a failed update"; CR-23 was itself corrected — update
leaves the protected set — so it now reads "a failed repair or removal".)

**The rendered file is derived, and the application says so rather than pretending
otherwise.** `renderTemplate` is declared to the user as an **Overwrite** effect in the
approval, so repair and update re-render it and the user is told before it happens. The
alternative — treating a hand-edited `php.ini` as authoritative — would require this
application to parse a format it deliberately does not know (Rule 3), and it would make
repair unable to repair the one file most likely to be broken.

**⚠️ `13` slice 2.9 had already answered this, wrongly, while the request was open.** It
read "initialize Package Configuration from the declared defaults **into the installation
record**" — which places human-editable configuration in SQLite and breaks `10`'s third
storage rule. It is corrected there. This is exactly the defect `13` §5.3 rule 4 names:
the assumption was not argued, so nobody noticed it was a decision.

**A consequence that is recorded rather than decided: CR-25.** An update installs into a
*new* versioned root (`17` §4.4), so the new version's configuration initializes from
declared defaults and a port the user changed does not follow it. Whether an update should
carry the previous configuration forward is a real question with a real answer either way,
and answering it here — inside an answer about storage — would be settling it silently.

<a id="cr-6"></a>

**CR-6 — the vendor's source, and a trust root that is not the vendor's.**

C45 requires the integrity reference to come from somewhere the artifact's own declaration
does not control. That single constraint decides the shape: **two independent origins.**

1. **Where the bytes come from:** the vendor's own HTTPS distribution point, named per
   version in the shipped declaration. `DeclaredVersion.Source`.
2. **What they must hash to:** an integrity index shipped and versioned with the
   application binary, addressed by `DeclaredVersion.Reference` — a reference *into* the
   index, never the hash itself.

A declaration that carried both would prove only that the file matches what that same file
said it should be. The format already forbids it and the parser already rejects it; this
decision is what makes that rejection mean something, because it names the other origin.

**Why not a project-hosted index.** It would mean redistributing vendor binaries, with the
licensing that implies; it would put this project under an uptime obligation that `06`'s
"repository unavailable" clause then has to absorb; and it would move the trust root from
*the vendor plus hashes we shipped* to *one server we run* — a single point whose
compromise silently poisons every installation on every machine. Rule 8 asks for the
simplest sufficient approach, and hosting nothing is simpler than hosting something.

**The Local Cache is a cache, not a second trust root.** It is consulted before the
network, and **a cache hit is verified against the same index as a fresh download.**
Skipping verification on a cache hit would make the cache directory the cheapest way to
install anything on the machine — a file a user could be talked into placing, that the
application would then extract and execute without checking.

<a id="cr-22"></a>

**CR-22 — one contract, and why Phase 2's half is not a stub.**

`IArtifactSource` is defined in the Core now. Phase 2 realizes retrieval and verification
completely; Phase 4 adds discovery.

1. **The contract is the same because the capability is the same** — *give me this
   artifact, verified*. What Phase 4 adds is finding out what exists, and in Phase 2
   nothing needs to: the catalog is shipped, closed, and known.
2. **Building the Repository Manager now would build the half nobody uses.** Search,
   cross-repository listing and availability reporting have no consumer until Phase 4.
   Rule 8 rejects work with no measurable value at the time it is done.
3. **Calling an HTTP client from the installation workflow would be worse than either.**
   It puts transport in L4, against Rule 3, and against `06`'s own requirement that the
   Repository System stay independent of the transport mechanism.

**Phase 2's realization is complete, not provisional.** The retrieval path built now is
the one that ships: HTTPS with certificate validation, no downgrade, verification before
extraction. "We will do it properly in Phase 4" is the sentence that ships an unverified
download, so it is not available here — **there is no API in this design that returns an
unverified artifact.** Verification happens inside retrieval, so no caller can forget it,
and no future caller can be written that forgets it.

**Answered on 2026-07-31, with the update slice:**

| # | Decision |
|---|---|
| **CR-25** | **An update carries forward every value the new version still declares, and reports the ones it cannot.** A key the new declaration no longer declares is **dropped and named**, never written. A key that is new takes the new default. The carry is announced in the approval before anything is written, and the **previous version is not removed** — it stays installed, with its own configuration, resolvable by explicit version. |
| **CR-23 — corrected** | **Update leaves the protected set.** Building it showed the premise was wrong: all three shipped update shapes install into a *new* versioned root and modify nothing prior. Protected operations are now **repair and remove**. |

<a id="cr-25"></a>

**CR-25 — three cases, and the middle one is the whole question.**

Configuration is keyed by the declaration's own placeholder names (CR-5), and each version
declares its own set. So an update meets exactly three cases:

| Case | What happens | Why |
|---|---|---|
| The key exists in both | **The user's value wins** | They set it deliberately, and the new version still has somewhere to put it |
| The key exists only in the old configuration | **Dropped, and named in the approval** | See below |
| The key is new in the new version | **The new declared default** | There is nothing to carry |

**Why a dropped value is dropped rather than kept.** `renderTemplate` substitutes only the
values a declaration declares. A carried-over key the new version does not declare would
sit in the configuration file substituting into nothing — **the setting would appear
preserved and would not be in force.** That is worse than either alternative: a value that
is visibly gone gets re-entered, and a value that is silently inert gets debugged, at
length, against a tool that is behaving exactly as configured.

**Why not carry nothing.** The user set the port to 8080 because 3306 was taken. An update
that quietly restores the default produces a service that will not start, from a change
they did not make and cannot see.

**Nothing is carried silently.** Both lists — carried and dropped — are named in the
approval, before a byte is written. A configuration decision the user is not shown is a
configuration decision they debug later without knowing it was made.

**The previous version is not removed, and the update does not offer to.** `03` requires
versions to coexist and `17` §4.4 has all three shapes installing into a new root, so the
carry is a **copy, never a move**. If a carried value turns out to be wrong for the new
version, the old installation is still there, still holding its own configuration, still
resolvable by naming its version. Removing it is a separate operation with a separate
approval — bundling a deletion into an update would delete something the user approved an
*installation* for.

<a id="cr-23-corrected"></a>

**⚠️ CR-23 — a correction to an earlier answer in this section.**

CR-23 placed update in the protected set on the grounds that it "changes state the user
already had". **That is false for update as `17` §4.4 defines it.** All three shapes —
including Git's, whose installer is directed at `/DIR={root}` — install into a *new*
versioned root and touch nothing that was there before.

So the restore point an update captured protected nothing. It captured the *previous*
installation's record and configuration, which an update never modifies; a rollback would
have restored data that was never changed while leaving the new root orphaned. Ceremony
that looks like safety is worse than no ceremony, because it stops anyone asking.

**The protected set is repair and remove.** Repair re-extracts and re-renders inside an
existing root; remove deletes one. Install and update both create a root that did not
exist, and the undo for both is removing what they created.

**What actually protects an update is stronger than a restore point: the previous version
is still installed.** Not a copy of the old state — the old state, in place, still running
if it was running. That is why this correction makes the design safer rather than looser:
the mechanism that was doing nothing has been replaced by naming the property that was
doing the work all along.

**Answered on 2026-07-31, with the Environment slice:**

| # | Decision |
|---|---|
| **CR-24** | **Many Projects to one Environment.** The contradiction dissolves once the Environment holds **no reference to a Project at all**: the reference runs Project → Environment and only that way. "Each Project shall reference one Environment" and "Multiple Projects may reference the same Environment" are then both true, and the casualty is the one line that made them impossible together. |
| **CR-15** | **Compatible means the Environment supplies every Package the Project requires, at a version inside the Project's range.** It is the dependency check of `03` aimed at the Environment's package set instead of at the machine — the same rule, the same code, no new concept. |
| **CR-2** | **A tenth module: the Environment Manager** (Section 6.10). Not folded into the Project Manager, because an Environment is shared and a thing several Projects share cannot be part of any one of them. |

<a id="cr-24"></a>

**CR-24 — the line that had to go, and why it is the right one.**

`05-ENVIRONMENT_SYSTEM.md` says three things, and any two of them can hold:

1. *Environment Components — an Environment may reference:* **One Project**
2. *Environment Assignment:* **Each Project shall reference one Environment**
3. *Environment Assignment:* **Multiple Projects may reference the same Environment**

Keep (1) and you cannot have (3): an Environment that names one Project cannot be
shared. Drop (1) and both survive untouched.

**Dropping it costs nothing, which is what makes it the right one.** A Project knows its
Environment; the reverse is a query — *which Projects reference this one* — and a query
is always available while a stored back-reference has to be maintained, and goes wrong
the first time a Project is removed. The other two are a **shall** and an explicit
permission in the section that governs assignment; (1) is an entry in a *may reference*
list describing components.

**Sharing is the point of the feature.** A developer with five projects on PHP 8.3 and
MariaDB 11.4 wants one Environment, not five copies of the same answer — and one running
database serving all five, which is what a shared Environment is *for*. Reading it
one-to-one would make the phrase "when compatible" dead text, and dead text in a
specification is usually a sign the reading is wrong.

<a id="cr-15"></a>

**CR-15 — compatibility is a check that already exists.**

A Project is compatible with an Environment when **every Package the Project requires is
supplied by that Environment at a version inside the Project's required range.** That is
`03`'s dependency verification with a different set to look in: `PackageRequirement` with
its inclusive bounds, `UnmetReason` distinguishing *not supplied* from *supplied at the
wrong version*, and the same rule that any one supplied version inside the range
satisfies it.

**Configuration is deliberately not part of the criterion.** An Environment supplies one
configuration per Package, because CR-5 puts that configuration inside the versioned root
and the Environment names the version. So two Projects sharing an Environment share its
port — and a Project that needs a different port does not have an *incompatibility to
detect*, it has a different Environment. Adding a configuration clause here would invent
a comparison between a Project requirement that `04` does not define and a value that is
already unique by construction.

**The two reasons are reported apart, because the user's next move differs**: a Package
the Environment does not supply is added to the Environment; a Package at the wrong
version is a version the Project or the Environment has to move.

<a id="cr-2"></a>

**CR-2 — why a tenth module rather than a bigger Project Manager.**

Given CR-24, an Environment is shared, has its own identity and status, and has a
lifecycle — create, assign, validate, activate, deactivate — that does not begin or end
with any Project. Rule 1 asks for exactly one owner; the question is only which.

1. **Shared state cannot belong to one of its sharers.** Every Project Manager operation
   would have to be careful not to mutate on behalf of one Project something four others
   depend on. That care is not enforceable, and it is exactly the kind of care that holds
   until the week someone is in a hurry.
2. **The two lifecycles are not the same event.** Starting a Project and activating an
   Environment look alike from one Project's side and are entirely different from the
   Environment's: deactivating stops what several Projects were using.
3. **Its edges are the ones the work needs and no more.** Environment Manager → Package
   Manager, for the one question it cannot answer itself. Project Manager → Environment
   Manager. Nothing else, and in particular no edge to the Service Manager: the states
   that depend on services arrive as input (see below).

**Status is derived, never stored.** `05` lists *Current Status* under Environment
Identity, which reads like a column. It is not one: a stored status is correct until the
moment someone removes a Package, and then it is a record asserting *Ready* about an
Environment that is not. What is stored is identity, name and the Packages it supplies;
the status is computed from those plus what is installed.

**Running and Stopped are computed from input this module is given, not from anything it
observes.** The Service Manager owns service state (§6.13) and does not exist yet —
**CR-3**. Taking the states as an argument, the way resolved steps and resolved
requirements already arrive, means this module needs no edge to a module that has not
been designed, and no opinion about whether a service is a child process or a registered
Windows service. **Activate and Deactivate are refused** until CR-3 is answered, in the
same way and for the same reason the operation pipeline refused update, repair and remove
while CR-23 was open.

**Answered on 2026-08-01, with the package operations slice:**

<a id="cr-28"></a>

**CR-28 — a repair retrieves, by the same path as an installation, under one approval.**

The three questions have to be answered together because each one changes the other two,
and all three follow from what is already written rather than from a preference.

**1. Does a repair retrieve? Yes.** `07`'s acceptance criteria require that "supported
repair operations can be executed", and `17` §4 — the demonstration that closed CR-1 —
gives **all three** of its shapes a repair that acts on the artifact: `extractArchive` for
the two archives, `runInstaller` for the vendor installer. A repair that cannot retrieve is
therefore a repair that cannot run **for anything in the catalog**, which would make a
capability `07` requires permanently unavailable and would contradict the format's own
demonstration.

*(The request was raised naming two of the three. That was wrong: `runInstaller` needs the
artifact exactly as `extractArchive` does, and the miscount was found while implementing
the answer. It is corrected here rather than left in the raised text, because the register
is what a later reader trusts.)*
The verifier says the same thing from the other side: `IInstallationVerifier` reports the
recorded paths that are **missing**, and putting missing files back is not something that
can be done without the file they came from.

This does not widen what a repair may touch. `07` restricts a repair to the components
related to the reported issue; re-extracting an archive into that Package's own versioned
root is exactly that, and the containment rules of §12.5 rule 3 and C37 apply unchanged.

**2. Cache or network? Neither — the same retrieval as an installation, and that is not a
new rule.** Rule 6 requires one workflow for every package operation, and installation
already retrieves through the Repository Manager, which is cache-first (§12.3) and verifies
both origins identically (§12.6). Answering this question with a *new* policy would be the
second retrieval path Rule 6 exists to forbid.

The cache-first order matters more here than anywhere else, and it is worth saying why
rather than inheriting it silently: **a repair is triggered because something is already
broken**, often on a machine whose network is part of what is wrong. §12.2 makes the
offline case ordinary, and the cache is what lets a repair work in it.

**3. Does the user approve the download separately? No — one approval, with the retrieval
named among its effects.** `07` requires approval "before execution", singular, and C23
requires it to be explicit rather than defaulted. `ApprovalService` already lists **every**
effect rather than summarizing, because `07`'s restriction to related components is
something a user can only check against a list they can read. So the retrieval appears
there, and the user is told a download will happen before it does.

A second prompt in the middle of the operation was rejected on the same grounds: it would
make repair the only operation with two consent gates, and a user who has already approved
an operation being asked again mid-flight learns to dismiss prompts — which is the failure
C23 exists to prevent, arrived at by way of asking too much rather than too little.

**Two consequences worth recording rather than discovering.**

**A repair now refuses on every shipped Package, exactly as an installation does.** The
integrity index carries placeholders, so retrieval refuses and the repair stops before any
step runs — with the environment untouched and the restore point unused. That is the
correct outcome and it is not a regression: before this answer the repair refused earlier,
for a reason the user could do nothing about. Now it refuses at the point the shipped
content is actually deficient, which is the reason a user can act on.

**A repair is bounded by the version that is installed, not by the newest declared one.**
The installation record carries the version and the declaration revision; the artifact
retrieved is that version's. A catalog that no longer declares the installed version cannot
supply one, and the repair is refused and reported rather than quietly repaired from a
different version — which would be an update performed under the name of a repair. This is
the same rule §10.4 and CR-14 already apply to removal: the record decides, not today's
declaration.

<a id="cr-29"></a>

**CR-29 — both facts are established by the layer that owns them, and neither is
composed by the layer that wants them.**

The request names two gaps. They look unrelated and they have the same shape: a fact
about *this machine* was being asked of a layer that may only read *declarations*, or a
fact stated in a *declaration* was being asked of a layer that may not read one. Each is
answered by adding the member to the layer that already owns the fact — not by letting
the caller compose it, which is what both gaps were quietly inviting.

**(a) Dependants — an L2 projection, intersected with installed state by the Version
Manager.**

"Which installed Packages require this one" is two facts, not one. *Requires* is declared
(`DependsOn`, `17` §3.3) and only L2 may read a declaration (Rule 3, §5.6). *Installed* is
the Version Manager's, and it owns nothing else. Neither layer can answer alone, and the
answer is not to let one of them learn the other's job:

1. A new L2 projection reports, for a target and a set of candidates, which candidates
   declare a requirement on the target. It performs no IO and reads only the catalog it is
   given — `IServiceEndpointSource` and `IPackageIndexSource` established this exact
   arrangement, and this is the third instance of it rather than a new pattern.
2. `IVersionManager` gains the member the register said it already had. It reads the
   installed set, hands the candidates to the projection, and returns the dependants.

**Why not on the Package Manager**, which is where a reader might expect it: the Package
Manager may reach the Version Manager (`02`), and the reverse edge does not exist. Putting
it there would mean the removal workflow answering a question about installed state that
the Version Manager owns — and the module graph would have to grow an edge to make it
legal.

**What the user sees changes, and that is the point.** `removal.dependants_unknown` was
raised on every removal because nothing could ever populate the list. It now means what it
says: the catalog no longer declares this Package, so its requirements cannot be read.
CR-14 rule 5 is unchanged — dependants are **named and never used to block**. The
difference is that the sentence CR-14 rule 5 was written to guarantee is now true.

**(b) The data directory is a location, and locations belong to `IAppPaths`. The supplied
values are a declaration's, and only a planner can report them.**

Two halves, answered separately because they fail differently.

**The data directory: a base on `IAppPaths`, derived per Package by the Version Manager.**
`IAppPaths` gains one base directory and nothing more — it holds bases, and §5.6 forbids
any other layer from composing a destination out of one. The per-Package derivation goes
beside `VersionedRoot` on `IVersionManager`, for the reason that member exists: one
derivation, so two callers cannot compose the same path differently.

**It is keyed by Package and not by version, and that is load-bearing.** CR-23 answered
that an update installs into a *new* root, and CR-25 answered that configuration is
carried forward. A data directory under the versioned root would therefore be abandoned by
every update — the developer's databases left in the old version's folder while the new
one starts empty, which is the update operation destroying the data it exists to preserve.
CR-14 rule 2 already required it to sit outside the versioned root so removal cannot take
it; this states the second reason, which is the one that bites sooner.

**The supplied values: the planner reports what an operation requires, before it is
approved.** The placeholders an operation needs are stated in its declared steps, and the
planner is the only thing that reads them. It gains a member reporting which placeholders
an operation requires and which of them the application supplies itself (`{root}`,
`{dataDir}`), so what is left is exactly the set a person must decide.

**A missing value is refused before approval, not discovered during execution.** This is
the whole reason the gap was worth a request. Today an install with an unsatisfied `{port}`
passes approval, opens a restore point, retrieves an artifact, and fails inside step
resolution — the user having approved an operation that could not have succeeded. The
refusal moves to the point where the user can still act, and names the placeholder.

**Not answered here, deliberately:** what a *default* for such a value would be. The
declaration's configuration defaults already carry one where the Package states one
(`05`, slice 3.6); where it states none, the operation is refused rather than defaulted,
and §12.5's reasoning about a guessed port applies unchanged.

<a id="cr-30"></a>

**CR-30 — Packages are placed by a declared attribute: `shared` or `managed`.**

Raised and answered together on 2026-08-01, from a product requirement: the tools a
developer uses from any shell — a runtime, a package manager, a version control client —
are not the same kind of thing as the servers a local environment is built from, and
burying the first kind inside this application's data folder makes them useless as what
they are.

**The distinction is declared, never inferred.** A new field on the declaration, closed to
two values. The Core reads the field and branches on nothing else; a Core that decided
placement by looking at a Package's type — or worse, its name — is precisely the Rule 3
erosion the conformance suite scans for.

| | `managed` | `shared` |
|---|---|---|
| Examples | the local server components | the general-purpose command line tools |
| Location | the versioned root under this application's data (unchanged) | one user-scope program directory per tool, outside this application's data |
| Versions | many, isolated — `03` unchanged | **one current**, by definition |
| On update | new root installed beside the old; the old stays | new version installed, **then** the previous one removed |
| Reachable from a shell | no, and it should not be | yes — the user's own `PATH` |

**Version isolation is not weakened; it is inapplicable.** `03` requires that installing
one version not disturb another. For a `shared` tool there is no other version — being
singular is the property the developer is asking for, because two of them on one `PATH` is
the defect, not the feature. The isolation rule continues to hold, unchanged and checked,
for every `managed` Package.

**Removal of the previous version happens after the new one is in place and verified, never
before.** Ordering, not politeness: the reverse leaves a developer with no working tool if
the second half fails, and Rule 13 requires the environment preserved on failure.

**⛔ One half of this is refused under CR-13, and the refusal is not negotiable here.**

The requirement as stated is that an *already installed* tool be updated **in its own
folder**. Where that folder is one this application created, that is exactly what the table
above does. Where it is `C:\Program Files\…` — which is where a vendor installer run by an
administrator puts these tools, and where CR-17's detection will in fact find them —
writing to it requires elevation, and CR-13 answered that this application never elevates.

So:

- **Found in a location this application owns** → updated in place, previous version
  removed. The requirement, met.
- **Found anywhere else** → **reported, never touched.** Its path and version are shown,
  and the user is told this application will not modify an installation it did not create.
  It is not silently duplicated either: installing a second copy onto the same `PATH` is
  the two-versions defect arriving by the back door.

**This is a real reduction against the requirement as given, and it is stated rather than
discovered.** Making the other case work means reopening CR-13 — and CR-13's own reasoning
(argument 2: this application downloads archives and runs installers, and doing that
elevated is R7 at its maximum) applies with full force to exactly these Packages, because
these are the ones whose vendors ship installers.

**Confirmed by the owner on 2026-08-01, and built the same day.** The refusal stands: an
installation this application did not create is reported and left alone. `node`, `composer`
and `git` declare `Shared`; the destination is derived by `IVersionManager.SharedRoot` with
no version component, and `IUserPathRegistry` — a new outward capability (Section 6.13,
Section 8.2 Category A) — writes the user hive and nothing else.

**One consequence found while building it, and left open rather than hidden.** A `Shared`
update extracts the new version over the directory the old one occupies, because the two
resolve to the same path by definition. Files the old version had and the new one does not
therefore survive the update. The correct shape is to install into a temporary root, verify,
and swap — which is the same install-then-replace ordering this answer already requires, one
level lower. It is **not built**, and an update of a shared tool is accordingly not yet
equivalent to a clean install of it.

<a id="cr-32"></a>

**⛔ CR-32 — the user's `PATH` cannot win against a machine-wide installation, and CR-30's
answer said it could.**

Raised 2026-08-01 from a user report, and it contradicts a sentence written into CR-30 four
hours earlier. The report: `composer -V` in a shell answered **2.10.1** while this
application had installed **2.10.2** as a `Shared` Package and registered its directory.

**What was wrong.** `IUserPathRegistry` prepends, and CR-30 recorded that "the point of
registering it is that this version is the one that resolves". Prepending is real — but it
is prepending *within the user block*, and **Windows composes the search path as the machine
block first and the user block after it.** A machine-wide installation therefore resolves
ahead of everything this application can write, always.

Verified on the reporting machine rather than reasoned about: `C:\ProgramData\ComposerSetup\bin`
and `C:\Program Files\Git\cmd` sit in the machine block; the entry this application wrote is
first in the *user* block and still loses.

**This is CR-13 arriving from a direction nobody looked.** CR-13 refused elevation and
CR-30 accepted the consequence for *writing* — an installation under `C:\Program Files` is
reported and never modified. What neither noticed is that the refusal also costs
**precedence**: without the machine block, a `Shared` tool cannot be made the one that runs
while a machine-wide copy of it exists.

**What is still true.** Where no machine-wide copy exists, the user entry resolves normally
and the feature works as described. The defect is bounded to the overlap case — which is
also the common one for exactly the tools `Shared` was introduced for.

**Not fixable under CR-13, and the honest options are three:**

1. **Say so.** Detect that a machine-wide installation shadows ours, and tell the user
   plainly: this version is installed, your shell will keep running the other one, and here
   is where it is. No elevation, no surprise, and the user removes the other copy if they
   want to. **Recommended, and it is the only option that is honest today.**
2. **Reopen CR-13** for this one operation — write the machine block with elevation. It
   reopens the argument CR-13 settled and buys precedence for a `PATH` edit.
3. **Withdraw the promise.** Keep `Shared` placement for the layout and stop claiming the
   installed version is the one that resolves.

**Answered by the owner on 2026-08-01: option 3 — elevate, and manage machine-wide
installations too.** The widest of the three, chosen after the cost was stated. **This
reverses CR-13**, and the reversal is recorded below rather than by editing CR-13's text,
so the original decision and its reasoning stay readable beside what replaced them.

<a id="cr-13-revision-2"></a>

## CR-13 revision 2 — elevation is permitted, through a separate elevated helper

The refusal is withdrawn. What replaces it is **not** "the application runs elevated" — that
is the shape CR-13 argued against most specifically, and nothing in this answer requires it.
The application keeps running as a standard user and gains a **second process** that is
launched elevated, on demand, for the operations that need it:

| | unelevated — the application | elevated — the helper |
|---|---|---|
| Retrieval and verification | ✅ everything | never |
| Extraction into user-scope roots | ✅ | never |
| Writing the **machine** `PATH` | ✗ | ✅ |
| Removing or updating an installation the application did not create | ✗ | ✅ |
| Running a vendor installer that demands elevation | ✗ | ✅ |

**The download stays unelevated, and that is the one line CR-13's reasoning that still binds
draws.** Argument 2 of CR-13 was not "elevation is bad" — it was that *retrieving an
artifact from the network and executing it with administrative privilege* is R7 at maximum
severity. That remains true and remains refused: the helper never downloads. It receives a
path to a file the unelevated side has already retrieved **and verified against a published
digest** (§12.6, C45), and the verification is what makes handing it to an elevated process
defensible at all.

**Consequences, named now rather than discovered:**

1. **§2.1's single-process property is gone.** CR-13 said so and it was right. A process
   boundary, an interface across it, and a failure mode where the helper cannot be started
   or is refused at the prompt — all now exist and all need designing.
2. **Every elevated action needs its own approval**, distinct from C23's operation approval.
   "Install this package" and "modify software this application did not install" are two
   different consents, and folding the second into the first is how a user ends up
   authorising something they did not read.
3. **CR-30's refusal is withdrawn.** An installation under `C:\Program Files` may now be
   updated or removed. `Shared` placement stands; what changes is that its `PATH` entry can
   be written where it actually wins.
4. **Elevation must remain refusable.** A user who declines the prompt gets the unelevated
   outcome — installed to user scope, shadowed, and **told so** — never a failure and never
   a silent partial.

**Not built.** This is a phase of work, not an edit: manifest, helper, the boundary between
them, the second approval, and the refused-elevation path. Until it exists, the behaviour is
the one CR-32 describes and the shadowing is reported rather than resolved.

**Two smaller defects found with it, both fixed rather than raised:**

- **A removal left its `PATH` entry behind.** The files were deleted and the entry stayed,
  leaving the user's search path pointing at a directory that no longer existed.
  `RemovalWorkflow` now unregisters the install root unconditionally — `Remove` is
  idempotent and a `Managed` root was never registered, so it is a no-op for everything
  else.
- **`composer` is placed as `composer.phar` with no launcher.** Windows resolves `.exe`,
  `.bat` and `.cmd`; a bare `.phar` on the path is not runnable by name whatever the
  precedence. The declaration needs a rendered `composer.bat` beside it, and does not have
  one yet.

<a id="cr-31"></a>

**CR-31 — MySQL has no digest this build can use, and it is not installable because of it.**

> **Answered by the owner 2026-12-22: verify Oracle's own PGP signature. Built the same day.**
> The public key ships with the application and its fingerprint was checked against Oracle's
> documentation, never fetched beside the download. MD5 stays rejected. An index entry may carry
> a `signature`; `HttpArtifactSource` then requires both the SHA-256 and the signature, on every
> download and every cache hit. `OpenPgpSignature` reads only what Oracle produces (version 4,
> RSA, SHA-256) and refuses the rest.


Raised 2026-08-01 while adding MySQL to the shipped catalog at the owner's request.

Oracle publishes an **MD5** digest for the Windows ZIP on its download page, and no SHA-256
anywhere this application can read. Three facts then decide the outcome, and none of them is
a preference:

1. **Retrieval implements SHA-256 and refuses every other algorithm by name**
   (`repository.unsupported_algorithm`). An entry declaring `md5` fails before it verifies
   anything.
2. **MD5 is not adequate as a trust root for an executable download.** Collision resistance
   is what a digest on a downloaded binary is for.
3. **Computing a SHA-256 locally is not an option.** The digest would come from the same
   origin as the download, which Section 12.6 and C45 say verifies nothing — it would
   confirm only that the file matches itself.

So the declaration ships, MySQL appears in the catalog, and its integrity entry stays a
placeholder: **the installation refuses, and that refusal is the trust chain working.** The
reason is recorded in `Content/Integrity/index.json` beside the entry, where whoever next
tries to publish it will read it.

**Three ways out, and the choice is the owner's:** implement MD5 and accept a weaker root
for this one vendor; implement signature verification against Oracle's published key, which
is stronger than either digest and is work nothing else needs yet; or leave MySQL declarable
and uninstallable and say so on screen.

**`PATH` is written under `HKEY_CURRENT_USER` and nowhere else.** CR-13's boundary names
that hive as within scope. The machine `PATH` is not, and a `shared` tool is therefore on
the *user's* `PATH` — which is what a developer's shell reads anyway, and which requires no
privilege to set or to undo.

<a id="cr-3"></a>

## CR-3 — registered Windows services, through the elevated helper

> **Superseded 2026-12-22 by CR-49.** Services run under the user's own account.

**Answered by the owner on 2026-08-01.** The earlier proposed answer was "child processes",
and its whole argument was *"a Windows service cannot be registered without elevation, so
the service-control mechanism is child processes unless CR-3 is answered by revisiting this
decision"*. CR-13 revision 2 revisited it. **The premise is gone, so the answer is not
reused — it is retaken**, and the owner chose the mechanism the original constraint had
excluded.

**A controllable service is registered with the Windows Service Control Manager.** It may
start at boot if the user wants it to, and it keeps running after this application closes.
Registration and deregistration go through the elevated helper **and nowhere else** — two
new closed verbs beside `machine-path-add` and `machine-path-remove`.

**Three consequences, each of which has to be built rather than assumed:**

**(a) Removal must deregister the service.** Otherwise a broken service entry survives,
pointing at files that were deleted, and Windows attempts to start it at every boot. This is
the same class of defect as the abandoned `PATH` entry found on 2026-08-01 — an operation
that cleaned up its files and forgot the registration that referred to them — and it is
being written down *before* it ships this time rather than after a user reports it.

**(b) A failed registration must be undone inside the operation.** Rule 13: an installation
that extracts, registers, and fails half way through registration must not leave a service
the user did not get and cannot see.

**(c) `defineService` cannot express this yet.** The step as `17` §3.1 defines it carries an
executable, arguments, a working directory and a readiness probe. A registered service needs
a **service name**, a **display name**, a **start type**, an **account**, and a statement of
**how it is registered**. That is a gap in the declaration format, not an implementation
detail, and it is raised as **CR-34** below rather than filled in by whoever writes the code
first.

<a id="cr-4-revision-2"></a>

## CR-4 revision 2 — a registered service outlives the application, and that is not CR-4's case

Recorded beside CR-4, not over it. **This is a revision of a closed decision and not an
inference drawn from CR-3** — CR-4 was answered on its own terms and remains readable.

CR-4 answered: *stop what the application started, and only that; no prompt, bounded.* That
rule **stands unchanged for child processes** the application still owns for the length of a
session.

A registered service is not one of those. The application **installed** it; Windows owns its
lifetime, and its start type belongs to the user. Stopping it on exit because this
application happened to install it would mean a service the user set to start at boot
stopping every time they close a window — the application overruling a choice the operating
system records as the user's.

**So: on exit, child processes are stopped as CR-4 requires, and registered services are
left alone.** Whether a service runs is answered in the Service Manager, deliberately, and
not as a side effect of closing the window.

<a id="cr-33"></a>

## CR-33 — Redis has no official Windows build, and every option is a different product

Raised 2026-08-01. **Verified against the vendor rather than recalled:** the Redis
documentation states Redis is not officially supported on Windows and directs Windows users
to WSL2. There is no official native Windows binary to declare.

So any Redis entry in this catalog ships something that is not Redis-on-Windows:

1. **The Microsoft Open Tech port.** A network-facing server abandoned roughly a decade ago.
   Shipping an unmaintained server that listens on a socket is the one shape where "it still
   runs" is the least important property. *(The exact version and date of that port are from
   recollection and were not verified — anyone acting on this should check them.)*
2. **A compatible alternative such as Memurai.** It works, and **it is not Redis.** If it
   ships, the screen must name it what it is; listing it under "Redis" would be this
   application telling the user they installed something they did not.
3. **Defer until WSL or containers are supported.** An architectural direction no current
   document mentions.

**Recommended: (3), with a visible line in the catalog saying why.** A developer who looks
for Redis and finds nothing assumes the application is incomplete; one who finds a sentence
explaining that no official Windows build exists has learned something true.

<a id="cr-34"></a>

## CR-34 — how a service gets registered, and where that knowledge lives

Raised 2026-08-01 with CR-3. **Not every executable can be a Windows service.** Some register
themselves through their own switches; others have no such switch and need a wrapper that
hosts them. Two shapes:

1. **Extend `defineService`** with the registration fields plus a kind — "registers itself"
   against "needs a wrapper".
2. **Ship one generic service wrapper** that hosts any executable, and register that.

**Answered by the owner on 2026-08-01: the generic wrapper, and from the start.** The
alternative of extending the declaration was not merely weaker — it does not solve the
problem. Apache and MySQL can register themselves; nginx and `php-cgi` cannot, and no switch
will make them. So option 1 ends with *both* mechanisms in the solution and the difference
between them in a code path, which is the outcome it was chosen to avoid.

**What this means concretely.** One executable this project ships — a real Windows service
that answers the Service Control Manager's protocol, launches the declared executable as its
child, watches it, and relays a stop request to it. Every controllable service in this
catalog is registered as *that* image plus arguments. Apache is registered the same way nginx
is, and no workflow ever knows they differ.

**Four consequences to build, and one price to keep visible:**

1. **`defineService` gains the fields CR-3(c) named** — service name, display name, start
   type, account — **and no `kind`.** There is one kind. That absence is the whole benefit,
   and a conformance test should make adding one deliberate rather than easy.
2. **The service name is derived by the application, not declared.** Two declarations cannot
   then collide on one name, and an entry left behind by a failed removal is identifiable as
   ours by inspection. *(This is a design choice taken while recording the answer, not part
   of what the owner decided; it is written here so it can be argued with.)*
3. **Registration and deregistration are closed verbs on the elevated helper** (CR-3), beside
   `machine-path-add` and `machine-path-remove` — and the helper still never downloads and
   never executes what it was handed.
4. **The host is watched, not trusted to be alive.** Crash detection is the Service Manager's
   and is reported, because a service that died silently while the screen says "running" is
   worse than one that never started.

**The price, stated plainly and not softened:** this is a binary produced by this project
rather than retrieved from a vendor, so it has no published digest and never will. It is not
an artifact — it is never retrieved, never cached, and has no integrity entry; it ships in
the application's own directory and its provenance *is* the application's provenance. That
makes it CR-8's problem (signing the deliverable), not §12.6's, and CR-8 is already open.

The rejected option, retained: **the generic wrapper** keeps one shape for every tool. Option 1 makes the
declaration carry *how this particular tool prefers to be installed*, and the first time a
workflow branches on that kind, "this one registers itself and that one does not" has
entered the Core — Rule 3 erosion by exactly the route the conformance scan exists to catch.

**Its price, stated plainly:** a binary this project ships and must therefore account for in
the trust chain, unlike everything else in the catalog which comes from a vendor with a
published digest. That cost is real and is the reason this is a request rather than a
decision already taken.

<a id="cr-16"></a>

## CR-16 — answered: a service starts because the user asked it to, and the wiring is a rendered configuration file

**Answered by the owner on 2026-08-01**, in the same sentence that answered CR-35: *the user
is the one who starts the Apache or Nginx service.*

CR-16 asked two questions. They are answered separately because they are answered
differently.

**(a) Does starting a Project's components include writing web-server configuration? Yes —
and it is not a special case.** The binding between a web server and PHP *is* a configuration
file (CR-35). It is produced by `renderTemplate`, the step that already exists, from values
Package Configuration already holds. Nothing new is invented for it, and no workflow learns
what a web server is.

**(b) Does it include modifying system-level host name resolution? Version 1 does not touch
the `hosts` file.** This half was not put to the owner and does not need to be: the answer
that requires no permission is the one where the application does not write to a machine-wide
file outside its own boundary. CR-13's boundary does not name that file, so it is outside it.
Project host names are a feature someone may ask for later; until then a Project is reached
at `http://localhost:{port}`, which is true, testable, and undoes itself when the service
stops.

**And the trigger is explicit, always.** No component starts because a Project was opened,
selected or registered. There is a control, the user uses it, and the Service Manager records
who asked — which is the same fact CR-4 needs at shutdown, established once at the start
rather than reconstructed at the end.

**What this unblocks and what it does not.** The Service Manager's control surface and the
configuration binding are now decided. **CR-34 remains open**, and it is the only decision
left between this and a registered service that starts.

<a id="cr-35"></a>

## CR-35 — how PHP is bound to a web server: a configuration file, the way XAMPP does it

**Raised and answered together on 2026-08-01.** Task #17 recorded this as an unraised
coupling — Apache needs a module or FastCGI, nginx needs `php-cgi` running separately plus
`fastcgi_pass` — and refused to invent it inside a declaration. The owner answered: *there
must be a configuration file that binds the services to one another, as XAMPP does.*

**So the coupling is data, not code.** It lives where every other tool-specific fact in this
solution lives: in a template beside the declaration (L2), rendered by `renderTemplate` into
the web server's own configuration. `php.ini`, `my.ini` and `composer.bat` are already
produced this way; an `httpd.conf` fragment naming a PHP handler is the same mechanism
pointed at a different file, and Rule 3 is untouched because no tool's name enters the Core
to make it work.

**Three things this settles, and one it does not:**

1. **A binding is a rendered file, never a code path.** The moment a workflow branches on
   "Apache wants a module and nginx wants FastCGI", the conformance scan has something to
   find — and it will find it.
2. **The values come from Package Configuration**, which is where a port and a document root
   already live. The template consumes `{port}` and the document root as placeholders, over
   the same supplied-value channel CR-29(b) built.
3. **The web server is what the binding is written into; PHP is what it points at.** So the
   binding belongs to the web server's declaration and is rendered when *it* is configured.
   Two packages are involved and exactly one owns the file, which is what keeps this from
   becoming a dependency the declaration format cannot express.

**Not settled here: whether one package's template may name another package's installed
path.** A `fastcgi_pass` line has to point at where PHP actually is, and that is a fact about
an installation, not a constant. It is a supplied value like any other — the Package
Configuration screen must be able to offer it — and it is called out so that whoever builds
task #17 supplies it, rather than hard-coding a path and discovering the problem on a machine
that placed PHP somewhere else.

**Half of that was settled by task #17 on 2026-08-01, and half was not.** Both halves are
recorded here because the difference between them is what a user meets on screen.

**Settled — it is supplied, and nothing is hard-coded.** `17` §3.5 rule 3's substitution set
gained `{documentRoot}` and `{runtimeAddress}`, which is a code change reviewed as an
architecture change on the same terms as the seventh step kind: the validator's list, a
conformance test that pins the six names, and `17` itself all had to be edited by hand. Both
names describe *roles* rather than products, because the layer that holds them is scanned for
tool names. A web server whose address nobody answered is refused **before approval** through
CR-29(b)'s channel, rather than rendering a literal that is correct on one machine.

**Not settled — it is supplied, but it is not *offered*.** This sentence asked for the
Configuration screen to be *able to offer* the value, and it cannot: nothing in this solution
can resolve another Package's installed location and propose it. The screen shows a field with
whatever the declaration suggests and the developer types the rest. That is honest and it is
not what was asked for, so the request stands as **CR-39**.

**And a consequence nobody had written down.** The binding points at a gateway process that
must be *running*, and no declaration in this catalog starts one: `17` §3.5 rule 1 confines
`defineService` to the declaring Package's own root, so a web server cannot define a service
for a runtime it does not contain, and the runtime's own declaration defines no service. Static
files are served; a dynamic request fails until a developer starts the listener themselves.
That is **CR-40**, and it is the first thing a user of either web server will actually hit.

<a id="cr-36"></a>

## CR-36 — a privileged service running an image out of a directory the user can write

**ANSWERED by the owner 2026-08-02 — the third way out: the elevated helper tightens the access
control on the installed root at registration.** It changes neither CR-5 nor CR-13 and is
confined to the verb that already runs elevated. **One interaction has to be built, not
assumed:** the tightening removes the interactive user's write on the install root, and an
unelevated removal of that Package then cannot delete its own files — so **deregistration must
restore the access control before the file deletion runs**, and it can, because deregistration
is already elevated and already precedes deletion in the removal workflow. Register tightens,
deregister loosens; the removal path is verified end to end rather than trusted to still work.

**An interaction the first build surfaced and did not hide, now part of the answer.** Removal
loosens through its deregister; **repair does not deregister**, so it re-runs `extractArchive`
and `renderTemplate` as unelevated writes into a root the previous registration tightened, and a
repair of a service-bearing Package (PHP) therefore fails. The deeper truth under it is worth
recording: **an ACL cannot tell a legitimate repair-write from the malicious swap it guards
against — they are the same write** — so the answer is not a cleverer ACL but a consented window.
**Repair of a service-bearing Package loosens the root through the elevated helper as its first
step and its terminal `defineService` re-tightens**, mirroring removal; the window is brief,
user-initiated and behind an elevation prompt, which is the same window an install already opens.
Update writes into a *new* versioned root that carries no registration yet, so its file steps
precede any tightening — verified rather than assumed, not reasoned away. This completion is
built and the repair of PHP is proven to work with the hardening in place.

**Raised 2026-08-01 while building the Service Manager (T-308). The request as first written
follows.**

CR-3 registers a controllable service; CR-34 registers it as one generic host image plus
arguments; CR-5 places a Package's data directory under the user's own profile. Put the three
together against a real machine and a fact falls out that no approved document states:

**The service image, the tool it launches and the data directory are all under
`%LOCALAPPDATA%`, which the logged-on user can write. The service runs as `LocalSystem`.**
A user who replaces the declared executable with something else has arranged for that
something else to run with full machine privilege — at the next start, or at the next boot if
the start type is `automatic`. That is a local elevation of privilege, and it does not require
the start rights the registration grants: an `automatic` service registered out of a writable
path is enough on its own.

**Three facts make the obvious mitigations not work, and each is a decision already taken:**

1. **`LocalService` and `NetworkService` cannot read the data directory.** It is under the
   user's profile (CR-5), so a database server registered under either installs cleanly and
   fails to start. Lowering the account is not free; it breaks the shipped catalog.
2. **A named user account needs a password**, which this application does not ask for, hold
   or pass (`11`, Security). It is not an available fourth option.
3. **The install root is user-scope because CR-13 put it there.** Writing under
   `C:\Program Files` needs elevation for every operation, not only for registration, which is
   the shape CR-13 argued against most specifically.

**What is shipped meanwhile, stated plainly rather than softened:** `localSystem` is the
default, because it is the only value under which the catalog's one declared service works at
all. The registration additionally grants the installing account start, stop and query rights
on the service — without them CR-16's "the user starts a service" would be a button that
always fails — and that grant is *not* what creates the exposure above; it is created by a
privileged image sitting in a writable directory, and it exists with or without the grant.

**Four ways out, and the choice is the owner's.** Install controllable Packages under a root
only administrators can write, and pay for it in elevation at every operation · run the
service under a low-privilege account and relocate the data directory somewhere that account
can reach, which reopens CR-5 · have the elevated helper tighten the access control on the
installed root at registration time, so the entry stays where it is and stops being writable ·
accept it, and say so on screen where a developer will read it.

**Recommended: the third**, because it is the only one that changes neither CR-5 nor CR-13 and
is confined to the verb that already runs elevated. **Not blocking** — nothing above is a
regression, and every part of it is true of the design as approved rather than of this
implementation of it — but it should be answered before anything ships to someone who did not
write it.

<a id="cr-37"></a>

## CR-37 — a killed host orphans its child, and the screen would be right about the wrong thing

**ANSWERED by the owner 2026-08-02 — the Job Object.** The service host creates a Job Object with
`JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE` and assigns its child to it, so a host that is *killed*
rather than stopped takes its child down with it instead of orphaning a process that keeps the
port. The orphan becomes impossible rather than merely reported, which is the outcome the other
two options could not reach. The two smaller diagnosability gaps are fixed alongside because
they are cheap and true regardless: a readiness failure caused by a port already in use is
reported as *that* rather than as a slow start. It is interop in a privileged image, so it is
added deliberately, behind this recorded decision, not slipped in.

**Raised 2026-08-01 while wiring the service host. The request as first written follows.**

The host has no Job Object with `KILL_ON_JOB_CLOSE`. So if the **host** is terminated rather
than stopped — Task Manager, a crash, an administrator — the child survives, orphaned, still
holding its port. The Service Manager then reports the service `Stopped` and, correctly,
`TerminatedUnexpectedly`. **Both statements are true and together they mislead:** they say
nothing about the process still bound to the port, and the *next* start succeeds at the
Service Control Manager level while the child fails to bind, which is a failure with no
visible cause.

Two smaller gaps make it undiagnosable rather than merely awkward, and they are worth fixing
whichever way this is answered: readiness failing because a port is already in use is
currently indistinguishable from a slow start, and nothing relates "this port is held" to "no
service of ours is running".

**Three ways out.** A Job Object, roughly sixty lines of interop, which makes the orphan
impossible instead of reportable. Detect and report the orphan, which leaves the user to end
it. Or accept it and say so on screen. **Recommended: the Job Object**, because the other two
ask a developer to reason about a process they did not start — but it is interop in a
privileged image, which is exactly the kind of addition that should be decided rather than
slipped in.

<a id="cr-38"></a>

## CR-38 — a suggested default that no document states

Raised 2026-08-01 while building the placeholder work, and recorded because it was **decided
by an implementation and should not have been**.

The declaration format gained an optional `defaults` map, which is a correction rather than a
new capability: `17` §4.2 already says in prose that MariaDB's default port is 3307 and not
3306, and the format could not express what the document already stated. That part stands.

**What does not stand on its own is `mysql` being given `3308`.** No document names that
value. It was chosen because two declarations may not suggest the same port and 3307 was
taken — sound reasoning, and still an invention. It is one line of JSON either way.

**Three more were invented on 2026-08-01 by task #17, and they are listed here rather than
left for someone to find.** The two web servers suggest **8080** and **8081**, and both
suggest **127.0.0.1:9000** as the address of the gateway they hand dynamic requests to. The
first is the ordinary unprivileged HTTP port and the third is the universal default for that
protocol, so neither is arbitrary — but no document in this project states any of them, which
is the whole of what this request is about. `8081` in particular exists only because two
declarations may not suggest the same port and 8080 was taken, which is `3308`'s reasoning
exactly one round later.

<a id="cr-47"></a>

## CR-47 — the service host never starts on a real machine: `AllocConsole` hangs in Session 0

**Renumbered from CR-43 to CR-47 on 2026-08-13, and this one moved rather than the other.**
Two different requests were raised under the number 43 four days apart: this one on
2026-08-02, in a concurrent line of work, and *"which module resolves a Project's supplied
Packages into startable services"* on 2026-08-06. `16` recorded the collision the day it
surfaced and left it explicitly as *"a loose end for whoever reconciles the two"*. This is
the one that moves, for three reasons that all point the same way — the register table below
held the 2026-08-06 request and never held this one; `15`, `ProjectStatus` and §6.10 all cite
the 2026-08-06 request **by number**; and that request has just been answered by the owner, so
moving it would invalidate a decision at the moment it was made. A number is an identifier,
not a claim about when something was found.

**Found 2026-08-02, by the first real service registration and start ever attempted on an
actual machine**, not by review. A throwaway service (`ping.exe` as the child) was registered
through the elevated helper — registration succeeded, exit code 0, the entry appeared in
`services.msc` exactly as declared. **Starting it failed on every attempt**, with the Service
Control Manager's own event log stating the fact plainly: *"A timeout was reached (30000
milliseconds) while waiting for the … service to connect"* (event 7009), preceded by no crash
event (no 7031/7034 "terminated unexpectedly") and followed by nothing at all in the
Application log, though the host is built to write there. The process was confirmed alive for
the full window and gone afterward — killed by the SCM once it gave up, not exited on its own.

**This is exactly the gap the CR-37 build round named as unproven and did not close**: *"Unproven
until it is registered on a real machine: `AllocConsole` in session 0, since every by-hand run
already had a console."* It was not proven wrong until today, and today it was.

**The mechanism.** `AllocConsole()` runs inside the hosted service's `StartAsync` so the CTRL_BREAK
stop-relay (`ConsoleSignal`) has a console to attach to. .NET's generic host does not report
`SERVICE_RUNNING` to the SCM until every hosted service's `StartAsync` returns. Session 0 — where
every Windows service runs — has no interactive window station by design, and `AllocConsole`
called from a process with no attached interactive desktop can block indefinitely rather than
fail cleanly. So the host never reaches "running", the SCM waits the full timeout, and kills it.
**No registered service can start at all, on any machine, for any tool** — this is not specific
to the throwaway probe; it is the host itself, and it blocks every consequence of CR-3, CR-34,
CR-36, CR-37, CR-40 and CR-42 that depends on a service actually running.

**Not yet decided: the fix's shape**, and it should not be picked inside a bug-fix pass without
being stated. Two directions, both compatible with CR-34's "no per-tool variation":
1. **Move console allocation off the startup-blocking path** — attempt it after
   `SetServiceStatus(RUNNING)` is already reported, and degrade the stop relay to
   process-termination (through the CR-37 Job Object, already present) if no console can be
   obtained, rather than letting the attempt block startup itself.
2. **Replace the stop relay's dependence on a real console entirely** — `GenerateConsoleCtrlEvent`
   fundamentally needs a console, but the graceful-stop intent could instead be carried by a
   named, per-instance signal the child can be taught to watch for, at the cost of the relay no
   longer being tool-agnostic by construction.

**Recommended: (1).** It keeps the existing tool-agnostic stop mechanism for every process that
*can* receive a console signal once one is available, degrades safely for the case that cannot,
and — critically — never again lets a startup-path console call be the reason a service fails to
report running. This is now the blocking defect for every "unproven" item every prior round
listed: no page has been served, because nothing has started.

**Answered as (1), and built — confirmed by reading the code on 2026-08-13, not by recalling
it.** `ChildProcessSupervisor.ConsoleAllocationTimeout` is three seconds; the allocation is
attempted on a pooled thread and abandoned when the bound is reached, after which the child
starts without a console and the stop relay degrades to the CR-37 Job Object's hard kill. The
supervisor's own remarks state the mechanism and the accepted cost — the abandoned thread stays
occupied for the life of the process, because `AllocConsole` offers nothing to cancel it with.
Counted answered on the same basis CR-33 and CR-41 are: a decision is recorded, and here it is
also built and its identifier now matches the register. If the owner prefers (2), the change is
to this file first and `ConsoleSignal` second — the recommendation was taken, not ratified.

<a id="cr-49"></a>

## CR-49 — services run under the user's own account

**Raised and answered by the owner 2026-12-22.** Supersedes **CR-3** (registered Windows
services) for everything this build starts, and leaves **CR-36** with nothing to protect.

**Why it was reopened.** The first page ever served through a registered service reported its
own identity: `nt authority\system`. Every line of a developer's PHP ran with full control of
the machine. CR-36 had closed the neighbouring hole, a swapped binary, and not this one.

**The answer.** A service is a normal program of the signed-in user, supervised by the same
`DevServer.ServiceHost` image (CR-34 stands: one host, no per-tool variation).

- **Registration is a file** under `{DataDirectory}\services`. No elevation, no prompt.
- **Running is a named event the host holds** for as long as the tool is up. Windows removes it
  when the host dies, however it dies, so the answer cannot go stale the way a process id can.
  Setting the event is how a stop is asked for, and any later run of the application can do it.
- **Closing the application leaves services running**, as CR-4 revision 2 already said.
  **Signing out of Windows ends them.** Nothing starts at boot.
- **The installed root is no longer locked** against its own user, so `php.ini` can be edited.

**What it costs.** Sites do not survive a sign-out, and an `automatic` start type has nobody to
honour it, so it is stored as `manual`. No shipped declaration asks for it. A declaration's
`account` applies only to a registered Windows service and is ignored here.

**What is kept and not offered.** `ElevatedServiceRegistry` and the helper's two service verbs
still build and are still tested. Offering a Windows service as a choice needs a restricted
account first; it must never come back as `LocalSystem`.

**Nothing to migrate.** Until 2026-12-22 the application looked for the service host in the
wrong folder and refused every registration, so no installation can own a Windows service.

<a id="cr-50"></a>

## CR-50 — local addresses: `.localhost` first, `.test` second

**Answered by the owner 2026-12-22.** A Project is served at `{name}.localhost`. Browsers send
that name to this machine by themselves, so it needs no administrator rights and no change to
Windows. Programs other than browsers may not resolve it; that has to be measured when it is
built, not assumed.

`.test` comes second, as a choice, because it means editing the Windows hosts file through the
elevated helper. This reopens the name-resolution half of CR-16 for that step only.

<a id="cr-51"></a>

## CR-51 — Local Sites and Local HTTPS join Version 1

**Answered by the owner 2026-12-22**, giving effect to decision 1 of `21`. Amends `01` and
`09` to 1.1 and narrows R6 in `13`. The remaining order of work is `22`.

<a id="cr-52"></a>

## CR-52 — DevServer updates itself from GitHub releases

**Answered by the owner 2026-12-23.** Reopens the part of CR-8 that deferred self-update. A button
appears in the navigation rail when a newer release is published; one click and one confirmation
download it, close DevServer, replace it and open it again.

**Trust does not come from GitHub.** CR-8 held self-update back because an updater runs code under
the publisher's signature and there was none. There is one now, separate from a Windows
certificate: an ECDSA key the publisher holds. The public half ships in
`Content/Update/publisher.pem`, and an installer without a matching signature is deleted, never
run. GitHub's own digest is not used, because it has the same origin as the file (C45). The signed
text names the version, so an old installer cannot be offered again as a new one.

**Consequences.** The private key must never enter the repository and must be backed up: installed
copies trust only it, so losing it means every user installs the next version by hand. A copy that
was not installed by the installer, or a release without a signature, gets the button too, and it
opens the release page instead. Windows still says "unknown publisher"; CR-8's certificate
question stays open.

<a id="cr-53"></a>

## CR-53 — one site per Project

Built 2026-12-23. It carries out CR-50 and CR-51 and asks the owner nothing new.

**Who gets a site.** Every Project whose Environment supplies a web server. The host is the
Project's name, then its folder's, then `site-` and part of its identity, because a name in Arabic
leaves nothing a host name may contain. The first registered keeps a shared name.

**The declaration says how; no code names a server.** `sites` in a declaration gives a template, the
file to write and the settings that read it (`17`). All sites go into one file, so nothing has to
search for or clean up old ones.

**Written before every start, from every screen.** The Service Manager asks `IProjectSites`, a
capability and not an edge (§6.11 is unchanged). A running web server is restarted only when its
sites changed. Nothing is stored, so a site cannot disagree with its Project.

**The PHP version is the Environment's.** Two Projects behind one nginx run on two versions. If that
version is missing the Project is reported and not served; it is never handed to another version.

**What is published.** The Project's folder, or its `public` folder when only that has a first page.
The Project setting `publicFolder` overrides both and must stay inside the Project.

**Two consequences.** A start is refused when another program holds the port, because the readiness
check would take that program for this service. A second version of a Package is installed on the
next free port. A web server installed before this needs one repair, and the start says so.

**Measured, as CR-50 asked:** Edge, `curl.exe`, .NET and Windows' own lookup all find
`name.localhost` on Windows 11. Stopping one Project leaves the services another one needs (CR-48).

<a id="cr-54"></a>

## CR-54 — new versions come from each Package's own provider

Built 2026-12-23, on the owner's instruction: *every version must be updatable from its provider,
not fixed.* Until now a security release of Node reached a user only through a release of this
application.

**The declaration says where; no code names a provider.** `updates` in a declaration gives the
documents that list versions, a pattern that reads them, and where the digest is (`17` §3.7). The
newest version of each release line is added to the shipped ones, from the oldest shipped line up.

**What verifies them, and what changed.** §12.6 records a digest when the application is built. A
version found this way is verified against the digest its provider publishes at the moment of the
check, over HTTPS. That catches a damaged file, a broken mirror and a tampered download. **It does not
catch a provider whose own site has been taken over**, which the shipped index could. MySQL is the
exception: CR-31 stands, its signature is required and the key is the shipped one. A shipped version
always keeps its shipped digest.

**What a provider's text may decide.** A version number and parts of a file name, letters and digits
only. Never the server: every download address is composed from the declaration, and a stored version
that names another server is dropped.

**When.** Opening Packages asks again after six hours; the button asks at once. What was found is kept
in `provider-releases.json`, so it is offered offline. A version that cannot be verified yet gives
way to the one before it. An installed version stays listed, because a repair downloads it again.

<a id="cr-26"></a>

## CR-26 — answered: the kinds of Project are shipped data

**Answered by the owner 2026-12-23**, who asked for Laravel and WordPress to be recognised. The
catalogue is the four kinds `04` names plus WordPress, in `Content/ProjectTypes.json`:

| Order | Kind | Marks |
|---|---|---|
| 1 | Laravel | `artisan`, and `composer.json` requires `laravel/framework` |
| 2 | WordPress | `wp-load.php` and `wp-includes/version.php` |
| 3 | PHP | `index.php`, `public/index.php` or `composer.json` |
| 4 | Node.js | `package.json` |
| 5 | Static website | `index.html` or `public/index.html` |

**Which wins when several fit:** the first, from the most specific to the least. The ordinary case,
`composer.json` beside `package.json`, is a PHP application with a front end.

**The wrong answer the question feared** is answered by showing it. The kind and the folder's name
appear in the form before anything is registered, nothing the user typed is replaced, and any other
kind can be typed. A folder that fits nothing still asks.

<a id="cr-55"></a>

## CR-55 — ports 80 and 443, and local HTTPS

Built 2026-12-23, carrying out CR-51.

**Ports.** Both web servers now suggest 80, so an address needs no number. The belief that a
standard user cannot bind below 1024 was wrong: Windows has no privileged ports. Installing moves a
port that any installed Package has, or that another program holds, to a free one. A start that is
refused names the program and its process.

**HTTPS is a switch, off until the user turns it on.** It creates a certificate authority for this
user, and Windows itself asks whether to trust it. No second question is asked. Every site then
answers at both addresses.

**An authority is a real risk, so it is limited three ways:**

1. Its certificate carries name constraints: `localhost` and `test`, everything below them, and no
   IP address. Windows refuses anything else it signs, which a test proves with `example.com`.
2. Its key is held by Windows and cannot be exported.
3. Turning it off, and uninstalling, remove the trust and destroy the key. A silent uninstallation
   cannot answer Windows' question, so it destroys only the key: nothing can be signed any more.

**The HTTPS port is derived**, 363 above the plain one: 80 gives 443 and 8080 gives 8443. A second
setting could disagree with the first. When another program holds it, the sites are served without
HTTPS and the start says so.

**Certificates** list every site by name, because browsers refuse `*.localhost`. They last a year
and are renewed at a start in the last 60 days.

**Open:** PHP does not trust the authority, so a site that calls another over HTTPS is refused.

<a id="cr-57"></a>

## CR-57 — a Project is given its Environment

**Answered by the owner 2026-12-23**, who asked for it. Registering a Project used to leave the user
to create an Environment, fill it and assign it.

**What a kind needs is data**, beside its marks in `Content/ProjectTypes.json` (CR-26). `needs` lists
what the Project cannot run without, `uses` what it is given as well when installed. Each entry
names alternatives, the preferred first: WordPress prefers Apache, because its plugins write
`.htaccess`, and it needs a database.

**One is reused before one is made.** An Environment fits when it covers every need. Where a need has
alternatives, any the user chose is accepted. Where it has one, the version must be the default or
the newest, so that a new Project does not start on an old PHP. Of several, the closest and then the
smallest is taken, because everything in it is started with the Project.

**It never decides over the user.** An assigned Environment is kept, nothing is installed, and a kind
typed by hand is left alone. When something is missing nothing is created: the screen names it, and
pressing Start later sets the Project up.

<a id="cr-58"></a>

## CR-58 — a terminal with the Project's own tools

Built 2026-12-23, on the owner's instruction (`22`, 1.10).

**Only that window changes.** The terminal starts in the Project's folder with the tools' folders in
front of the user's search path. The user's own `PATH` is not touched, so two terminals can use two
PHP versions at once. Composer follows, because it runs on whichever PHP is found first.

**Which tools.** Those of the Project's Environment in the versions it names, then every other
installed tool in its default version, then the Environment's database. A version that is gone is
left out, never replaced: the terminal would disagree with the site. Web servers are left out,
because nobody types them and Apache's folder has copies of common tools.

**Where a tool is** comes from the program its declaration already asks for the version.

**The command prompt, not PowerShell.** Windows blocks PowerShell scripts by default, and there `npm`
is one. Weakening that setting for the user is not this application's to do. It is opened through
`start`, which always gives a new window: started directly, it wrote into the window DevServer had
been started from.

<a id="cr-60"></a>

## CR-60 — the PHP version is chosen on the Project

Built 2026-12-23. It completes `22`, 1.3.

**The Environment still holds the version**, so there is one answer to what a Project runs on.
Environments are shared, so choosing another version never edits one: the Project moves to an
Environment that differs only in that version, reused when it exists and created when it does not.
The other Projects stay where they are.

**Only installed versions are listed**, and the choice takes effect at the next start, which restarts
the web server because the site changed (CR-53). The list belongs to whatever runtime the
Environment supplies; no code names PHP.

<a id="cr-56"></a>

## CR-56 — PostgreSQL, phpMyAdmin and Adminer

Built 2026-12-23, on the owner's instruction.

**A page is a Package that has no service.** phpMyAdmin and Adminer are files a web server publishes.
A declaration says so with `tool` (`17` §3.8), and they join the projects' sites at
`phpmyadmin.localhost` and `adminer.localhost`, HTTPS included. Those two names are reserved: a Project
called Adminer gets another one.

**They always know the databases.** The list they read is rewritten before every service starts, so a
database that was added, or moved to another port, is there. Services has an Open button on each
database; it starts what is needed and opens the page on that database.

**Also at the web server's own address**, as `localhost/phpmyadmin`, where people look for it. The web
server is told where the page is; nothing is copied or linked into the user's root folder, because that
folder is theirs and may be a repository. A web server installed before this existed has to be repaired
once; until then Open uses the page's own name. With HTTPS on, Open always uses it.

**Signing in without a password, and why.** The databases are created with a first user who has none
(as before) and listen on this computer only, so any program the user runs can already reach them. The
pages sign in as that user while it has no password. Once one is set, they ask for it.

**Each major version of PostgreSQL keeps its own files**, in `data/postgresql/18` and so on, because
none can read another's. For the same reason an update never crosses to the next major version: both
are installed side by side, and moving the data is the user's own export and import.

**The vendor's archive holds pgAdmin**, 850 MB beside a 170 MB server. It is not extracted.

<a id="cr-59"></a>

## CR-59 — The details of a Package, and settings that take effect

Built 2026-12-23, on the owner's instruction.

**Saving a setting used to change nothing.** The screen wrote this application's own copy, and the
server went on with its old port until somebody pressed Repair. Saving now runs the declared repair
without the steps that carry the program (`SettingsOnly`): the settings files are written, the service
is registered again, and it is restarted if it was running. It is still asked for, and protected by a
restore point. Nothing is downloaded, so it also works for a version nobody offers any more.

**One place for each fact.** The two editors of the same values became one. A key that no declaration
names had no effect, so a new one can no longer be added. What needs more than the declared settings
is in the settings file, which is offered only when it has a part DevServer never overwrites (its
own line marks it). That part of MySQL's and MariaDB's file now starts in the server's own section.

**What is known about a value is checked beside it**: a port's range, a folder that exists, the form of
an address. A port somebody else has is a warning, because two web servers may share one and take
turns. A runtime is chosen from what is installed, on the port it really has. A folder that is gone
never stops a removal.

**The order is that of use**: what it is and its main action, what is happening, addresses and folders,
settings, versions, then the terminal, repair and removal.

<a id="cr-48"></a>

## CR-48 — stopping a Project leaves what another one needs

**Answered by the owner 2026-12-23**: a Project's Stop leaves running the services another running
Project needs. The last one stops everything.

**A Project is running when the user started it, its services run and its site is served.** The first
part is new. Every Project of an Environment used to read as running once one of them was started, and
counting those would have left services up for Projects nobody had asked for. What was asked for is
stored (`IStartedProjects`, schema step 8), because services outlive the application. It is not a
status: the machine is still asked each time. When a Project is started, those that have gone down
since are forgotten, so yesterday's Projects do not come back after Windows restarts.

**What is needed is counted by Package and version.** Two Projects on two PHP versions share nginx and
not PHP.

**The Stop says what it left and for whom** (`project.services_kept`). A Stop that quietly left
services running would look as if it had failed.

**Three limits.** The stopped Project's address answers for as long as the shared web server runs:
taking its site away would restart that server under the Project still in use. A Restart still restarts
every service of the Project, shared ones too. Stop on the Services and Environments pages is about
those services and stops them for everybody; an Environment's row says which Projects use it.

<a id="cr-61"></a>

## CR-61 — a service is controlled on its own row

**Answered by the owner 2026-12-23**, who asked for a better Services page and for starting and
stopping each service from Home.

**The buttons are on the row**, on both pages. On the Services page they stood at the top and acted
on whichever row was chosen further down, by which time they had scrolled away. A row offers what
can be done next: Start when stopped, Restart and Stop when running. This does not change CR-16:
nothing starts except by a press.

**Both pages draw one row type** (`ServiceRowItem`, `Resources/Services.xaml`), so they cannot
describe a service differently. Details open inside the row, and none is open at first.

**A failed start says why, on its row, and keeps saying it.** The states are read again after every
press, and that reading knows only that the service is stopped, so the reason used to disappear.

**The Projects page follows the same rules**, asked for the same day. A row offers Start, or Open
site and Stop. What it runs on, its configuration and its removal open inside it, and a message is
said on the Project it is about. The form that adds a Project is closed until it is asked for, or
until there is no Project. Register and Import were two buttons for one operation (they differ only
in the recorded origin), so the page has one, "Add project". The Core keeps both.

**So does the Environments page**, also asked for that day. Its row says how much of it is running,
and offers Stop as soon as a part is. A Package without a service, such as Composer, is not counted:
an Environment with one could never read as running. The form chooses the newest version by itself and
needs at least one Package.

**A page owns the mouse wheel** (`PanelScrolling`, set by the `PageScroll` style). A list on a page
used to take the wheel and the page stood still. A short list with its own scroll bar keeps it
until its end.

**A Project is Running only when its site is served.** Services another Project had started made it
look running while its address answered with somebody else's page.

<a id="cr-65"></a>

## CR-65 — A new Laravel or WordPress project in one step

Built 2026-12-23, on the owner's instruction (`22`, 2.2).

**How a kind is made is content.** `ProjectTypes.json` says what fills the folder, which settings file the
kind has and what runs afterwards. The Core knows folders, databases and settings, and no framework.

**The user's words never reach a command.** The name becomes a folder, a database name and a value in a
settings file, each with its own rules. Every program is started with the fixed text of the recipe.

**The Environment comes first**, so the versions that fill the folder are the ones that will run it. The
Project gets a database of its own on the server its Environment supplies, under a name no other uses.

**Nothing half made stays.** When a step fails or the user stops it, the database, the row and the folder
go. A folder that already had something in it is refused, and only a folder made here is ever deleted.

**Laravel is fetched without its optimised class list.** Building it reads every file at once, and Windows'
virus scanner reads each one first: it took four minutes of five. Its setting is put back as it was.

**WordPress is compared with the SHA-1 that wordpress.org publishes**, over HTTPS. It publishes no
stronger sum and no signature. This finds a damaged download; it does not prove who made it. It is the
user's website and not a program DevServer runs. *Decided for the owner while away; to be confirmed.*

**The last step of WordPress is the user's**: its page asks for the title and the first account.

**Databases are worked with through the programs they came with** (`databases`, `17` §3.12). They connect
as the account of a fresh installation, which has no password, or as the user said ([CR-109](#cr-109)). A server that refuses
says so. A name reaches the programs only in letters none of them can misread.

<a id="cr-66"></a>

## CR-66 — Databases are backed up on a schedule and restored

Built 2026-12-23, on the owner's instruction (`22`, 2.4).

**Every day by default, and the last seven are kept.** A backup nobody turned on is the one that is
missing. The user can choose weekly or off, another number and another folder. *Chosen for the owner while
away; to be confirmed.*

**It happens while the application is open and the server runs.** A task in Windows would need another
program that runs without the user seeing it. A server that is stopped has not changed since its last
backup, and one that is due is made within minutes of starting.

**A restore cannot lose what is there.** The backup is read to its end first, so a damaged one changes
nothing. Then the present database is backed up, replaced, and put back if the server refuses the text.
From the moment it is replaced it is finished, whatever is pressed.

**Only automatic backups are deleted by themselves.** One the user asked for stays until the user deletes
it. The five last ones made before a restore are kept.

**The path of a backup says everything about it**: server, version, database, time and reason. There is no
list to lose, and a folder copied to another computer is complete. A backup of a version that is gone is
shown under the version that replaced it.

**A server whose account was given a password is not backed up** until that password is given here too ([CR-109](#cr-109)). Its page says so.

<a id="cr-67"></a>

## CR-67 — Sites and databases are brought over from XAMPP and Laragon

Built 2026-12-23, on the owner's instruction (`22`, 2.1).

**The other tool is only read.** Its sites are copied, and used from the copy. Its databases are read by
its own server, on a copy of its data: opened in place, even to read, they would be changed. While its
server runs the import is refused, because files copied in the middle of a write do not belong together.

**The copy asks for no password and listens on no network**, only on a pipe with a random name. The user's
old password may be lost, and the files are the user's anyway. The copy is deleted at the end, and at the
next import if the application was ended in the middle.

**A site is told where its database is now** when it is of a kind whose settings are known: Laravel and
WordPress. Its name, its keys and its mail are the user's and stay. WordPress gets its new address in its
settings file; links that somebody typed into an article still name the old one, and that is not said to
be done.

**One that fails does not stop the others**, and is named with its reason. A name that is taken gets a
number, so nothing the user already has here is replaced. Half a database is removed.

**Which tools, and where they keep things, is content** (`ProjectTypes.json`, `tools`).

**Nobody connects before the server says it is ready.** MariaDB 10.4, which XAMPP brings, ends when it is
spoken to while it starts.

<a id="cr-68"></a>

## CR-68 — What would fix a failure is a button beside it

Built 2026-12-23, on the owner's instruction (`22`, 3.1).

**One problem, one button, in its own words.** "Use port 3309 instead", "Start PHP 8.5.9", "Repair MySQL
8.4.13". A button that says "Fix" does not say what will happen, and a choice of three is the user's
problem again. Where this application can do nothing that would help, there is no button.

**It is where the failure is**: on Services, Home, Projects, Databases, Environments and Diagnostics, and in
the forms that make and import Projects. After it is done, what failed is tried again.

| The problem | What is offered |
|---|---|
| The port is taken | The next one that nothing uses or is set to use |
| It is taken by another version that works on the same data | Stopping that one: a second port would not let both run |
| It runs, and what it needs does not | Starting that, and of several the one it talks to |
| It does not start, or a file is gone | A repair |
| A Project's Environment names what is not installed any more | One made of what is |
| Something has to be installed | Installing it, and before it what it needs |

**A port that changes is told to everyone who used it**: the web servers that hand work to PHP, which are
restarted when they run, and the settings files of the Projects that name the database at its old port on
this computer.

**Installing by this button uses the suggested settings** (`IPackageInstaller`): the newest version, free
ports, PHP's real address, and the folder `www` for a web server. Every Package is still approved by the
user. Who wants other settings installs from Packages.

<a id="cr-69"></a>

## CR-69 — One file describes what a Project runs on

Built 2026-12-23, on the owner's instruction (`22`, 3.2).

**`devserver.json` is in the Project's folder and kept with its code.** It says the kind, the Packages with
their versions, the PHP extensions that are on, the name of the database and the folder that is served. It
is written on request, and it is meant to be read and changed by people.

**Another computer is set up from it with one press**: what is missing is installed, the extensions are
switched on, the database and the settings file are made, and the kind's own preparation runs (`restore`
in `ProjectTypes.json`; for Laravel the libraries, a key and the tables). Pressed again it changes nothing
that is right: a database that is there is not touched, and a key that is there is kept.

**The exact version is used where it can be had.** Where it cannot, the newest of the same line (8.5.x) is,
and the user is told which. An update within the line does not make the file out of date.

**It holds no secret and no preference**: no password, no path of this computer, and not whether a debugger
is on. An extension is only ever switched on, because another Project may need it.

**The file comes from a repository, so nothing in it is trusted.** It names Packages and versions, never an
address or a path, and one wrong entry refuses the whole file. Because the preparation runs the Project's
own code, the user is asked first and told so.

<a id="cr-70"></a>

## CR-70 — Projects also answer at .test

Built 2026-12-23, on the owner's instruction (`22`, 1.2 and CR-50, which put `.localhost` first).

**It is a second address and off by default.** Browsers need nothing for `.localhost`; `.test` is for tools
that do not know it. Both web servers answer to both names, so an address that was saved keeps working.

**Windows is told through its hosts file**, which only an administrator may change. So Windows asks when
it is turned on, and once for each new Project, before it starts. Who says no gets the other address, and
the Project starts all the same. An address Windows does not know is never offered. A name server of our
own would ask only once, but it would have to run always and own a port that other programs use.

**The helper that may change that file accepts names under `.test` and nothing else**, and sends them only
to this computer: whoever can write there could send a bank's address elsewhere. It keeps every other
line as it was. Turning it off and uninstalling take the names out again.

<a id="cr-71"></a>

## CR-71 — MongoDB, and Garnet for what uses Redis

Built 2026-12-23. The owner put Redis back into the plan the same day, which lifts the deferral of CR-33.

**Garnet, under its own name.** There is still no official Redis for Windows. The builds that call
themselves Redis are made by individuals, and this catalog ships what a vendor makes and publishes a digest
for. Garnet is made by Microsoft, has a native Windows build, is maintained, and speaks the protocol
every Redis client uses. The page that lists the Packages says so to whoever looks for Redis.

**It keeps its data.** Every change is written to a log at once and read back at the next start, also after a
crash. Lua is on, because Laravel's queues and locks are written in it.

**It runs on .NET, which most computers here do not have**, so .NET is a Package it depends on. It is `Shared`,
so its folder never changes: `{programs}` names the folder of the shared tools, and an update of .NET
changes nothing in a server that runs on it. Microsoft publishes SHA-512, which `updates` can now read.

**MongoDB has its yearly lines only** (9.0, 8.0, 7.0). The releases between them are supported for a few months.
Each line has its own data folder, as PostgreSQL has. The vendor's archive is about 1 GB because it
holds debugging files, which are left in it.

**PHP reaches both through its vendors' own drivers**, switched on in PHP's details as Xdebug is. They come
in archives, so `placeArtifact` can take one file out of one. A driver is what a Project needs, so
`devserver.json` names it and brings it along; Xdebug is marked `personal` and stays out.

**An extension is checked against the PHP it goes into before it is turned on.** The drivers of December do
not load in PHP 8.5.9 from July: PHP starts without them and says so only in a log. What a library
calls is written in it, so it is compared with what PHP has, and the user is told to update PHP first.

<a id="cr-72"></a>

## CR-72 — What pages show with dump() is read in DevServer

Built 2026-12-23, from the list of what competitors have (Herd calls it Dumps).

**A file PHP reads before every page defines `dump()` and `dd()`** and sends what they are given to this
application. Symfony's library, which Laravel uses, defines them only where they do not exist, so it needs no
change in the Project, and it is still what turns the values into text. The line that is shown is the
user's own, also when a library made the call, and a Blade view is named instead of what it was compiled to.

**It is off until the user starts it, and off means nothing is there**: no function is defined and nothing is
sent. While it is on, `dump()` exists in every site, also in one without Laravel. A site that defines its own
`dump()` without looking whether there is one fails meanwhile, which is why it is not on all the time.

**When DevServer is closed the page shows its values itself.** It finds out within a third of a second.

**Only this computer can send, and only with a key** that is made anew each time and kept in PHP's own folder.
Any page in a browser can reach a port here, so without the key it could put words on the screen. What arrives
is text and is never run.

**The terminal is left alone.** `artisan` and queues run there, and their output belongs there.

**PHP installed earlier needs one repair**, because its settings file has to name the new file. The page says so
and has the button; only the settings are written, and the user's own part of them stays.

<a id="cr-73"></a>

## CR-73 — A Project's site can be opened to others for a while

Built 2026-12-23, from the list of what competitors have. It was among the things kept for later in `22`.

**Cloudflare's own program does it**, and needs no account. It is a Package like any other: a digest from its
maker, updated from its maker, installed the first time somebody shares. It connects out, so nothing on this
computer listens for strangers and no router has to be changed.

**The user is asked every time**, and told who can open the site, until when, that errors on a page are seen by
visitors too, and that Cloudflare's terms apply. It is the one thing here that lets somebody else in.

**It ends with the application, however that ends.** Windows ends the program when this one is gone, also after a
crash. While it lasts it is shown on the Project's row, not in something that has to be opened.

**Only the shared site answers.** The web server learns the public name for that one site and forgets it after.
Other Projects, and the pages that manage databases, do not know the name.

**Pages are told they are visited over https**, by the header the program adds. It is believed because only
this computer can reach the web server. WordPress keeps its own address in its database, so while it is shared it
is told the public one. A site whose `wp-config.php` fixes the address, as an imported one does, cannot be
told, and sends its visitors to a name they cannot open.

**The program gets an empty settings file.** Without one it reads the settings of a tunnel the user may have,
and would open that instead.

<a id="cr-74"></a>

## CR-74 — AI tools can look after the Projects

Built 2026-12-23, from the list of what competitors have. `19` had left it out of the first version, and the
owner put it into the plan.

**A program of its own, `DevServer.Mcp.exe`, speaks the Model Context Protocol** over its standard input and
output. The AI tool starts it, so nothing listens on a port and nothing runs while nobody uses it. It works
while the window is closed, because it uses the same data and the same capabilities.

**It looks, starts, stops and opens a page.** Nothing it offers installs, removes or deletes, and its approval
service refuses, so that such an operation could not be reached by a mistake either. A path is the caller's
choice and the server never is: only the Project's own site is opened.

**Opening a page is what it is for.** The answer holds the page, what it passed to `dump()`, and what was
written to the error logs meanwhile, which is what a developer would look at after a change. When the Dumps
page is catching at that moment, it goes on afterwards.

**It says which PHP to use.** A Project's commands need the version it runs on, and the one on `PATH` may be
another.

**The user's AI tools are not changed.** Settings shows the one command for Claude Code and the lines for the
others, to be copied.

**The protocol's own library is used** (`ModelContextProtocol`, Apache-2.0). It needs newer hosting assemblies
than the application, so the program has a folder of its own, as the service host has. Published it is about
100 MB, most of it the runtime. It finds the declarations and the service host one folder above it.

**CR-18 allows one window per user, and this is a second process beside it.** That rule keeps two windows from
installing at once and from working against each other. This one never installs, reads the same record of what
runs as the window does, and starts and stops as the window would. An update ends it before it replaces files.

<a id="cr-75"></a>

## CR-75 — Projects first, updates within a line, and a list that can be scanned

Built 2026-12-23. The owner chose these three from the notes of the design tour.

**Home begins with the Projects**: the running ones first, five at most, each with Start, or Open and Stop. It
uses the Projects page itself, so starting from Home gives an Environment, offers a fix and says why exactly as
there. The order is worked out when the page opens and does not change under the pointer.

**An update of PHP stays in its release line.** 8.5.9 is updated to 8.5.14 and not to 8.6.1, because Projects
and extensions are written for a line. The newer line is named under the update and installed beside it with a
press. PostgreSQL and MongoDB stayed in their line already, and now name the newer one too, with the note that
databases stay where they are. Where several lines are installed, each hears of its own update.

**The Projects go along with an update within a line** (the owner's answer, 2026-12-23). Before, they stayed on
the old version, so an update did nothing for them. The Environment itself is changed, once for every Project
that shares it, instead of leaving an unused one behind at each update. Where the old version runs, it is
stopped and the new one started in its place, because both answer at the same port; when the new one does not
start, everything goes back and the page says so. Which Projects go along is said under the button first.
Across a line they stay, and the result says so.

A Package that keeps one version (Node.js, Composer, Git, .NET) is different: its update removes the old one, and
a Project whose Environment still named it could not start. There they always go along.

**The list of Packages has rows of two lines**: name and state, then kind and one version, with where an update
leads. A Package that is not installed says nothing, because most are not. All, Installed and Updates replace the
box of check marks that was under the list; those are on the page that shows the Packages by kind.

**What is typed narrows the list at once.** The earlier rule, a button because each search read the catalog
again, no longer holds: the list is narrowed from what was read. It looks in descriptions too, so whoever looks
for Redis finds Garnet, and it also finds what the user chose not to list.

<a id="cr-76"></a>

## CR-76 — PHP 7.4, 8.0 and 8.1 for old projects

Built 2026-12-23. Who comes from XAMPP or Laragon often brings a project that needs one of them, and Herd, Laragon and
Open Server offer them.

- They are the last versions php.net made, checked against the digests it publishes. A version its makers no longer
  mend is marked `"ended": true` in the declaration, and the list says it is for old projects only. The newest is
  still what is offered first.
- What differs is in the data: the image library is `gd2` in 7.4 and `gd` after it, and both are asked for, because
  a library that is not there is left out. `zip` is part of PHP before 8.2.
- What DevServer runs before each page is written for 7.4, the oldest. A newer word in it would have broken every
  page there.
- Xdebug is offered for all three. The Redis driver is for 8.0 and 8.1 and the MongoDB driver for 8.1: nobody
  publishes one that can be verified for the others, and the switch is then not there.

<a id="cr-77"></a>

## CR-77 — A Node.js version per Project

Built 2026-12-23.

- Node.js is kept in several versions side by side, as PHP is, instead of one that is replaced. Its update stays in
  its release line, and a newer line is installed beside it.
- A Project is given the version it asks for in `.nvmrc` or `.node-version` where that is installed, or another of
  its line, and otherwise the default. PHP reads `.php-version` the same way. The files are read and never written.
- On the Project every runtime it uses has its own box. One its Environment does not have yet reads "Not chosen",
  and choosing it adds it.
- A kind of Project may use something without needing it. Node.js that is not installed holds nothing back.
- The first version can be typed in a terminal right away (`"onPath": true`). What a terminal finds goes along with an
  update now, for PHP too: a new Project is given the default, so it would have begun on the version just left.

**Known:** what `npm install -g` put into one version is not in another, as with nvm.

<a id="cr-78"></a>

## CR-78 — Commands that run with a Project

Built 2026-12-23. A queue worker, the scheduler and Vite were left to terminals the user had to keep open.

- **A Project has a list of commands**, on its details. Its kind offers some (`processes` in `ProjectTypes.json`: for
  Laravel a queue worker, the scheduler, Vite and Reverb where the project has them), all off until switched on, and
  the user adds others with a name and one line.
- **They run as if typed in the Project's terminal**: its folder, and its versions of PHP and Node.js first. They
  start after its servers and stop before them, and like the servers they go on when the window closes.
- **The same host runs them as runs the servers**, told that it is a command: all it says is kept in one log, and one
  that ends after working ten seconds is started again. A worker ends by itself to take up new code. One that ends
  sooner has a mistake in it, so the user is told, with its own last word, and the Project goes on.
- **A command is asked to end, not killed**, within six seconds. Vite removes a file then that would otherwise
  leave every page pointing at a server that is gone. The command prompt asks whether to end a batch file and waits;
  its input is closed first, which answers it.
- They are kept with the Project's settings on this computer and not in `devserver.json`: that file comes with a
  repository, and should not decide what runs on whoever opens it.

<a id="cr-79"></a>

## CR-79 — Node.js and other programs have an address

Built 2026-12-23. A Node.js Project was recognised and had no address.

- **A kind of Project can answer by itself** (`"app": true`). Its web server then only passes on, live connections and
  streams included, from the same kind of address as any other Project, with HTTPS and `.test` as they have it.
- **What starts it is read from the project**: `npm run dev`, with the port said in words where Vite, Astro and
  Angular need that, or `npm start`. For Django and Go it is known too. Any other program is recognised by its files,
  and the user says what starts it, or starts it and only gives its port, as with Docker.
- **It gets a port of its own**, kept, and found in `PORT`. If somebody else has the port, that is said before the
  start: many programs would quietly take the next one, where nobody looks.
- Until it answers, its address shows a page that says so and looks again.
- **Where it really listens is looked up.** Told "localhost", some programs choose `::1`. nginx asked `127.0.0.1` first
  and waited two seconds at every request.
- A Project whose own program ended does not count as running.

**Known:** nginx and Apache are declared to need PHP, so who only uses Node.js installs PHP too.

<a id="cr-80"></a>

## CR-80 — Laravel for Rust

Built 2026-12-23. Laravel for Rust came out on 1 December. A new one needs Rust, a C compiler, Laravel's own tool and
Node.js, and on Windows that is usually an evening.

- **Three Packages more**: Rust, a C compiler (w64devkit) and the Laravel CLI. None needs Visual Studio, an
  administrator or a change to the computer. Each is updated from its provider like every other.
- **Rust is fetched in four parts** instead of its one archive of 560 MB, two thirds of which is documentation and
  tools nobody asked for. A version may now consist of parts, each checked against the digest its provider publishes for it. A version
  with one part unchecked is not offered. Archives may also be `.tar.gz`, under the same rules as `.zip`.
- **The C compiler is found only by the Projects that use it**, and last. It comes with small copies of `find`, `sort`
  and others, which would answer in everybody's terminal instead of Windows' own.
- **Laravel's tool makes the Project**, because its starting files change every week. It insists on making the folder
  itself and refuses names in other alphabets, so it gets a plain name inside the Project's folder, and what it made
  is moved up.
- **The database is the Environment's**, and without a server it is a file, so nothing else has to be installed. Laravel is
  told of MySQL and SQLite in `Cargo.toml`, which only it needs.
- **It runs with `laravel dev`** at an address of its own (CR-79): the server, a worker for its queue and Vite. A change to
  the code is compiled and served by itself.
- **It says beforehand that it takes minutes.** About 440 libraries are compiled on the user's computer.
- A server, a port and a database may stand in one address (`DATABASE_URL`). A database server that moves to another port is
  now followed there too, and an imported Project's database is found there.

**Known:** Cargo keeps what it downloads in `.cargo` in the user's folder, as everywhere, and uninstalling Rust leaves it.
Mail does not go to Mailpit: this version of Laravel cannot send to a mail server yet. Behind HTTPS it writes its own full
links with `http://` until the project trusts the web server (`trust_proxies`), which is the project's code.

<a id="cr-82"></a>

## CR-82 — Active services are the active ones

Built 2026-12-23. The overview listed every installed version under "Active services". With two or three versions of
each server, what runs was hard to find among what rests.

- **Listed is what runs, what ended by itself, and what was pressed on this page.** The rest is one press away, with a
  number. The first time, when nothing has run yet, all of it is open to choose from.
- **A row says why it matters**: its port, the projects that are given this version, and for a database the pages that show
  it. A resting version nobody is given says that too, which helps when old ones are to be removed.
- **"Start again" brings back the last set**, after everything was stopped or the computer was turned off. It is what ran when the
  page was opened or something was started, so whoever stops three one after the other gets three back.
- **The page looks again every five seconds** while it can be seen, and draws only what changed. An unexpected end is written to
  the log once and not at every look.

<a id="cr-81"></a>

## CR-81 — Search, file storage, and the command line of WordPress

Built 2026-12-23. The owner chose three of the tools that were still missing: Meilisearch, a store that speaks Amazon's S3,
and WP-CLI. All three are declarations, with one new name in the format.

- **Meilisearch keeps its data through updates.** A new version comes every week and cannot read the files of the one before
  unless it is told to convert them, so it is. All of 1.x share one data folder. After an update the older version no longer
  reads it.
- It listens on this computer only and sends no statistics. It asked for no key, which CR-84 has changed.
- **RustFS, and not MinIO or SeaweedFS.** MinIO no longer publishes free builds. SeaweedFS is a quarter of the size, but
  opens many ports, and some of them take files without a key, which any open web page could use. RustFS opens two and wants a key on both. The key is
  `devserver` for everybody: it is for test files on one computer and is shown beside the address.
- **`{filesPort}` is new in the format.** A file store listens twice, for its page and for the files, as a mail catcher does (CR-64).
- **A service may be started in its data folder** (`workingDirectory` of `defineService`). RustFS splits the path it is given at every
  space, so it did not start for a user whose name has one. It is now started in the folder and told to use it.
- **They are not added to projects by themselves.** Meilisearch and RustFS are large, so a project gets them when the user puts them into
  its environment. A new Laravel project made with them has its settings filled in.
- **WP-CLI is installed as Composer is**: one file that PHP runs, and a small `wp.bat`, so `wp` uses the project's PHP.

**Known:** Meilisearch is 352 MB and RustFS 223 MB to download, and RustFS takes 700 MB once unpacked. RustFS asks its maker at each start whether there is
a newer version, which sends its own version and nothing else, and has no switch for it. The `wp db` commands of WP-CLI 3.0.1 do not work
when the path of the database has a space in it. Its makers have mended that after 3.0.1, and the next release comes by itself. RustFS does not make a bucket by itself; its page does. A project's settings do not follow
when the files port is changed, as with the mail port.

<a id="cr-83"></a>

## CR-83 — One card for each application, whatever versions it has

Built 2026-12-23. The owner has four versions of PHP, and every one was a row of its own with the same name. Three designs
were shown, and the owner chose the first.

- **On the overview an application is one card.** A version that runs is a line in it, with its port, its projects and its links.
  One that rests is a button with its number, and a press starts it. Several can run at once, as projects need them.
- **The button says whom the version is for**: a project, "unused", or "older" where a newer one of the same release line is
  installed beside it. That one can usually go.
- **Applications with something running come first**, and the order then stays until the page is read again. A card that moved
  when it was pressed would be lost. This replaces the fold with the stopped ones (CR-82).
- **On the Services page the versions stand under their application**, each a row as before, because that page is for each of them.

**The window has a real minimum size**, 960 by 640, which is as wide as half of a Full HD screen, and less only where the screen itself is
smaller. It was 900 by 560, where the overview's second column left the first no room for names. In a narrow window that column
now goes below.

<a id="cr-84"></a>

## CR-84 — A key of its own for a server every web page can reach

Built 2026-12-23, on the owner's word, after CR-81 was checked. Meilisearch ran without a key and allows requests from every
website, so a page open in the browser could read, change and delete what was in it. That is the reason SeaweedFS was
not chosen in CR-81. RustFS allows no other website, so its known key is enough there.

- **A package names its secrets** (`"secrets": ["key"]`). Each is suggested as 32 random letters and digits, another for every
  installation, and is kept with its settings like a port. The user sees it there, can copy it, and can write another.
- **The server is given it in its environment**, not as an argument, which every program on the computer can read.
- **A new Laravel project gets it by itself** (`MEILISEARCH_KEY`), and the address of the server says what else to write.
- **One installed before there was a key goes on without it**, and gets one when it is updated, repaired or its settings are saved.
  The projects that use it then need the key.

**Two ports of one package are always two.** RustFS listens twice, on 9000 and 9001. Where both were taken, as by two versions
of PHP, an installation by one press gave it 9002 twice, and "Use port ... instead" could offer it its own other port.

<a id="cr-85"></a>

## CR-85 — Everything that is downloaded, on one page

Built 2026-12-23. A download was seen only on the page that began it, and only as a bar. Whoever left that page saw nothing, and
afterwards there was no trace of what came from where.

- **Whoever downloads says so in one place** (`IDownloads`): packages and what is added to them, the archives of new projects, and the
  application's own updates. The page only looks there, so it shows a download whichever page began it, and leaving stops none.
- **The speed is what arrived in each whole second**, kept for two minutes and drawn as one line. The number beside it is the average of three
  seconds, because one alone jumps about. Silence is drawn as nothing arriving. The wait for an answer and the check of the file are not counted.
- **One can be stopped without the others.** The install it belongs to ends as when it is cancelled, not as a failure.
- **The last 200 are kept** in the operational store (schema step 9), with address, size, time and the reason when one failed. The address is the
  one asked, never the one it led to, which can carry a signature that opens the file.

**Known:** what Composer, npm and Cargo fetch is fetched by those programs, and is not seen here. A file from the cache is no download. One that runs
when DevServer is closed is not in the list.

<a id="cr-86"></a>

## CR-86 — What is on the computer already, and a tray icon that answers

Built 2026-12-23, on three remarks of the owner.

- **Every program says where a copy of it may be.** The look for copies was there, but Cloudflare Tunnel, Mailpit, Meilisearch, RustFS, Garnet and
  .NET had never been told their own names, so they were "Not installed" for whoever had them. A test asks every new package for it.
- **It looks where programs usually are, and not only on the search path.** That path is the one of the moment DevServer started, so
  what was installed since was missed. It now reads the path as it is, the folders of WinGet, Scoop and Chocolatey and the usual program folders, and
  asks a program of that name that is running where it is.
- **It looks once more before an install and asks.** A copy found is named with its version and folder. As before it is never adopted, repaired
  or removed (CR-45).
- **The tray icon was only a light.** Windows was told where to send its clicks, and nobody listened. A click opens the window, the right button a menu with
  Open and Quit. Quitting there is closing the window: servers stay on. It comes back when Explorer is started again.
- **Downloads is beside Settings** in the menu. This replaces its place in CR-85.

**Known:** a copy in a folder of its own that is neither on the path nor running is not found, nor one inside XAMPP, Laragon, WSL or Docker.

<a id="cr-87"></a>

## CR-87 — What is running is seen everywhere, and a download can be paused

Built 2026-12-24, on three remarks of the owner. A page is built again each time it is opened, so whoever left Packages during an install and came
back saw a page that knew nothing of it, and could begin the same install twice.

- **What is being installed is said in one place** (`IPackageActivity`), by the Package Manager itself, whoever asked it. `LiveWork` joins it with
  the downloads and is the one thing the pages ask: Packages and the catalog show it on the row, Home and Services above their lists, since what is on its
  way is in none of those yet. When it is over they read what is installed again. Any page can stop what another one began.
- **What an operation came to waits.** When it ends after its page was left, the next Packages page shows it, once.
- **Downloads has two marks in the menu.** One says how far the running ones are together. The other counts what ended since that page was last open,
  red when one failed, and goes when it is opened. One the user stopped is not counted, nor one that ends while the page is open.
- **A download can be paused.** The connection is closed, because no server waits for minutes, and going on asks for the rest only, under the
  condition that the file is still the same. A server that sends the whole file again is listened to and what is here is left out; the page says that it
  began again. A file that was replaced meanwhile fails, it is never joined. The digest is compared at the end as always.
- **Going on without a connection loses nothing.** It is paused again and says so. The time of a pause counts in no speed.

**Known:** a paused download, like a running one, is lost when DevServer is closed. One that breaks off by itself still fails and begins again. A removal
without steps of its own cannot be stopped, as before.

<a id="cr-88"></a>

## CR-88 — A project that is being made says so, and the Projects page shows one thing at a time

Built 2026-12-24. The owner's first Laravel for Rust project would not start: its program said that there was no Laravel application there. Nothing was
wrong with it. It was still being made, for 13 minutes, and was on the list from the first second. The page had been left and opened again, knew
nothing of the making, called the project stopped and offered to start it.

- **What is done with a project is said in one place** (`IProjectActivity`), whoever asked: making, setting up from a file, importing, starting,
  stopping. `LiveProjects` tells the pages, at each step and every second. Every page shows how far it is, and any of them can stop it.
- **A project that is not finished is not started.** The Project Manager refuses it, so this holds for the AI tools too. That it is unfinished is
  written down before its first file and taken back after its last, because DevServer can end in between. One that was left that way says so, and
  is made again or removed. Its files go to the Recycle Bin, as with every project.
- **The Projects page shows one thing at a time:** the list, one project, or one of the forms. A project's page begins with what it is, whether it
  runs and the next thing to do with it; then what has to be known now; then its address and folder, what runs with it and what it runs on. Removing it
  comes last. With no projects yet, the page is the three ways to begin.
- **A form that is at work outlives its page.** The next one takes it over with what was typed. A failure shows the last lines of the program
  that failed, which used to be in the log only. One project is made at a time; asking for another shows the first and says why.
- **The page looks again every five seconds** while it is on the screen. A failure that is no longer true goes, what others started or removed is
  followed, and nothing that is being typed is touched.
- **A page that was left stops listening** (`PageLife`). None ever did: when WPF tells a page that it was left, its data context is gone already, and
  every page asked for it only then. So each visit left a page at work behind it, and what an operation came to never reached the next Packages page (CR-87).
- **Closing while a project is made** is `Leaving`'s question like any other work: wait, stop or stay. Stopped, DevServer closes when what was half made is
  gone. When Windows ends it first, the project is known to be unfinished.
- **What makes a project gives way to everything else.** A compiler takes every processor, and starting a web server beside it took 15 seconds.
- **Two false alarms are gone.** A web server that is started again to read its sites was called crashed by whoever looked in that second. One that
  serves only programs of their own was said to lack PHP, every few seconds.

**Known:** Laravel for Rust compiles all of itself before it is ready, and its installer cannot be told not to: 10 to 15 minutes the first time. When
DevServer is ended while it makes a database, that database stays and can be removed on the Databases page.

<a id="cr-89"></a>

## CR-89 — A web server answers only names it knows, and a project is removed with one question

Built 2026-12-24, the owner said to fix every finding of the review.

**Names nobody knows are refused.** A web server refuses every host name that is no site's: nginx closes the connection, Apache answers 403, with and without HTTPS. Only `localhost` and `127.0.0.1` reach the folder chosen at install and the pages with a folder there, such as phpMyAdmin. What refuses is written at the end of `sites.conf` at every start, so servers installed earlier have it after their next start and need no repair. A name of the user's own that points here, or `host.docker.internal`, is refused as well. The public name of a shared site is no longer only in memory (corrects CR-73, and CR-74 where it did not see this): each is a small file under the application's data, held open by the process that shares and gone with it, so the window and the program AI tools start write the same settings. One that nobody holds is ignored and deleted. No public address is asked for while the web server would answer strangers, and sharing ends at once when the site is not served under its public name.

**Removing is one question.** Removing a project asks first, in one window with the project's name: remove and keep the files, remove and move them to the Recycle Bin, or cancel, which changes nothing. Then its public address ends, it is stopped as Stop does it, the files go if that was chosen, and the registration goes last, so a folder that Windows will not move keeps its project and removing can be tried again. DevServer never deletes the files for good. Windows does that silently with what its bin cannot take, and does not say so beforehand for a folder that is too large, so the limit set in Windows, a bin that is off, network drives and paths that are too long are looked at first: the files then stay and the user is told. Should that miss a case, Windows is told to ask the user. The application takes back a project it has just made without asking, and leaves its files to who made them.

<a id="cr-90"></a>

## CR-90 — Stop ends the work, and never what puts it right

Built 2026-12-24, on the findings of the review.

- **Only the work can be stopped**: the download and the steps. The undo, the restore point and the history row run whatever was pressed.
- **What has begun to be deleted is deleted.** A removal can be stopped until then. An installation can be stopped until its files are in place; after
  that its record, its place on the search path and its service are finished too.
- **History says what happened.** Stopped before anything changed is `Declined`, the word for the user's no. Stopped after that is
  `PartiallyCompleted` with `OperationStoppedPartway`, also for a package that keeps one copy and was being written over. Finished is `Succeeded`, even
  when Stop came late.
- **A repair stops a service and keeps its entry.** The entry is written again when the repair or the saved settings worked. When they did not, it is the
  old one, and the server runs again if it was running.
- **While a repair has a server's files, the server is held** (`IPackageActivity.Hold`). It is not reported as one that ended by itself, and it is not
  started on files that are half written. The missing entry used to see to both.
- **The Repair button starts again what was running**, as saving settings does.
- **The Packages page asks the whole catalogue what is installed**, never the listed rows. Since the search (CR-75) it had asked the rows, so
  looking for nginx emptied its PHP address and hid the ports of other servers.

**Known:** the restore point holds the settings and not the program, so a repair stopped while unpacking says that it stopped part-way and has to be
run again. The hold is not seen by the MCP program.

<a id="cr-91"></a>

## CR-91 — DevServer does not close in the middle of its work

Built 2026-12-24, on the findings of the review.

DevServer does not close in the middle of its work (section 15.2, stages 2 and 3). One Core contract, IRunningWork, lists what must not be cut off: package operations, database backups and restores, imports, and making, setting up and moving projects. Each has a name, says whether it can still be stopped, and is held until it has ended and put back what it changed. Closing the window or Quit in the tray asks: close when done, stop and close, or keep open. What cannot be stopped, such as a restore that has begun to replace a database, is only waited for. Stopping may take a minute; after that DevServer stays open and says why. The installer and DevServer's own update ask nobody: they stop what they can and wait for a restore, however long it takes. Once DevServer has decided to close, they give it the usual fifteen seconds. A Windows sign-out gets four seconds. A change of the language replaces the window and asks nothing.

A restore is written down before it replaces anything, and a start that finds one unfinished names the database and offers the copy that was made before it. That copy is the only whole one, so it stays, and stays offered, until a restore succeeds or the user declines it. The command that makes a database is not stopped once it has begun: the server may have made it already, and only what is known by name can be taken away again.

The tray icon belongs to a hidden window of its own, because the window the user sees is replaced when the language changes. That window is an ordinary one and not message-only, or it would not hear that Explorer was started again.

The elevated helper reads the machine PATH with its variables and writes it back as REG_EXPAND_SZ. Every file that is written beside its place and then moved is flushed to the disk first and has a temporary name used once. The schema version is read again inside the migration's transaction, because the window and the AI server can start together.

<a id="cr-92"></a>

## CR-92 — A database keeps its character set, an import says what is missing, and every push is tested

Built 2026-12-24, on the findings of the review.

- **A backup says how its database was made.** A dump holds the tables' character set and sort order, and not the database's own, so after a restore
  the next table got the server's. The first line of a backup now holds it, as a comment: character set and collation, in PostgreSQL encoding, locale
  and who provides it. It is in the file and not beside it, so it goes wherever the file goes.
- **The declarations know the words.** `describe` asks and `createAs` creates (`17` §3.12). The Core carries names and values and knows none of them.
- **What is read back is not trusted.** Only English letters, digits and a few signs reach a statement. An old backup without the line is restored as
  before. When the values cannot be used, or the server refuses them, the database is made with the server's own, and that is said.
- **An import names what did not come along:** folders Windows would not open, links, and the scheduled events of a database. A database with a folder
  that could not be read is refused by name. Before, it arrived empty and was called done.
- **Every push and pull request is built and tested** on GitHub, with warnings as errors. The installer script runs all tests before it publishes;
  `-SkipTests` is for trying it out. Rule 7 keeps CI/CD out of the product, not out of looking after this repository.
- **One file says which library versions are used** (`Directory.Packages.props`), and `global.json` which SDK. The tests ran newer
  Microsoft.Extensions libraries than the application shipped; now both use 11.0.1. This replaces the reason CR-74 gave for the folder of the
  AI tools' program: it stays apart because it is published with its own runtime.
- **The six stores open the operational database in one place,** with one busy timeout for when the other program is writing. The stored formats are
  the same.

**Known:** events are named and not copied. PostgreSQL's own ICU rules, and Windows locale names with
letters outside English, are not kept.

<a id="cr-93"></a>

## CR-93 — One answer to what is installed, and a setting that says what it is

Built 2026-12-24, on the findings of the review.

What is installed, with its settings, was put together by hand in about ten places, one question for each Package, and by the tray's watcher every five
seconds.

- **It is asked in one place** (`IInstalledServices`), with one question to the store. What the catalog no longer has comes last, under its identifier.
- **The watcher keeps the list** and reads it again only when something was written, whoever wrote it: SQLite says whether another connection has, and each
  settings file has a size and a time. It looks at the files before it reads them, so a save in between is not missed. The state of the servers is still
  asked every five seconds. An empty list is never kept, because a store that cannot be read answers the same.
- **The disk usage is kept with its time** (`IKeptDiskUsage`) and measured again after an operation, after a download or after six hours, and never twice at once.
- **Copies the user has already are looked for once** (corrects CR-86, where each page looked every time it was opened): again with Refresh, with Discover
  and before an install, four at a time, and not after the page is left.
- **A declaration says what kind of setting a value is** and under which address a port is shown (`17` §3.18). Screens and the search for a free port knew it by
  name, and by two different rules. Without a kind the name decides as before, so nothing installed changes.
- **The names of the shipped tools are watched for in texts too.** The test read only the names of types and members, and `if (id == "…")` passed it.
- **The settings form and the list of the Packages page are classes of their own.** The page keeps the operations.

**Known:** the set of names a declaration may substitute stays closed (`17` §3.5, rule 3), so a new name is still a reviewed change. The main port is still the
setting called `port`.

<a id="cr-94"></a>

## CR-94 — A server keeps to its own files, Stop means stopped, and a report for who helps

Built 2026-12-24, on the findings of the review and an end-to-end run.

- **A server does not take another version's files.** With its own library missing, PHP 8.5 took the one of PHP 8.6 from the user's search path, started, and
  answered every page with 502. A server is now started without the folders of other versions of its own package, and of any other copy of its program. Every
  other tool stays, because a page may run it by its bare name. Project commands and the terminal follow the same rule.
- **Stopped means gone.** The host waits for everything its tool started, ends what is left, and is seen as running until its own process has ended. Stop then
  waits up to two seconds for the port.
- **A stop that was asked for is written down** until the next start, so that the window, the AI tools' program and a repair can tell it from a crash. Start, stop and
  removal of one service take turns.
- **What a repair stopped, it starts again**, also from Diagnostics. A removal that a locked file stops keeps the service entry, not started.
- **One installation at a time works in a folder,** and one that did not finish takes away the folder it made, never one it found. A step that failed after it began
  to write is partial, and nothing says that all was put back.
- **A link is deleted and never followed.** Removing Node.js after `npm link` would have deleted the source of the linked project.
- **The Windows service code is removed.** This replaces "What is kept and not offered" in CR-49, and ends what was left of CR-3 and CR-36. Nobody used it, part of it
  ran with administrator rights, and it must never come back as `LocalSystem`. No installation can own such a service (CR-49). Git keeps the code. The helper now
  changes only the machine's search path and `.test` names.
- **A problem report can be saved from Diagnostics.** Versions, packages with ports, the last operations, findings and the end of each log. Known secrets and
  whatever looks like one are taken out, also from PHP's list of calls and from database statements, and so are the user's and the computer's name. All of it is
  shown before a file exists, and nothing is sent.

**Known:** a server started by an earlier version is stopped the earlier way once. No filter finds every secret, which is why the report is shown first.

<a id="cr-95"></a>

## CR-95 — What a user reads first is tested, and a server speaks for itself

Built 2026-12-24, on the findings of the review.

- **Every screen is built in a test** as the application composes it, in both languages and both themes, and anything WPF cannot bind or find fails it. Words never
  stand in the shared styles, which are read once and outlive a change of language.
- **A server that does not start is reported with its name and the first line in which it complains,** because what it writes afterwards is a consequence. The line is taken
  from what the server wrote in this attempt, never from its host, is shortened to what a person needs, and hides passwords and logins. Its log is one press away.
- **When it complains about a file the user may write in, that file is offered before the repair,** because a repair keeps the user's lines and would fail again.
- **A server that ran and then ended** shows the last thing it wrote, and calls it that, because it need not be the reason.
- **Whoever has no settings begins with the language of Windows** when it is Arabic, and with its light or dark theme, which is followed until something else is chosen.
  Existing settings are never changed by this. The installer speaks both languages.
- **The keys belong to the controls:** a control says what it stands for, which writes the keys into its tooltip and lets the shell find it. Menu numbers are places and not
  pages. No key is taken while text is typed.
- **The edge of a field stands out by at least 3:1**, and a test counts it.

<a id="cr-96"></a>

## CR-96 — A project from a repository says what it lacks, and its own log is read

Built 2026-12-24, on the feature review of the same day.

The commonest beginning is a clone, and DevServer called it ready while its page could only fail.

- **What a kind needs is data:** each step of its `restore` names what is there once it was done, for which projects it is, and which package brings its program. What is not
  there is what the project lacks. "Ready" is said only when all of it is here; what cannot be known is said to be unknown.
- **"Prepare it" is the same work as setting up from `devserver.json`** (CR-69), after the same question about trust. Settings, keys and databases that are there stay as they
  are; only a missing key is filled in. A database on another server, port or user is the user's and is not looked for.
- **It is one of the things `IProjectActivity` says** (CR-88), with the same mark, progress and stop. Cut short by the end of DevServer, the project is prepared again, never made
  again: its files are the user's.
- **What a project lacks is looked for when somebody can see it**, for the projects on the screen, three at a time, after the list is drawn. A database server is asked once, and
  again when the page is opened, when something was done, or when the server was stopped in between.
- **What a command stands in for is not missing.** A front end that is built is not needed while Vite runs. Preparing builds it, and the first page says when it was needed.
- **One thing at a time is done with a project.** Making, preparing, starting, removing and importing exclude each other, also when they begin in the same moment.
- **A project's settings file is somebody's.** It keeps its letters in whatever encoding it has, is never read or written through a link out of the project, and nothing is left beside it.
- **The logs begin with the projects.** Laravel and WordPress catch errors and write them to a file no server knows of. The newest of a daily set is shown, and a stack trace is one
  line until it is opened. A link out of the project's folder is never followed. AI tools read the same.
- **WordPress writes its log only when told to.** The page says so and can turn it on. Only a plain line in `wp-config.php` is changed.

**Known:** without a lock file the libraries are named and not installed. pnpm and yarn have to be there already. Stack traces are grouped in projects' logs only. A database
made by hand elsewhere is seen when the page is opened again.

<a id="cr-97"></a>

## CR-97 — After a start the site is asked whether it answers

Built 2026-12-24, on the feature review of the same day.

"Running" meant only that the servers run. The first page is asked for once, with GET, and the project's page says "Answers in 120 ms" or what is wrong in one sentence, with the
project's own file and line.

- **Known reasons are data** (`PageProblems.json`, `17` §3.16.1), each with the one button that helps. None deletes or overwrites anything.
- **An answer that can be right is never called an error**, and what another project wrote to the same log is left out.
- **A project that still lacks something is not asked by itself**, because its code was not trusted yet. The automatic check can be turned off in Settings.
- **The AI tools and the window use the same visitor**, with the same limits: only the project's own site, no redirects, 8 MB and one minute.
- **The folder the browser opens is a setting of its own.** It was one of any number of keys and values that could be typed, and the only one that anything read.

**Known:** only `/` is looked at. A reason nobody wrote down shows the last error line and the log.

<a id="cr-98"></a>

## CR-98 — Databases are made, brought in, taken out and deleted on their page

Built 2026-12-24, on the feature review of the same day.

"The client sent me a 300 MB dump" needed the command line, and the databases of removed projects stayed without a word.

- **A file from somebody else is not a backup.** It can make and enter databases of its own, and hold commands that start programs. It is read to its end first, statement by
  statement. What makes or enters a database is left out, and the page says which one the file came from. Several databases in one file, tables tied to another name, or a command
  for the client program refuse the file before anything is touched.
- **How a server's language is read is in its declaration** (`import`, `content`). The code knows quotes, comments and delimiters, and no product.
- **What is there is saved first.** Into a database that is not empty the user chooses between replacing and adding. Failed or stopped, it is put back; a new one is taken away
  again. When DevServer is ended in between, the next start offers the copy, as after a restore.
- **Nothing is deleted without a copy that was read back.** The backup made before a deletion stays until the user deletes it.
- **An import outlives its page.** The next Databases page shows it, can stop it, and says once how it ended.
- **Removing a project names its database,** which is kept. One box in the same question backs it up and deletes it, not offered while another project uses it. It is found only by
  computer, port and name in the project's own settings file, never by a name alone.

- **A project's database is found by one rule**, whichever account it uses. No port means the usual one, and installed versions that share a data folder share their databases.
- **Accounts, owners, rights and server settings in a file are left out,** and the page says so. So is DEFINER. What reaches out of the database, or cannot be judged beforehand, refuses the file.
- **What makes room for a new copy never takes the last whole one:** the five newest copies made before a restore or an import stay, and the oldest of the last seven days. A file that is being read is never thinned out.
- **What is there is saved before an unfinished restore is put back,** because somebody may have worked in it since.
- **The server's limits are raised before a file is read into it,** until it is started again. A value that could be saved could not always be read back.

**Known:** the check keeps out what a dump never holds. It is no protection against a file made to do harm: a routine can put a statement together when it runs, and an import has every right on
the server. Two databases whose names differ only in capital letters are both left alone. A new database gets the server's character set, not the one in the file's CREATE DATABASE.

<a id="cr-99"></a>

## CR-99 — The menu has six entries, and Projects is the first

Built 2026-12-24, on the owner's instruction to do what the review proposed.

Projects, Databases, Mail, Problems, Tools and Settings. This replaces the menu and overview of CR-75 and CR-82, the place of Downloads in CR-86 and the place of its mark in CR-87.

- **Projects is the start page** and shows under the list what runs now, with its port, Stop all and Start again. With nothing there yet, it is three ways to begin and the language.
- **Mail is there only when something catches mail.**
- **What is wrong is in one place**, Problems, with a mark in the menu: errors and logs, dumps, and the check of everything.
- **Tools** holds the packages, the catalog, their services and the downloads.
- **"About and storage" in Settings** has the folders, their sizes, a way to free the download cache, and the program's own state.
- **Environments and the full list of services appear only with "Show advanced"**, which is on for whoever made an environment of their own.
- **An environment DevServer made goes with its last project.** One the user made stays, and can be renamed, or deleted when no project uses it.
- **The mark on Problems** is there for what the check of everything found and for servers that ended by themselves, and goes when that is put right.
- **A new window goes on where the one it replaces was**, as after a change of the language.
- **The real window is walked through** by `tests/DevServer.EndToEnd --window`, on a Windows desktop of its own. For that alone `App` takes its folders, its name and its stand-ins from
  outside (`Surroundings`).

<a id="cr-100"></a>

## CR-100 — One question for everything that is installed together

Built 2026-12-24, on the owner's instruction to do what the review proposed.

This changes how CR-68 asks, not that it asks.

- **What a new project brings is said before anything is pressed**, with versions and size, and a tick for a database that is optional.
- **One question approves the list**, with the technical side under "Show details". Each package still asks for itself, is answered only for exactly what was approved, and is
  logged. "Prepare it", setting up from a file and a fix that installs several ask the same way. The AI tools still refuse.
- **The button names the action**, and red means that something is removed or stopped.

**Known:** some packages have no known size, and the text then says "more than".

<a id="cr-101"></a>

## CR-101 — A folder is enough to open a project

Built 2026-12-24, on the owner's instruction to do what the review proposed.

Chosen or dropped, a known project is added, started and opened. Name and kind can be changed later on its page. A folder of several projects offers them all and starts none. One that
is not ready is shown with "Prepare it". Folders dropped one after another wait their turn, and one inside a project that is listed is asked about first. This replaces the form of CR-88 for adding a folder, except where the kind cannot be told.

<a id="cr-102"></a>

## CR-102 — DevServer can live beside the clock

Built 2026-12-24, on the owner's instruction to do what the review proposed.

This extends the tray part of CR-86.

- **The icon lists the latest five projects** with their site, Start or Stop, and the editor, and says once when a server ends by itself.
- **Closing the window ends DevServer unless the user chose otherwise,** and Quit always ends it. Work in progress is asked about only when DevServer really ends.
- **Editors are data.** Which ones, and where they are installed, is in `ProjectTypes.json`. The first one found is used until the user chooses.

<a id="cr-103"></a>

## CR-103 — Going back to an earlier version loses nothing, and two processes take turns

Built 2026-12-24, found by updating a copy of the old version.

- **`settings.json` never holds a word an earlier version does not know.** It takes such a file for a damaged one and begins with its own settings. "As Windows" is written as the
  theme that was shown, and `themeFollowsWindows` beside it.
- **Settings that could not be read, or are not valid, are never overwritten without a copy.**
- **A service is started, stopped or removed by one process of DevServer at a time,** the window or the AI tools' program. Two of them starting the same one had told each other
  that the port was taken.

**Known:** a web server that was running before the update answers unknown names until its next start. Repairing PHP while a project's own command uses it fails, and does not say why.

<a id="cr-104"></a>

## CR-104 — Home is the dashboard again, and Packages, Services and Downloads have entries of their own

Built 2026-12-25, on the owner's instruction after using CR-99: "page home must come back because it's like a dashboard". Six entries hid what is used every day, and several versions of
one program looked as if they were gone.

- **Home comes first, and answers in the order the questions come:** whether all is well, in one sentence that names what is not; what is newer, when the databases were saved last and how much
  disk is used; every server, with a button to start or stop it; and the projects. Only the sentence is its own. The rest are the parts the other pages use, so pressing Start there is pressing
  Start here.
- **It does not say what it does not know.** Before the machine has answered it is looking, and a figure that does not apply to this computer is not there.
- **The menu:** Home, Projects, Databases, Mail, Packages, Services, Environments, Problems, and at its foot Downloads and Settings. Mail is there when something catches mail, and Environments
  with "Show advanced". It is one list, so that the arrow keys go through all of it and the numbers follow its order.
- **Services is the full list again.** What was a second page of servers under Tools is a part of Home.
- **What CR-99 said about Problems, "About and storage" and environments stays.**

<a id="cr-105"></a>

## CR-105 — The version, a look for updates when asked, and starting with Windows are in Settings

Built 2026-12-25, on the owner's instruction.

- **The first card of Settings says which DevServer this is** and what the last look for a newer one came to, also when it failed. "Check for updates" looks now. It is the same offer as the
  button in the menu, which goes on looking every six hours.
- **"Start DevServer when I sign in to Windows" is off until it is turned on.** Windows holds the answer, in the list of programs it starts for this user, and no setting of ours repeats it: the
  user can turn it off in Task Manager too, and the switch then shows that. It needs no administrator rights. The uninstaller takes the entry away.
- **Started that way it opens without a window,** behind its icon (`--quiet`). Without an icon the window is shown, because there would be no way to it. No server is started by it.

<a id="cr-106"></a>

## CR-106 — The Downloads page shows the files that stayed, and removes the unused ones

Built 2026-12-25, on the owner's question where the old files are. "Free up space" was at the end of Settings, and nobody found it.

- **Every version whose files were kept is on the list, with its size and whether it is installed.** Unused is what no installed version came from. One button removes those, one all of them, and
  each row its own. Each asks first.
- **Nothing that runs needs them.** A repair of an installed version reads them, and downloads them again when they are gone.
- **Not while something is downloaded or installed,** as before. "Free up space" stays in Settings.

<a id="cr-107"></a>

## CR-107 — A server that somebody else installed is used, and never installed, repaired or removed

Built 2026-12-25, on the owner's instruction: SQL Server was on the computer and DevServer did not know it. It has an installer of its own, runs as a service of Windows, and cannot be unpacked
from an archive like the others.

- **It is no Package.** `OutsideServers.json` says how such a server is found among the services of Windows, how it is connected to, and what is said to it. It is not in the catalog, so nothing
  can offer to install it.
- **CR-45 stands: no installation is recorded.** What describes it is made anew each time Windows is asked, and is marked (`InstallationRecord.Outside`). Who asks what is installed does not get
  it. Who shows servers, or works with what is in them, asks for everything (`IInstalledServices.EverythingAsync`). So no page can repair, update or remove it.
- **An instance is told from another by its name,** which is its version here. The version of the program changes under it.
- **Windows asks before it is started or stopped.** The program with administrator rights has two more verbs, and accepts the names SQL Server gives its services and no other. "Stop all", "Start
  again" and stopping a project leave it alone: other programs use it.
- **The user's own Windows account is what it is worked with.** No password is asked for, kept or written. TCP, which is off in a new SQL Server, is not needed and not turned on.
- **A backup is its own kind of file,** `.bak`. The server writes and reads it itself, as an account that cannot see the user's folders. So it goes through one folder that account is let into,
  which is gone again afterwards. A `.bak` from elsewhere is imported in the same way. Its `.sql` files are not read here.
- **It is not backed up on the schedule.** What is in it may have nothing to do with DevServer, and be of any size.
- **A project uses it only when it was chosen.** The form for a new project has a choice of database server when there is one. Laravel gets its settings, and PHP the extension `pdo_sqlsrv` by
  Microsoft, which is fetched and turned on with it. That exists for PHP 8.4 and newer.
- **The extension has no list of new versions.** One archive holds the files for several lines of PHP, and the next one can leave a line out. A new one comes with a new DevServer.

**Known:** Microsoft's driver for PHP needs PHP 8.4, 8.5 or 8.6 in a recent build: 8.5.9 is too old for it, and 8.5.14 is not. Nothing is changed then, and the reason is said. It speaks through
an ODBC driver of Microsoft, and takes version 17 before 18. With 18 alone Laravel refuses the certificate every new SQL Server makes for itself, until `trust_server_certificate` is switched on in
the project's `config/database.php`, where it stands as a comment. SQL Server 2025 brings both.

The program `sqlcmd`, which comes with SQL Server or its tools, has to be there. It prints question marks for a line with an emoji in it, which matters to nothing that is done here.

<a id="cr-108"></a>

## CR-108 — The databases of a server with damaged files are read into new files

Built 2026-12-25, on the owner's question how DevServer deals with the known fault of MySQL in XAMPP: after a power cut it does not start, and people copy the files of a new installation over it.

- **That is not what is done.** On MariaDB it loses the accounts. On MySQL 8 the list of every table is in one of those files, and all tables are gone while their files are still there.
- **Nothing is written over.** New files are made. A copy of the damaged ones is opened, first gently and then less so, until every database was read whole. Then the damaged folder gets another
  name, the new one its place, and the databases go into it. The damaged folder is never deleted here.
- **What is tried is in the declaration** (`17` §3.12, `rescue`), in an order that was found by damaging real servers: the server's own recovery, one internal file taken from a new installation,
  and on MariaDB, when nothing opens any more, the files of each table brought into new ones.
- **A table that cannot be read does not cost the others.** Each is asked for alone then, and what is missing is told by name.
- **It is offered only when the server says that its files are damaged.** A wrong setting, a taken port or a full disk have other buttons.
- **It ends well or changes nothing.** What was read is among the backups before anything is moved. When the new files cannot be filled, or DevServer ends in the middle, the old folder goes back.

**Known:** on MySQL, a damaged `mysql.ibd` cannot be helped, because it is the only place that says what the tables are. Accounts are not brought back.

<a id="cr-109"></a>

## CR-109 — The user says how a database server is signed in to, and adds servers of their own

Built 2026-12-25, on the owner's instruction that the connection behind the backups can be changed, and new ones added.

- **Two things, in one form.** Every server on the Databases page shows who signs in and where. *Change* gives an installed one another user and password. *Add connection* adds one by its address: another computer, a container, a hosting company.
- **It is tried before it is saved**, and what the server answered is shown. One that is switched off now can be saved all the same.
- **A password is kept by Windows' own protection** for the signed-in user (DPAPI) in `connections.json`. It is given to a program in its environment and never on its command line, which every other program could read, and it is in no log.
- **An added server is only used where the user points at it.** Nothing that is done by itself sees one: not a new project, not an import from another tool, not a remedy. `IDatabases.AddedAsync` is apart from `ServersAsync` for that. Backups of another server are never shown under it, because one press would write them to somebody's computer. What replaces or deletes there says on which server that is.
- **Nothing is replaced with an account that could not make it again.** A database is replaced by deleting it and making it anew. So a database with a name nobody has is made and removed first; when the server refuses that, nothing is touched.
- **Automatic backups are chosen for each.** An added server is saved unless the user unticks it, and is looked at once an hour and not every ten minutes.
- **A project gets the same account.** `{password}` and `{login}` in `ProjectTypes.json` are filled with what was given, or the first page would fail.
- **Every kind is offered, also one that is not installed.** The owner saw only MySQL in the list, because only MySQL was installed, and took the others for missing. One without its programs says so and is installed
  from the form, which keeps what was filled in. For SQL Server the form names Microsoft's programs, which this application does not install.
- **SQL Server writes its backup itself**, so one on another computer needs a folder both can open. The file goes through it and is gone again. It can be named by its instance, and the user of Windows can sign in. Without a
  port there is nothing to knock at, so such a one is signed in to, for six seconds at most.
- **After a rescue (CR-108) the password is forgotten**, because the accounts are new.

**Known:** Garnet is not on the Databases page, installed or added: it has no databases with names. MySQL reads a password with letters outside English in the character set of Windows, so such a password can be refused. A server is encrypted to when it offers that, and its certificate is not checked.

<a id="cr-110"></a>

## CR-110 — The databases of MongoDB are listed, backed up, restored, moved and deleted

Built 2026-12-25, on the owner's instruction that every kind of database can be added.

- **MongoDB is delivered without a client and without its backup tools.** The tools (`mongodump`, `mongorestore`) are a Package of their own, `mongodb-tools`, 45 MB. `databases.programs` names it. Somebody who only wants to reach a server
  somewhere else installs the tools and not the server, which is 810 MB. An installed server without them shows its databases and offers them.
- **Four short commands are given by DevServer itself**: list, delete, what is in a database, and whether an account may write. MongoDB's shell would be one more download for them, and its driver one more library. `MongoCommand` speaks the
  wire protocol (OP_MSG, MongoDB 3.6 and later) and signs in with SCRAM-SHA-256 or SCRAM-SHA-1. It is called with arguments like the programs of the other servers, so everything around it is the same.
- **The password is on no command line and on no disk.** The tools read it from a file or an argument only. The file is a pipe that this user alone can open, for as long as the program runs.
- **There is no "New database".** MongoDB makes one when something is first written into it, and an empty one cannot be. `makesItself` says so, and the page tells it.
- **A backup is an archive** (`.archive`, or `.archive.gz`). It says itself which databases are in it, so one with several is refused, and one from another database is told, as with SQL. It goes into whatever database was chosen.
- **Encryption has to be asked for**, because MongoDB does not find that out by itself. As with the others the certificate is not checked.

**Known:** an address that begins with `mongodb+srv://`, as MongoDB Atlas gives out, is not understood; one of its servers can be added by its own name, and only the primary one takes a restore. An account has to be one of the database `admin`.

<a id="cr-64"></a>

## CR-64 — Mailpit: the mail a site sends stays on this computer

Built 2026-12-23, on the owner's instruction (`22`, 1.9).

**Every message is caught, and none is delivered.** Mailpit accepts any sender and shows the message in
the browser. It listens on this computer only; its own default is every network the computer is on.

**PHP is ready for it.** `php.ini` sends `mail()` to port 1025, where Mailpit listens. Without Mailpit
sending fails and says so, which is right: a test must never reach a real customer. WordPress uses
`mail()`; Laravel has its own settings, which the package's details show.

**A service with a page of its own** is declared with `page` (`17` §3.8). It is opened from Packages and
from Services like the database pages, but needs neither a web server nor PHP. `{mailPort}` is new,
because a program that listens twice needs two ports, and no Package is given one port for both.

**A project gets it when it is installed**: Laravel, WordPress and PHP list it under `uses`, so it starts
with the project. Its messages are in its own folder and go when it is removed.

<a id="cr-62"></a>

## CR-62 — PHP's extensions and Xdebug are switches

Built 2026-12-23, on the owner's instruction (`22`, 3.3).

**The switches are one setting.** Which extensions are on is a configuration value, `extensions`, like
the port. So it is saved, applied, undone when it fails, kept by a repair and carried through an update by
what already did that for every other value. The template no longer lists extensions; it gets their lines.

**What can be switched is read from the installation**, not written in the catalog: it differs between
PHP versions, and a user may add a file of their own. An extension whose file is missing gets no line,
because PHP complains about it at every start. One the user turned on below the dividing line of
`php.ini` is shown as on and gets no second line. Six are never offered: they need another vendor's
program, or are PHP's own tests, or write outside the installation when they load (SNMP creates `C:\usr`).

**Xdebug is a package that is part of another** (`partOf`, `17` §3.11). It has versions, a provider that
publishes newer ones and a digest for each, and it is downloaded, approved and verified like every other
file; but it is never listed or installed by itself. Its version begins with the PHP line it is made for.
It is downloaded when it is switched on and is not there, so a changed port needs no internet. A PHP that
Xdebug does not support yet says so beside the switch.

**On means that the editor is called for every request.** The alternative waits for a browser add-on
that nobody has when they first try it. When no editor is waiting, a page takes about 50 ms longer.

**Each file is downloaded on a connection of its own.** The server of xdebug.org garbles the request that
follows a file on the same connection; `curl` meets the same fault.

<a id="cr-63"></a>

## CR-63 — One page for the logs

Built 2026-12-23, on the owner's instruction.

**The declaration says which logs there are** (`logs`, `17` §3.9): errors and requests. Every service
also has the log of its host. PHP now keeps its own error log, which existing installations get with one
Repair. What a program writes to its error output is kept as well: for PostgreSQL that is the only log.

**The page only reads.** The files belong to the programs that write them. "Clear the view" hides what
was there until now and leaves the file alone. The last megabyte is read, and then only what is new.

**The colours are a reading aid.** Whether a line is an error is told from the words the common programs
use. A line no rule knows is shown as it is, and "Everything" leaves nothing out.

<a id="cr-41"></a>

## CR-41 — answered: Apache is deferred, and the owner's own test is what decided it

> **Reopened by the owner 2026-12-22: Apache installs, from Apache Lounge.** The digest is the
> one Apache Lounge publishes. Finding 2 below still holds, and it happened to the version this
> catalog declared: 2.4.68 was gone by that day. So `apache.json` names 2.4.72, and has to move
> with each release. Finding 3 is handled: a web page in place of the file is now reported as a
> failed download, not as a mismatch.

**Answered 2026-08-01 under a standing instruction, not a fresh choice.** Asked who the
vendor should be, the owner did not pick from the three options. They gave a test: *find where
XAMPP gets its Apache build, take that source or a newer one — and if there is a problem with
it, defer.* This records the answer that test produced.

**Where XAMPP gets its Apache: from Apache Lounge, in every branch.** Not inferred from a
readme and not recalled — read out of Apache Friends' own build system. `ApacheFriends/xampp-build`,
`src/apache.tcl`: on Windows XAMPP **does not compile Apache**. It downloads a prebuilt zip
from `apachelounge.com` for the VS17 line and from `home.apache.org/~steffenal/` for the
others — and that second path is a **302 to apachelounge.com**. So the owner's test converged
on the source `apache.json` already declares. It also strengthens it: `~steffenal` on
`home.apache.org` means the builder is an ASF committer, which is more than "some third
party". §2.1 of the ASF's own documentation still says a committer's binary is not a release
deliverable.

**And then the test's second half fired.** Four findings, each verified:

1. **XAMPP ships Apache 2.4.58 and has released nothing for Windows since 2023-11-21.** That
   is ten point releases behind, and the ASF's own vulnerability page lists **52 unique CVEs**
   fixed in the nine releases after it. Following XAMPP would mean shipping a network-facing
   server with a two-year backlog.
2. **Apache Lounge does not retain prior builds, and this is not a prediction.**
   `httpd-2.4.58-win64-VS16.zip` — the exact artifact XAMPP 8.2.12 was built from — is gone.
   So is `2.4.65`, the version the build repository currently targets. **XAMPP's own build
   system, run today, could not rebuild XAMPP.** For a catalog that pins versions, a
   distributor that keeps only the current build means every entry rots on the vendor's
   schedule rather than ours.
3. **Its failures arrive as HTTP 200.** A nonexistent file returns a 2451-byte HTML page, not
   a 404. Retrieval would then fail on a size or digest mismatch and report something that
   sounds like tampering, for a file that was merely withdrawn.
4. **There is no stronger route.** The PGP signature is over **SHA-1**, so signature
   verification — the escape hatch CR-31 offers — buys less here than the digest already does.

**No standalone Apache exists to take instead.** XAMPP publishes only the whole ~150 MB stack.
Lifting `apache/` out of a multi-product bundle would mean a digest covering the bundle while
the installed files are a hand-picked subset of it — C45's failure mode wearing a different
hat. And XAMPP's own checksums are MD5 and SHA-1 carried in `title=` tooltip attributes: two
independent disqualifications, unsupported algorithms *and* no document to fetch.

**So: deferred, and nothing needs undoing, because the current state already is the deferred
state.** Apache appears in the catalog, configures, declares its service, and refuses to
install with `repository.integrity_entry_placeholder`. What changes is the recorded reason,
which now says what is known rather than what was suspected.

**Four things would reopen this**, and the first is the likeliest: Apache Lounge archiving its
prior builds; a distributor with an organisational security process appearing; the ASF
resuming Windows binaries; or this project accepting a bundle-scoped digest, which it should
not.

<a id="cr-40"></a>

## CR-40 — answered: PHP declares its own service, and every boundary stays where it was

**Answered by the owner on 2026-08-02**, after the three options were laid out with their
costs. `php.json` gains a `defineService` step of its own: `php-cgi`, listening on a local
port. Both web servers point at it, and **one PHP process serves all of them**.

**What decided it was not elegance.** The two alternatives each bought exactly one
convenience — a single start button — and each paid for it by making PHP *invisible*: not on
the Services screen, not startable, not stoppable, and not diagnosable when a page fails. And
one of them reproduced a defect this project already knows by name: a service defined by
nginx **inside PHP's folder** survives PHP's removal, pointing at deleted files, retried by
Windows at every boot. That is the abandoned `PATH` entry again, in a costlier form, and CR-3(a)
was written to prevent exactly it.

**Five consequences, and the first is the one a user meets:**

1. **Two services must be started, not one.** The screen has to make that legible. A web
   server running while no PHP service is has to *say so* — 502 is the tool's answer, not
   this application's, and a user who sees only 502 has been told nothing.
2. **The port must agree across two packages**, which is CR-39 and is now load-bearing rather
   than theoretical. It stays non-blocking — a typed value works — but the cost is now
   visible: a developer types a fact the application already holds and can mistype.
3. **One `php-cgi` for every server means one PHP version for every site.** Switching the
   default version changes all of them at once. That is a real limitation of this shape and
   is stated so nobody is surprised by it later.
4. **Removing PHP removes its service**, which CR-3(a) already required and which this shape
   makes automatic rather than special.
5. **PHP becomes a package that runs, not a package of files.** It appears in the Service
   Manager on its own terms, and it is usable without any web server at all.

**One property of the tool, recorded so it is never "fixed" in the wrong place.** Windows has
no PHP-FPM; `php-cgi` serves **one request at a time per process**, so a slow page blocks the
next. The usual answer is several instances on different ports. That is a fact about the tool
and it is identical under all three options — it is written here so that whoever meets it does
not solve it by teaching the Core what a PHP worker pool is. If it is ever solved, it is
solved in a declaration.

### What was built for CR-40, and what it cost

**Built 2026-08-02, in the order the consequences bite.**

**The declaration.** `php.json` gains a `defineService` step in `install`, `update` and
`repair`, with a suggested port in its `defaults`. The bind switch is the tool's own and was
**read from PHP's documentation rather than recalled** — the manual documents the gateway
binary started as `php -b <address>` against a `host:port` — and the address written into the
arguments is loopback, so the listener answers this machine's servers and nothing on the
network. `17` §4.1 carries the declaration and the reasoning; `17` §4.7 item 4 is rewritten
from "neither can, and that is CR-40" to the answer.

**Consequence 1, which is the part that is easy to skip.** `ServiceReport` gains
`RequirementNotRunning`, raised as `service.requirement_not_running` with text in both shipped
languages. It is answered **only by the batch status member**, and that is a property of the
question rather than a shortcut: the fact is about two installations at once, so a report
produced for one subject has no standing to describe the other. The Service Manager asks
`IDeclaredRequirementSource` — a Package Definition projection, not a module, so its empty
edge set is unchanged — for which of the Packages it is looking at require which, and marks
every **running** service whose requirement has a service and has none of its installed
versions running. Stopped rows say nothing, because there is no false claim to correct.

On screen it is a light and a sentence, never a sentence alone: the overview gains a
`ServiceIndicator.Impaired` that outranks `Running`, warning-coloured and filled, and both
screens print a line above the fold. **The services screen now re-reads the whole list after
a start or a stop** rather than refreshing the row it acted on — without that, starting a web
server would come back with the notice missing and the screen would withdraw a warning that
is still true.

**Consequence 4** is asserted rather than assumed: a theory over every shipped declaration
that declares a service removes it and checks the entry was stopped and deregistered. It
passes because deregistration is keyed on the derived name and driven by the machine query,
which is what makes it general — but "it generalises" is the sentence the abandoned `PATH`
entry shipped under, so it is now a test.

**Consequence 2 is visible and still open.** The two suggestions agreeing is what makes a
fresh install of the runtime and either server work with no typing, and it is asserted over
the shipped catalog. It is *suggestions* agreeing rather than a fact being offered, because
**CR-39 is untouched** — nothing here hard-codes a path and nothing here closes it.

**And one thing the format cannot say, raised as CR-42 below.** The gateway binary decides
how many requests a process serves before exiting from an **environment variable**, and
`defineService` cannot carry one. That is a finding, not an obstacle routed around.

<a id="cr-33-answered"></a>

## CR-33 — answered: Redis is deferred, and it is deferred *pending a solution*, not dropped

**Answered by the owner on 2026-08-02**, and the wording of the instruction is part of the
answer: *defer it until we see a solution for it, keep it on the list of deferred things, and
come back to it after the updates.* So this is **not** a decision to ship without Redis
forever — it is a decision to stop spending on it now and to keep the question owned.

The three options stand as recorded, and none of them improved while it was open: the
Microsoft port is an abandoned network-facing server; Memurai works and **is not Redis**, so
listing it under that name would be this application telling a user they installed something
they did not; and WSL or containers are an architectural direction no approved document
mentions.

**What follows from "deferred" as opposed to "rejected":**

1. **The catalog says why, in one visible line.** A developer who looks for Redis and finds
   nothing concludes the application is unfinished. One who finds a sentence saying no
   official Windows build exists has learned something true, and learned it from us rather
   than after an hour of their own searching.
2. **It goes on a register that is read**, not into a task that quietly ages. Section 4 of
   `docs/history/15-TASK_BOARD.md` now carries a Deferred list; an item there has a reason and a condition
   that would reopen it, and an item with neither is a defect in the entry.
3. **The condition that reopens this one is specific:** an official native Windows build, or
   this project adopting WSL/containers as a supported shape. Not "when someone has time" —
   that is how a deferral becomes a silent cancellation.

<a id="cr-8"></a>

## CR-8 — decided in part 2026-08-02: an installer, unsigned now and signing-ready. Signing route still open.

**The owner answered the deliverable and the near-term signing posture on 2026-08-02:** build the
installer **unsigned now, structured so a signature is a later build step and not a redesign.**
Self-update is deferred from Version 1, as the research recommended and the owner's instruction
implied by scoping the work this way. **What stays open is only *which* paid certificate is
eventually bought** (or whether the app ships unsigned for its first release) — a spend decision
that does not block the packaging work and can be made when a release is actually cut.

The research below is what that decision rests on, checked against live vendor and Microsoft
pages rather than on what was true a few years ago.

**Two consequences of "unsigned now" that are written down so they are not discovered by a user:**
until a certificate is applied, first run draws SmartScreen's "unknown publisher" wall **and the
UAC prompt for the elevation helper says "Unknown publisher"** — the whole reason signing is not
merely polish for this app. The build must therefore make signing a single, obvious insertion
point (all three executables plus the installer, each timestamped), so the day a certificate is
bought is a `signtool` step and not an investigation.

**MSIX is eliminated for this application specifically**, and that is a finding, not a preference.
MSIX virtualises environment variables into its container, so the elevated helper's whole job —
writing the *machine* `PATH` — is defeated; it caps privilege at the installing user, which the
`LocalSystem` service host exceeds; and its service model bars dependencies outside the package,
which is exactly what the host does by design (it runs catalog tools). A traditional installer
(Inno Setup or WiX) has none of these frictions. A bare zip is rejected for Mark-of-the-Web and
for having nowhere to run the elevated step. **So the deliverable is an installer** — that much
the research settles.

**Signing is where the cost lives, and the facts moved since this was written into `10`:**

- **No certificate type buys instant SmartScreen reputation any more.** Microsoft removed that
  EV behaviour in 2024; reputation is now earned per file-hash over time regardless of cert type,
  so the EV premium buys nothing here.
- **Unsigned is not viable for *this* app.** An unknown-publisher executable draws "Windows
  protected your PC" (or an outright block under Smart App Control), and — the part that matters —
  a **"Unknown publisher" banner on the UAC elevation prompt**. An application whose entire second
  executable exists to request elevation cannot present that.
- **The free-and-trusted path has exactly one door, and this fact closes it: the project is
  closed source (owner, 2026-08-02).** SignPath Foundation is the only free signer Windows trusts,
  and it signs open-source projects only. So there is no free trusted signature available to this
  project — verified, not assumed.
- **What remains, therefore:** a paid OV certificate (cheapest verified route is a Certum
  open-source/individual certificate on a hardware token, well under the $150–300/yr of the large
  CAs; Azure Artifact Signing at ~$10/mo is cheaper still **but individual eligibility is
  US/Canada only**, which the owner's locale likely excludes), or shipping unsigned now and
  signing later. Either way **all three executables must be signed** — the `LocalSystem` host, the
  elevation target, and the download target each carry their own reason.

**Self-update should be deferred from Version 1**, and the reason is a coupling the owner must
see rather than a preference: an updater runs our code under our signature, so self-update cannot
be designed before signing is decided. Velopack (the current tool) also does not update
`Program Files` and has no concept of Windows services, so it could not refresh the host's
registration or the PATH helper without re-triggering elevation each time. Update Preferences
becomes "check and notify" for Version 1.

**What is buildable now without deciding any of the above:** the installer and the publish layout
can be built signing-*ready* — self-contained, untrimmed .NET 10, all three executables in the
layout the running application already expects (`ServiceHost\` beside the app) — so that adding a
signature later is a build step, not a redesign. That work is **gated by CR-8** and is not being
done in the "unblocked" sweep; it waits on the owner naming the deliverable and the signing path.

<a id="cr-42"></a>

## CR-42 — answered: `defineService` gains an `environment` map, and the listener is told never to self-exit

**ANSWERED by the owner 2026-08-02 — the first way out, not the cheapest.** `defineService` gains
an `environment` map, PHP declares `PHP_FCGI_MAX_REQUESTS=0`, and the third option — merely
establishing the built-in value and calling it acceptable — was rejected for a concrete reason:
it documents the symptom instead of removing it. Whatever the built-in count is, the listener
still exits after it, the host still follows its child out, and the service is still reported
`Stopped` on a working day. `0` means *never recycle*, so the process does not exit on its own
at all — the user-facing failure is gone at its source rather than annotated.

**It is the general fix, and that is the point.** Any service whose tool is configured by an
environment variable — not only this one — is now expressible, and it stays **data, not code**:
a map in the declaration, read by L2, carried through the step contract, applied by the generic
host to the child it launches. Rule 3 is untouched; no tool name enters the Core to make it work.

**The plumbing, stated so it is built and not improvised.** The value has to reach the actual
service process, and the host is the only party that starts it. So the registration writes the
declared variables into the service image path as a closed host option (beside `--child` /
`--working-directory`), and the host sets them on the child's environment before start —
arguments in, no channel, consistent with everything else the elevated boundary does. The
variables are the declaration's; nothing an unelevated caller supplies can inject one.

<a id="cr-39"></a>

## CR-39 — answered: the screen offers the dependency's installed address instead of asking for it

**ANSWERED by the owner 2026-08-02 — the first option: a member answers an installed Package's
service address, and the configuration screen proposes it.** The alternative — declaring that a
cross-package value is typed by hand and saying so — was rejected because the application holds
the fact, and Rule 12 exists precisely for "the application asking the user for something it
already knows."

**What makes this answerable now that it was not when CR-39 was raised:** a web server's
declaration carries `dependsOn: php`, and CR-40 gave PHP a declared service with a port. So the
chain exists — web server → its declared dependency → that dependency's declared service port —
and only the Package Definition layer may read any link of it (Rule 3). A projection walks it
and reports `127.0.0.1:{port}` for the installed dependency; the configuration screen offers
that as the default for `{runtimeAddress}`, and the developer accepts it instead of retyping a
fact the catalog already states. It stays a *default*, editable, because a developer may run the
runtime somewhere this application did not put it — offered, not imposed.

**This is also what makes CR-40's real answer reachable.** CR-40 said its proper fix — PHP
declaring its own gateway service — "depends on CR-39, because the two Packages must agree on a
value nothing can offer." That value can now be offered, so the agreement is the application's
to propose rather than the developer's to reconcile.

<a id="cr-43"></a>

## CR-43 — answered: a capability contract at Category A, and the Project Manager gains no edge

**ANSWERED by the owner 2026-08-13 — the third option, the one this request recommended. Built
the same day** (`IProjectServiceResolver`, its implementation, and `ProjectStarter`, which is
the first caller). A
Project's supplied Packages are resolved into startable services by a new outward capability
contract belonging to no module, in the shape `IDeclaredServiceSource` already uses. The other
two were rejected for what they would have cost: granting the Project Manager edges to the
Version Manager and the Configuration Manager makes the module `02` scoped to the fewest
connections in the graph into one of the widest, and growing the Package Manager a member that
resolves both facts at once puts Configuration Manager knowledge inside the Package Manager to
avoid drawing a line on a diagram.

**What this settles, precisely.** `ModuleEdgeTests.PermittedEdges["ProjectManager"]` stays at
its three entries — Package Manager, Service Manager, Environment Manager — and §6.11 gains no
line. The contract is `IProjectServiceResolver`: given a Project, it answers the
`ServiceSubject` list that `IServiceOperations.StartAsync` already accepts. It is implemented
where both facts are already reachable, and registered in composition like every other Category
A contract. `ServicesViewModel.ReadSubjectsAsync` proved the shape works from the presentation
layer; this moves that proof behind a contract the Core may hold, instead of leaving it as
something only a ViewModel can do.

**Why this is not a module edge wearing a different hat.** A module edge licenses one module to
ask another arbitrary questions for the life of the application; a capability contract states
one question and answers only it. The Project Manager does not learn that a Version Manager
exists, cannot ask it anything else, and the conformance suite still fails the build if it
tries. That is the same trade `IDeclaredServiceSource` made to keep declaration-reading in L2
without giving every caller an edge into the Package Definition layer.

### A second contract this answer required, which the owner did not name

**Disclosed rather than folded in, because it is a consequence of the answer and not part of
it.** Building CR-43's answer alongside CR-46's showed that the boundary the owner ruled on
occurs twice, not once. `IProjectServiceResolver` lets the Project Manager reach facts it has
no edge to — but the Environment Manager has **no Service Manager edge either** (§6.11 grants
it exactly one, to the Package Manager), and CR-46's activation must *start* the services an
Environment supplies. Nothing in CR-43's answer covers that, and the same three ways out apply
to it: grant the edge, grow an existing one, or add a capability contract.

**`ISuppliedServiceControl` was built as the third**, on the reasoning the owner had just
accepted for the first, and it is recorded here as a consequence rather than an approval. It
starts or stops one supplied Package's service, named by the `PackageId` and version a
`SuppliedPackage` already carries, so no Service Manager type appears in the Environment
Manager and the conformance suite sees no new edge. **The cheaper answer is still available**:
if the owner would rather the Environment Manager simply held a Service Manager edge, the
change is this contract, its implementation, and one entry in
`ModuleEdgeTests.PermittedEdges`. Recording it here is what makes that a decision they can
still take rather than one taken for them by whoever wrote the file.

<a id="cr-46"></a>

## CR-46 — answered: dependency order, and failure contained to what depends on it

**ANSWERED by the owner 2026-08-13, in three parts, and built the same day** — `StartOrder`
for (a) and (b)'s shared graph, `ServiceSweep` for the sweep both callers run,
`EnvironmentActivator` for the Environment's half and `ProjectStarter` for the Project's. CR-46 asked what activating an
Environment actually means — in what order its services start, what happens when one fails, and
whether the ones that started are undone. All three now have answers.

**(a) Order is derived, not declared.** Services start in topological order of the declared
dependencies `IDeclaredDependencySource` already reports — built for T-210 and in use for the
pre-approval dependency check. Ties, and Packages with no declared dependency either way, keep
the order of the Environment's own `Supplies` list. **`SuppliedPackage` gains no rank field**,
which was the alternative: a number a user would have to maintain, that would go stale the
moment a declaration changed, and that would let a user state an order the declarations
contradict. Deactivation is the reverse of the same order — a thing is stopped before what it
depends on is taken away from it.

**(b) A failure stops the failing service and everything that depends on it. Everything else
continues.** Not a rollback, and not a blind continue. When a service fails to start, its
dependency closure — the services that would have been started *after* it *because of* it — is
not attempted, and any of them already running is stopped. Services that do not depend on it
are neither skipped nor undone: they start, and they stay started. The two answers this
rejects each destroy something real. A full rollback throws away work that succeeded and is
correct, and does it at the moment the user least wants their machine churned. A blind continue
starts a Project's web server against a database that is not there, which is the exact failure
`EnvironmentValidator.Observe` was written to keep visible.

**(c) A partly activated Environment reports `Stopped`, and nothing new is needed to say so.**
This was checked against the code rather than assumed. `05`'s five states are closed —
`Invalid · Incomplete · Ready · Running · Stopped` — and `Running` means *every* service is
running while `Stopped` means *none* is, so a mixed outcome appears to fall between them. It
does not: `EnvironmentValidator.Observe` already decides that a partial observation reports
`Stopped`, deliberately and with the reasoning recorded beside it — *"the answer whose next
action (activate) is the right one"*. So (b) produces no state this model cannot name, and
activating again is both a meaningful and a correct next step: it retries what failed and
leaves what is already running alone.

**What this unblocks. ~~Until the code is written the refusal stands, because a recorded answer
is not a built one.~~ Corrected 2026-08-13 — the code was written the same day.**
`EnvironmentManagerModule.ActivateAsync` and `DeactivateAsync` no longer refuse, and
`environment.activation_unavailable` was **retired** rather than left unused: it meant "this
question is open", and a code that outlives its reason is one a user can still be shown. The
codes that replaced it name outcomes instead — a service that failed, one skipped because
what it depends on failed, and one stopped for the same reason (`17.4` and §13.2's rule that a
report says what happened). T-309 and T-308's Project half are built as workflows.

**What is not finished, stated because Working Rule 7 reads status from the code.** Slices 3.8
and 3.9 are Kind **C**, and `13` §5.3 rule 5 does not let a capability slice close until a
user can reach it in the running application. ~~The workflows, their stable codes and their
tests exist; the screens that reach them are being wired. Neither slice is complete, and
recording the workflow as "built" is not the same claim as recording the slice as done.~~
**Corrected the same day** — the screens were wired: Activate and Deactivate on the
Environments screen, and Start, Stop and Restart on the Projects screen reaching the module
rather than a placeholder. Both slices are complete and both board rows are ✅. The
distinction the struck text drew still stands and is the reason the marks moved second, not
first: recording a workflow as built is not recording a slice as done.

**One question this build raised rather than answered: CR-48**, below — whether a Project's
Stop should skip services another still-running Project shares. It is not a defect in CR-46's
answer; it is the question CR-24's cardinality makes unavoidable the first time two Projects
share an Environment, and it was raised rather than settled inside the work that found it.

<a id="net-11"></a>

## .NET 11 — the framework every project is built with

**In use since 2026-12-22, written down here on 2026-12-24.** All projects moved from .NET 10 to .NET 11 at once, because that is the SDK the
computer they are built on has. `global.json` names it. Nothing recorded the change when it was made, which Rule 15 asks for, so `10` and C10 went on
naming .NET 10 LTS. Both are corrected now.

- **They move together.** The application copies the service host and the elevated helper out of their own output folders, and the tests load all of
  them, so one project on another version breaks the build.
- **Two libraries went.** `Microsoft.Extensions.Logging.Abstractions` and `Microsoft.Extensions.DependencyInjection.Abstractions` are part of the
  framework now. The Core still depends on nothing.
- **Users need nothing.** The installer carries the framework with it.

**What it costs:** .NET 11 is not a long-term release, which is what `10` had asked for. Its support has to be followed, and the next version taken in time.

**Answered so far:** CR-1, CR-2, **CR-3**, CR-4 (+ revision 2), CR-5, CR-6, CR-7, CR-9,
CR-11, CR-12, CR-13 (+ revision 2), CR-14, CR-15, **CR-16**, CR-17, CR-18, CR-20, CR-22,
CR-23, CR-24, CR-25, CR-28, CR-29, CR-30, CR-32, **CR-33**, **CR-34**, **CR-35**,
**CR-36**, **CR-37**, **CR-39**, **CR-40**, **CR-41**, **CR-42**, **CR-43**, **CR-46**,
**CR-47** — thirty-seven of the forty-eight. The register below retains each request's
original wording — the answers
are recorded above it, and are not restated in the table, so that there is one place a
decision can be read and one place it can be changed. **A row that still reads as raised is
therefore not evidence a decision is open**; the answer above it is.

**The total moved from forty-six to forty-seven on 2026-08-13 without a new question being
asked.** CR-47 is the Session 0 service-host defect, raised 2026-08-02 under the number 43 in a
concurrent line of work and colliding with the CR-43 this register already held. Renumbering it
gave it the row it never had; the count grew because a request that always existed is now
counted, not because one was added.

**It moved again the same day, to forty-eight, and this time a question genuinely was
added.** CR-48 was raised while building CR-43's and CR-46's answers — the two are not the
same event, and they are separated here so the register does not read as though renumbering
and asking were the same kind of growth. The number 48 is used because 47 is taken by the
defect above.

The remaining eleven requests are open, except that **CR-33 and CR-41 are answered as
deferrals** — each has a recorded decision (Redis is not declared; Apache ships without a
pinned digest) and a named condition that would reopen it, which is why they are counted
answered above rather than left waiting on the owner. Of the eleven, **five block work** —
CR-8, CR-21, CR-26, CR-31 and CR-44 — and six block nothing: CR-10, CR-19, CR-27, CR-38,
CR-45 and CR-48.

**Corrected 2026-12-24: the two counts above are those of 2026-08-13.** Since then CR-26, CR-31 and CR-48 were answered, CR-33 and CR-41 were
answered again, and CR-49 to CR-110 were added. Open now are **CR-8** (only the Windows certificate), **CR-21** and **CR-44**, and five that block
nothing: CR-10, CR-19, CR-27, CR-38 and CR-45. The [index](#index-of-the-decisions) says how each decision stands.

**This section is the single register of open decisions for the whole project.**
It consolidates and supersedes the questions formerly numbered Q1–Q20 in
`docs/history/13-IMPLEMENTATION_PLAN.md`, which no longer maintains its own list; the `13`
column below is retained for traceability only. Section 20.3 restates the
Blocking column and never overrides it.

Four requests changed in this revision, and one former question was recovered:

| Change | Reason |
|---|---|
| **CR-13** raised to *Phase 1* | Elevation determines the application manifest and process model, which are Phase 1 artifacts (Section 20.3) |
| **CR-18** raised to *Phase 1* | Single-instance decides whether the operational store is opened exclusively, and Section 14.2 stage 9 makes a storage failure fatal |
| **CR-8** raised to *Phase 6* | `09`'s release criteria cannot be met without a defined deliverable; gate G13 fails until it is answered |
| **CR-22** created | `13` Q7 — the Phase 2 package source — was lost when this section absorbed that list. It was marked blocking there and is restored here |
| **CR-21, CR-23** created | Development Profiles has no owner; Rule 13's "safe recovery" has no mechanism. Both are gaps this document previously did not record |
| **CR-14, CR-17** raised to *Phase 2* | `13` named them as slice gates while this register called them non-blocking — a third list. Both genuinely gate a slice: removal semantics decide what removal touches, detection method decides what discovery reads |
| **CR-4** extended to *Phase 1* | Section 15.2's shutdown sequence is a Phase 1 artifact and its stage 4 is exactly this question. `13` slice 1.14 named CR-4 as a gate while this register listed it for Phase 3 only — the same third-list defect, one revision later |
| **CR-12** raised to *Phase 2* | `13` slice 2.4 (Operation History) named it while this register called it non-blocking. Every state-modifying slice from Phase 2 onward writes to that store, so the schema and retention cannot be settled afterwards |
| **CR-24** created | `05-ENVIRONMENT_SYSTEM.md` states both "One Project" and "Multiple Projects" for the same relationship. Neither this document nor `13` had noticed; the cardinality would otherwise be decided silently while answering CR-5 |

| # | Subject | Blocking | Maps to `13` |
|---|---|---|---|
| **CR-1** | **Package declaration format.** `10` names "Package Templates" and `03` excludes package implementation from its scope. No document defines what a declaration contains. This format is what makes Rule 3 and Rule 4 achievable together (Section 2.2), and it must serve install, update, repair, remove, discovery and diagnostics — not install alone. Should a dedicated specification be produced? May a user supply their own declarations? | Yes — Phase 2 | Q9 |
| **CR-2** | **Environment System ownership.** `05-ENVIRONMENT_SYSTEM.md` defines a complete subsystem; `02` lists no module that owns it; Rule 1 requires exactly one owner. Options: add an Environment module to `02`; assign the responsibilities to the Project Manager; or another disposition. Note also that two documents both carry the number **05**, which should be resolved so references are unambiguous. | Yes — Phase 3 | Q2 |
| **CR-3** | **Service control mechanism.** Are local services controlled as child processes owned by the application, or as registered Windows services? The two produce materially different designs for start, stop, status, crash detection and elevation. | Yes — Phase 3 | Q4 |
| **CR-4** | **Service lifetime on application exit.** If the application closes while a Project is running, are its services stopped, left running, or is the user asked? Rule 12 requires a defined answer; Section 15 cannot be completed without one. Blocking in **two** phases: the shutdown sequence is a Phase 1 artifact (Section 15.2, stage 4), and the Project-side behavior is Phase 3. | Yes — **Phase 1** and Phase 3 | Q5 |
| **CR-5** | **Authoritative store for Project and Package configuration.** `10` assigns them to neither SQLite nor JSON, while its own rules require exactly one authoritative location per datum and prohibit duplication. Sections 10 and 11 cannot be completed without this. | Yes — Phase 3 | Q3 |
| **CR-6** | **Definition of the Official Repository.** `06` names it without defining it. Is it each vendor's own source declared per package, a project-hosted index, or something else? This also determines what "trusted source" means for artifact verification (C38). | Yes — Phase 2 | Q6 |
| **CR-7** | **Scope of the Language setting.** `05-CONFIGURATION_SYSTEM.md` lists Language as an application setting, but no document specifies localization, supported languages, or right-to-left layout. If more than one language is required — Arabic in particular — RTL support is a structural decision for the presentation layer and must be settled before views are built, not after. | Yes — Phase 1 | Q8 |
| **CR-8** | **Distribution, installation and self-update.** `05-CONFIGURATION_SYSTEM.md` lists Update Preferences, implying the application updates itself, but no document specifies how the application is packaged, installed or updated. Three answers are needed together: what the deliverable is (installer, package, or build output), whether it is code-signed, and whether self-update is in Version 1 scope or the setting governs package updates only. `09`'s release criteria cannot be evaluated without them, and an unsigned deliverable is blocked by the operating system's reputation checks on a user's first run. | Yes — Phase 6 | Q20 |
| **CR-9** | **Automated test project.** `12` places unit and integration tests outside its scope, calling them implementation decisions. Is a test project authorized, and are test-only dependencies acceptable under `10`'s justification requirement? | Yes — Phase 1 | Q14 |
| <a id="cr-10"></a>**CR-10** | **Invalid declaration policy at startup.** Sections 11.5 and 14.2 assume an individual invalid Package Template is excluded and reported while the remaining catalog stays usable. Is that the intended behavior, or must an invalid declaration prevent startup? | No | new |
| **CR-11** | **Logging library approval.** `10` states logging technology is implementation-defined but requires structured logging and documented justification for every dependency. Is an external structured-logging library approved, or must logging be implemented without one? | Yes — Phase 1 | Q11 |
| **CR-12** | **Operation History versus the log.** `10` assigns Operation History and Diagnostics History to SQLite; `02` defines a Logging Manager; `11` requires recording operational events. Are these distinct by intent (queryable history plus diagnostic log), and what retention applies to the history data so it does not grow without bound? Blocking because the answer is the schema: every state-modifying slice from Phase 2 onward records into this store, and retention that is decided afterwards is a migration. | Yes — **Phase 2** | Q10 |
| **CR-13** | **Administrator privileges and the machine-modification boundary.** Does the application require elevation, and how far may it modify the machine? Installing to shared locations, registering services, binding privileged ports and modifying system files all require elevation; running elevated by default carries consequences `11` would weigh against, and every artifact retrieved from the network would then be handled with administrative privilege (Section 12.5). The answer determines the application manifest, the process model, install locations, and whether Section 2.1's single-process property survives. Answer alongside CR-16, which asks the same question from the Project-start side. | **Yes — Phase 1** | Q16 |
| **CR-14** | **Package removal semantics.** `03` requires that removal not affect unrelated Packages, but does not state whether removal deletes installed files, what happens to that Package's configuration, or what happens to Projects and Environments referencing it. `04` protects user project files explicitly; no equivalent statement exists for package data. The removal slice cannot be built without this: it decides what the operation touches and therefore what the restore point must capture. | Yes — Phase 2 | Q17 |
| **CR-15** | **Environment compatibility criterion.** `05-ENVIRONMENT_SYSTEM.md` permits multiple Projects to share an Environment "when compatible" without defining compatibility. | Yes — Phase 3 | Q18 |
| **CR-16** | **Meaning of "start required components".** `08` Workflow 4 requires starting the components a Project needs. Does this include writing or modifying web server configuration for the project, and does it include modifying system-level host name resolution? Both are common expectations for this product category; neither appears in `00`–`12`; Rule 10 forbids adding them on assumption. | Yes — Phase 3 | Q19 |
| **CR-17** | **Existing-installation detection method.** `03` requires detecting supported tools already installed on the operating system. How far should detection go — declared well-known locations, the system search path, the Windows registry, or a combination? Each has different false-positive characteristics, and `11`'s security requirements constrain what may be executed to probe a candidate. The answer also shapes the declaration format (CR-1), because whatever detection reads must be declarable. | Yes — Phase 2 | Q15 |
| **CR-18** | **Single instance.** May multiple instances run simultaneously? Two instances sharing one operational store and controlling the same services has direct consequences for Rule 12, C21, C22 and C30. This is a startup-behavior decision, not a preference: Section 14.2 stage 9 opens the operational store and declares failure there fatal, so whether that open is exclusive must be settled before the startup sequence is built. | **Yes — Phase 1** | Q13 |
| <a id="cr-19"></a>**CR-19** | **Data-access approach.** Is a lightweight mapping library over the storage provider acceptable if the query surface grows, or must Version 1 use the provider alone? (`10` permits NuGet with justification; Rule 8 prefers the simplest sufficient approach.) | No | Q12 |
| **CR-20** | **Platform toolchain confirmation.** `10` mandates .NET 10 LTS and mentions "Visual Studio 2022/2026". Which is the target development environment, and is the required SDK available? | Yes — Phase 1 | Q1 |
| <a id="cr-21"></a>**CR-21** | **Development Profiles — owner and definition.** `01-PRODUCT_VISION.md` lists Development Profiles in the Version 1 capability set and `10` assigns their storage to JSON, but no document defines what a profile *is*, no module in Section 6 owns it, and no phase in `09` schedules it. It is the only Version 1 capability with neither an owner nor a question. Either define it and assign an owner, or remove it from `01` by a recorded decision (Rule 15). Leaving it as it stands guarantees that `09`'s release criterion "all specification documents are implemented" fails at Phase 6. | Yes — Phase 3 | new |
| **CR-22** | **Package source during Phase 2.** `09` places Package Management (Phase 2) before Repository (Phase 4), but installation needs a source. Is it correct to implement a minimal retrieval path in Phase 2 behind the same Core contract that Phase 4 completes, and if not, what source does Phase 2 use? Without an answer, Phase 2 either cannot demonstrate an installation or grows half a Repository Manager. | Yes — Phase 2 | Q7 (restored) |
| **CR-24** | **Environment-to-Project cardinality.** `05-ENVIRONMENT_SYSTEM.md` contradicts itself: under Environment Components an Environment may reference "One Project", while under Environment Assignment "Multiple Projects may reference the same Environment when compatible". This document and `13` both reproduce only the second sentence. The two readings produce different storage shapes — one-to-one or many-to-one — and choosing one while answering CR-5 would settle a specification conflict by implementation, which C36 and C34 prohibit. CR-15 asks for the compatibility *criterion*, not the cardinality; this is the separate question. | Yes — Phase 3 | new |
| **CR-23** | **Restore-point policy.** Rule 13 requires safe recovery and `07` requires the environment to be "preserved as safely as possible" on failure, but no document states what is captured before a modifying operation, or for which operations. Which classes require a restore point — repair only, or also installation, update and removal? What is captured — configuration files, service configured state, installed layout? How long is it retained, and does a failed restore escalate to a reported fatal condition? Until this is answered, C43 has a requirement and no mechanism. | Yes — Phase 2 | new |
| **CR-25** | **Whether an update carries the previous configuration forward.** An update installs into a *new* versioned root (`17` §4.4), and CR-5 places a Package's configuration inside its root. So a user who changed a port and then updates gets a new installation initialized from declared defaults, and their change does not follow. Both answers are defensible — carrying it forward preserves the user's work but may carry a setting the new version rejects; not carrying it forward is predictable but silently discards a deliberate change. Raised while answering CR-5 rather than settled inside it, because deciding an update's semantics inside a storage answer is how a decision gets made without anyone reviewing it. | Yes — Phase 2 (update slice) | new |
| **CR-26** | **Project type identification — the identifying structure, and the catalog of types.** **ANSWERED by the owner 2026-12-23: build it**, with the catalog in `Content/ProjectTypes.json`. See below | No — answered | — |
| **CR-29** | **Two facts an operation plan asks for that no layer can establish.** Found while building the operations screen, and raised rather than filled with an empty value in silence. **(a) Dependants.** `RemovalPlanRequest.Dependants` — the installed Packages that require the one being removed — is documented as a fact "the Version Manager answers", and `IVersionManager` has no member that answers it: `VerifyDependenciesAsync` only verifies requirements a caller already holds, and only L2 may read the declarations that state them. **Nothing in this solution has ever populated it.** CR-14 rule 5 says dependants are named and never used to block, so the screen does not block; it states the gap *before* consent, under `removal.dependants_unknown`. The gap is that a user is being asked to approve a removal while this application is unable to say what it breaks — which is precisely the sentence CR-14 rule 5 exists to guarantee. **(b) Supplied values and the data directory.** A Package may declare `{port}` or `{dataDir}`; the screen has nowhere for a developer to state either, no contract it may reach reports that a Package needs one, and `IAppPaths` has no package-data location while no layer may compose a path. So installs pass neither, and a Package needing either fails closed inside the operation rather than being refused with an explanation. Needed: a member answering which installed Packages require a given one; and either a planner that reports which placeholders an operation requires, or a package-data location on `IAppPaths` — or both. | Yes — before an installation can succeed | new |
| **CR-28** | **Does repairing a Package retrieve its artifact?** `php.json` and `mariadb.json` both declare `extractArchive` under `repair`, and `RepairWorkflow` retrieves nothing — so resolution reports `StepArtifactMissing` and **the repair is refused before approval and before a restore point**. `17` §3.5 and `13` slice 2.13 do not settle it. Three answers are needed together, and each produces a different operation: does a repair retrieve at all; may it use the local cache rather than the network; and is the download something the user approves *inside* the repair, given that `07` requires a repair to be approved and CR-23 requires it to be protected by a restore point? A repair that silently downloaded would be an operation the user consented to under a different description. **Refused rather than invented**, with a stable code and a test. Blocking for the repair path of any Package whose declared repair acts on its artifact — which is two of the three shipped ones. | Yes — repair path | new |
| **CR-36** | **A privileged service running an image out of a directory the user can write.** Raised 2026-08-01 while building T-308, and raised rather than settled inside it. CR-3 registers a Windows service, CR-34 registers one generic host image, CR-5 puts the data directory under the user's profile and CR-13 puts the install root there too — so the image a `LocalSystem` service runs is in a directory its own user can replace, which is a local elevation of privilege at the next start or the next boot. None of the obvious mitigations is free: the two low-privilege built-in accounts cannot read the data directory, a named account needs a password this application will not handle, and moving the root under `C:\Program Files` reopens CR-13. Shipped meanwhile with `localSystem` and the exposure recorded. Recommended: have the elevated helper tighten the access control on the installed root at registration, which changes neither CR-5 nor CR-13. | No — but before anything ships to someone who did not write it | new |
| **CR-39** | **A supplied value nothing can offer.** CR-35 said the binding between a web server and a runtime is a rendered configuration file, and that the address it points at "is a supplied value like any other — the Package Configuration screen must be able to offer it". Task #17 built the first half and could not build the second. `17` §3.5 rule 3 now carries `{documentRoot}` and `{runtimeAddress}`, so nothing is hard-coded and an unanswered value is refused before approval (CR-29b) — but **no contract in this solution can answer "where is package X installed"** for a *different* package than the one being operated on. `IVersionManager` reports installations, and only the Package Definition layer may read the declaration that would say which one is meant; the screen has no way to turn either into a proposed default. So the developer types a path or an address that this application already knows, which is the shape of defect Rule 12 exists for: the application holding a fact and asking the user for it anyway. Needed: either a member that answers an installed Package's root for a stated identifier, or a decision that a cross-package value is typed by hand and the screen says so. Not blocking — the field works and the refusal is honest. | No | new |
| **CR-40** | **The binding points at a process no declaration starts.** Both web servers hand dynamic requests to a gateway listener over FastCGI, and nothing in this catalog can define a service for it: `17` §3.5 rule 1 confines `defineService` to an executable inside the **declaring** Package's own installed root, so a web server cannot register a service for a runtime it does not contain, and the runtime's own declaration defines no service at all. The result is a web server that installs, configures, registers and starts — and answers 502 on the first dynamic page, with nothing on screen connecting that to a process the developer was never told to run. Three ways out, and none is free: have the runtime's declaration define its own gateway service, which means it needs its own port and the two Packages must then agree on one value that no contract relates; relax rule 1 to permit naming another Package's root, which is the rule that keeps a declaration from being an arbitrary launcher; or say so on screen and let the developer start it. **Recommended: the third for now, the first as the real answer** — but the first depends on CR-39, because "the two must agree on a value" is exactly the cross-package fact nothing can offer. Raised rather than settled inside the work that found it. | Yes — before either web server is usable for PHP | new |
| **CR-41** | **A catalog entry whose only available trust root is one person.** The Apache Software Foundation ships **no Windows binaries** — verified 2026-08-01, `downloads.apache.org/httpd/binaries/` holds none and the project points at third-party distributors instead. So unlike every other entry in this catalog there is no vendor location to declare, and `apache.json` declares Apache Lounge, which is where Windows builds of this server actually come from. Apache Lounge **does** publish SHA-256 and SHA-512 beside each archive in exactly the form §12.6 already accepts, so the entry is one line from being publishable — and it was deliberately left a placeholder, because publishing it makes the trust root for a network-facing server one named individual with no stated support policy. That is a product decision in CR-31's and CR-33's class, not one for whoever writes the file. Three ways out: accept Apache Lounge and record why; find or require a distributor with an organisational security process; or leave Apache declarable and uninstallable and say so on screen. **Shipped meanwhile as the third**: it appears in the catalog, configures correctly, declares its service and refuses to install with `repository.integrity_entry_placeholder`. | No — but Apache cannot be installed until it is answered | new |
| **CR-42** | **A service whose tool is configured by an environment variable, which `defineService` cannot carry.** Raised 2026-08-02 while building CR-40's answer, and raised rather than settled inside it. The gateway process PHP now declares decides **how many requests one process serves before it exits** from an environment variable — PHP's own IIS instructions set it explicitly rather than relying on whatever the built-in value is, and no `.ini` directive substitutes for it (verified against `ini.core`, which documents two `fastcgi.*` directives and no request count). `defineService` carries an executable, arguments, a readiness probe and CR-34's four registration fields, and **nothing in `17` can express an environment variable for a service**; the generic host passes on its own environment and no declaration reaches it. What a user would meet is a listener that stops on its own after some number of requests, the host following its child out, and a service reported `Stopped` with `service.terminated_unexpectedly` beside it — correct, and pointing at nothing they can act on. Three ways out: add an `environment` map to `defineService`, which is a `17` change reviewed as an architecture change on the seventh-step-kind terms; teach the generic host to accept declared variables as arguments, which puts the same field in a different file and buys nothing; or establish what the built-in value is on the builds this catalog actually ships and decide it is acceptable — the only one that costs nothing and the one nobody has done, because it needs a machine with the tool installed rather than a document. **Not blocking**: before CR-40 there was no service at all, so nothing here is a regression. | No — but before a developer is asked to rely on it for a working day | new |
| **CR-43** | **Which module resolves a Project's supplied Packages into startable services.** Raised 2026-08-06 while closing the gap `14` §6.10 recorded for T-304 — CR-24's answer, plus `ProjectEnvironmentAssigner`, now stores which Environment a Project needs, and raised rather than assumed is what that reference does not yet buy: T-308's Project half, starting the Project's required components. Starting one of an Environment's supplied Packages needs its `InstallationRecord` (the Version Manager) and its resolved configuration values (the Configuration Manager) to build the `ServiceSubject` that `IServiceOperations.StartAsync` already accepts — `ServicesViewModel.ReadSubjectsAsync` proves the shape works today, from the presentation layer, where both edges are already reachable. §6.11 grants the Project Manager none of that: only the Package Manager, the Service Manager, and now the Environment Manager. Three ways out, and none is free: grant the Project Manager two more edges, which is the module `02` scoped to the fewest connections in the graph gaining the most; grow the Package Manager a member that resolves both facts at once, so the existing edge suffices — the shape T-307's own `StatusAsync` edge already takes, one question rather than a workflow; or add a new outward capability contract at Category A, belonging to no module, the shape `IDeclaredServiceSource` already uses to cross exactly this kind of boundary without a module edge at all. **Recommended: the third** — fewest edges, and it reuses a pattern this application already trusts — but it is the owner's call, not this session's. | Yes — Phase 3 (slice 3.8, Project half) | new |
| <a id="cr-44"></a>**CR-44** | **Health Manager has no edge into the Project Manager, so Missing Project Dependency can never run.** Raised 2026-08-09 while building T-501's fifth category. `07`'s five diagnostic categories include a Project referencing a Package it does not have; §6.7/§13.1 rule 5 name the Health Manager's edges as exactly Configuration Manager, Service Manager and Package Manager, and `ModuleEdgeTests.PermittedEdges["HealthManager"]` encodes the same three — Project Manager is not among them, in the diagram or in the test. **The data this category needs now exists and did not before**: Wave 3 built `IProjectOperations.VerifyRequirementsAsync`, returning a `ProjectRequirementReport` naming exactly the unmet Package requirements a Project has. Unlike Unavailable Service — whose edge into the Service Manager was already granted by `02`/`14` and only needed drawing, closed the same day this CR was raised — this one is a genuine gap: no edge licenses the Health Manager to ask the Project Manager anything, so wiring it would be Working Rule 2's forbidden workaround, not a code task. **Recommended:** grant a narrow, read-only query edge, Health Manager → Project Manager, the same shape as the Service Manager one — a rule that calls `VerifyRequirementsAsync` per registered Project and nothing else, consistent with `14` §13.1 rule 1 (a rule never modifies). Until answered, the category is honestly reported `NotAssessed` with `ProblemCodes.DiagnosticProjectSystemUnavailable`, which is a stale reason code left over from before Projects existed and should be renamed if this CR is answered rather than reused for a condition it no longer describes. | Yes — Phase 5 (slice 5.1, one category) | new |
| <a id="cr-45"></a>**CR-45** | **A discovered installation cannot be registered — `InstallationRecord` asks for facts discovery cannot honestly answer.** Raised 2026-08-09 while building T-208's Discover command. CR-17 answers *how* an existing installation is found; this is the question CR-17 left open — what happens to that answer. Today `DiscoverAsync` reports a `DiscoveredInstallation` (`Root`, `ExecutablePath`, `Source`, `Version?`) to the screen and nothing more: `DiscoverAsync` is read-only by design (`14`'s own remark on `RunAsync`'s `refreshAfter: false` — "discovery never mutates the machine"), and no workflow carries its answer into `IInstalledPackageStore.AddAsync`, so a Package this application finds already on the machine is found again on every subsequent load rather than becoming one this application knows it has. **The gap is not merely a missing method call.** `InstallationRecord` requires `DeclarationRevision` (the declaration in force when the install ran), `InstalledAt`, and `CreatedPaths` — "what removal deletes," per the record's own doc comment — and a pre-existing installation this application did not perform has none of the three: no revision was in force *for this application's install*, no install time is known, and which paths a foreign installer created is not discoverable by a probe that only confirms a version. Inventing values for any of them (an empty `CreatedPaths`, today's declaration revision, discovery time as `InstalledAt`) would be exactly the silent misrepresentation `InstallationRecord`'s doc comment warns against — a later repair or removal would act as though this application had created what it never touched, breaking Rule 16 and C26 on the first Package a user discovers rather than installs. **Two ways out, and neither is a small addition to the current type:** register a discovered installation as its own record shape — same identity fields, `CreatedPaths` absent or explicitly unknown, removal and repair refusing rather than guessing against it — or leave discovery as a pure answer with no registration at all, and require a user who wants this application to manage a found tool to run Repair (or Install) over it deliberately, which already carries a real `InstallationRecord`. **Recommended: the second** — it costs nothing new, and asking removal/repair to branch on a partial record is the kind of special case Rule 8 already argues against — but it is a product answer (does "discover" mean "adopt"), not this session's to assume. **Not blocking**: Discover is complete and honest as a query; nothing above is a regression. | No | new |
| **CR-46** | **What activating an Environment actually means — order, failure, and whether a partial start is undone.** Raised 2026-08-13 while auditing Wave 3's remaining rows, and raised because the refusal it explains had been pointing at an answered request for twelve days. `IEnvironmentOperations.ActivateAsync` and `DeactivateAsync` refuse with `environment.activation_unavailable`, and the board still recorded the reason as **CR-3** — "CR-3 decides what a service is". CR-3 was answered 2026-08-01: a service is a registered Windows service, the Service Manager exists, and `IServiceOperations.StartAsync` starts one. **The refusal is still correct and the stated reason is not.** What no document settles is that an Environment supplies *several* Packages (`DevelopmentEnvironment.Supplies`), so activation is not one start but an ordered several, and three things are unstated: **the order** — a runtime's gateway before the web server that forwards to it is not the same as the reverse, and `SuppliedPackage` carries no rank and no declared dependency between the members of one Environment; **the failure semantics** — what an activation reports when the third of four services fails, given that `05`'s five states are closed and none of them says "partly running"; and **whether a partial start is rolled back** — stopping the two that came up is defensible and so is leaving them, but silently choosing either makes it this application's answer rather than the owner's, in the module least able to report what it did. **This is not CR-43 in different words.** CR-43 asks *which module may obtain* the `InstallationRecord` and resolved configuration a `ServiceSubject` needs; this asks *what the workflow does with them once it has them* — answering CR-43 alone leaves activation a loop with no stated order and no failure story, which is exactly the shape Rule 10 calls "added on assumption". Both must be answered before T-309 or T-308's Project half can be built, and they can be answered independently. **Shipped meanwhile as an honest refusal** with a stable code and a test, the shape the operation pipeline used for update, repair and remove while CR-23 was open; the contract's own remarks already carry this reasoning, so what this CR adds is the number that reasoning never had. | Yes — Phase 3 (slices 3.8 and 3.9) | new |
| **CR-47** | **The service host never starts on a real machine: `AllocConsole` hangs in Session 0.** Found 2026-08-02 by the first real service registration and start ever attempted on an actual machine, not by review — and **raised then under the number 43**, colliding with the CR-43 this register already held; renumbered 2026-08-13, which is why this row is new while the request is not. A throwaway service registered cleanly through the elevated helper and appeared in `services.msc` exactly as declared, and **failed to start on every attempt**, with the Service Control Manager's own event 7009 — *"A timeout was reached (30000 milliseconds) while waiting for the … service to connect"* — preceded by no crash event and followed by nothing in the Application log, though the host writes there. `AllocConsole()` runs inside the hosted service's `StartAsync` so the CTRL_BREAK stop relay has a console to attach to; .NET's generic host does not report `SERVICE_RUNNING` until every `StartAsync` returns; and Session 0, where every Windows service runs, has no interactive window station, so the call can block indefinitely rather than fail cleanly. **No registered service could start at all, on any machine, for any tool** — it blocked every consequence of CR-3, CR-34, CR-36, CR-37, CR-40 and CR-42 that depends on a service actually running. Two ways out, both compatible with CR-34's "no per-tool variation": move console allocation off the startup-blocking path and degrade the stop relay to the CR-37 Job Object's termination when no console can be had; or replace the relay's dependence on a real console entirely, at the cost of it no longer being tool-agnostic by construction. **Recommended: the first.** | Yes — every service start, on every machine | new |
| **CR-48** | **A Project's Stop leaves the services another running Project needs.** Raised 2026-08-13. **ANSWERED by the owner 2026-12-23 and built** | No — answered | — |
| **CR-49** | **Which account services run under.** The user's PHP ran as `LocalSystem`. **ANSWERED by the owner 2026-12-22: the user's own account**, supervised by the same host. Supersedes CR-3 | No — answered | — |
| **CR-50** | **Local addresses.** **ANSWERED by the owner 2026-12-22: `.localhost` first, `.test` second** as an elevated choice | No — answered | — |
| **CR-51** | **Local Sites and Local HTTPS in Version 1.** **ANSWERED by the owner 2026-12-22: yes**; `01` and `09` amended to 1.1, R6 narrowed | No — answered | — |
| **CR-52** | **Self-update from GitHub releases.** **ANSWERED by the owner 2026-12-23: yes**, with the publisher's own signature on every installer | No — answered | — |
| **CR-53** | **One site per Project.** Carries out CR-50 and CR-51. **BUILT 2026-12-23** | No | — |
| **CR-54** | **New versions come from each Package's own provider.** The owner's instruction. Verified against what the provider publishes at the time; MySQL by its signature. **BUILT 2026-12-23** | No | — |
| **CR-55** | **Ports 80 and 443, and local HTTPS.** Carries out CR-51. **BUILT 2026-12-23** | No | — |
| **CR-56** | **PostgreSQL, phpMyAdmin and Adminer.** The owner's instruction. **BUILT 2026-12-23** | No | — |
| **CR-57** | **A Project is given its Environment from what is installed.** **ANSWERED by the owner 2026-12-23 and built** | No — answered | — |
| **CR-58** | **A terminal with the Project's own tools.** **BUILT 2026-12-23** on the owner's instruction | No | — |
| **CR-60** | **The runtime version is chosen on the Project.** **BUILT 2026-12-23** | No | — |
| **CR-61** | **A service is controlled on its own row, on Home too.** **ANSWERED by the owner 2026-12-23 and built** | No — answered | — |
| **CR-65** | **A new Laravel or WordPress project in one step.** The owner's instruction. **BUILT 2026-12-23** | No | — |
| **CR-66** | **Databases are backed up on a schedule and restored.** The owner's instruction. **BUILT 2026-12-23** | No | — |
| **CR-67** | **Sites and databases are brought over from XAMPP and Laragon.** The owner's instruction. **BUILT 2026-12-23** | No | — |
| **CR-68** | **What would fix a failure is a button beside it.** The owner's instruction. **BUILT 2026-12-23** | No | — |
| **CR-69** | **One file describes what a Project runs on.** The owner's instruction. **BUILT 2026-12-23** | No | — |
| **CR-70** | **Projects also answer at .test.** The owner's instruction. **BUILT 2026-12-23** | No | — |
| **CR-71** | **MongoDB, and Garnet for what uses Redis.** The owner's instruction. **BUILT 2026-12-23** | No | — |
| **CR-72** | **What pages show with dump() is read in DevServer.** The owner's instruction. **BUILT 2026-12-23** | No | — |
| **CR-73** | **A Project's site can be opened to others for a while.** The owner's instruction. **BUILT 2026-12-23** | No | — |
| **CR-74** | **AI tools can look after the Projects.** The owner's instruction. **BUILT 2026-12-23** | No | — |
| **CR-75** | **Projects first, updates within a line, and a list that can be scanned.** The owner's instruction. **BUILT 2026-12-23** | No | — |
| **CR-76** | **PHP 7.4, 8.0 and 8.1 for old projects.** The owner's instruction. **BUILT 2026-12-23** | No | — |
| **CR-77** | **A Node.js version per Project.** The owner's instruction. **BUILT 2026-12-23** | No | — |
| **CR-78** | **Commands that run with a Project.** The owner's instruction. **BUILT 2026-12-23** | No | — |
| **CR-79** | **Node.js and other programs have an address.** The owner's instruction. **BUILT 2026-12-23** | No | — |
| **CR-80** | **Laravel for Rust.** The owner's instruction. **BUILT 2026-12-23** | No | — |
| **CR-81** | **Search, file storage, and the command line of WordPress.** The owner's instruction. **BUILT 2026-12-23** | No | — |
| **CR-82** | **Active services are the active ones.** The owner's instruction. **BUILT 2026-12-23** | No | — |
| **CR-83** | **One card for each application, whatever versions it has.** The owner's instruction. **BUILT 2026-12-23** | No | — |
| **CR-84** | **A key of its own for a server every web page can reach.** The owner's instruction. **BUILT 2026-12-23** | No | — |
| **CR-85** | **Everything that is downloaded, on one page.** The owner's instruction. **BUILT 2026-12-23** | No | — |
| **CR-86** | **What is on the computer already, and a tray icon that answers.** The owner's instruction. **BUILT 2026-12-23** | No | — |
| **CR-87** | **What is running is seen everywhere, and a download can be paused.** The owner's instruction. **BUILT 2026-12-24** | No | — |
| **CR-88** | **A project that is being made says so, and the Projects page shows one thing at a time.** The owner's instruction. **BUILT 2026-12-24** | No | — |
| **CR-89** | **A web server answers only names it knows, and a project is removed with one question.** The owner's instruction ("fix every thing"). **BUILT 2026-12-24** | No | — |
| **CR-90** | **Stop ends the work, and never what puts it right.** The owner's instruction ("fix every thing"). **BUILT 2026-12-24** | No | — |
| **CR-91** | **DevServer does not close in the middle of its work.** The owner's instruction ("fix every thing"). **BUILT 2026-12-24** | No | — |
| **CR-92** | **A database keeps its character set, an import says what is missing, and every push is tested.** The owner's instruction ("fix every thing"). **BUILT 2026-12-24** | No | — |
| **CR-93** | **One answer to what is installed, and a setting that says what it is.** The owner's instruction ("fix every thing"). **BUILT 2026-12-24** | No | — |
| **CR-94** | **A server keeps to its own files, Stop means stopped, and a report for who helps.** The owner's instruction ("fix every thing"). **BUILT 2026-12-24** | No | — |
| **CR-95** | **What a user reads first is tested, and a server speaks for itself.** The owner's instruction ("fix every thing"). **BUILT 2026-12-24** | No | — |
| **CR-96** | **A project from a repository says what it lacks, and its own log is read.** The owner's instruction ("fix every thing"). **BUILT 2026-12-24** | No | — |
| **CR-97** | **After a start the site is asked whether it answers.** The owner's instruction ("fix every thing"). **BUILT 2026-12-24** | No | — |
| **CR-98** | **Databases are made, brought in, taken out and deleted on their page.** The owner's instruction ("fix every thing"). **BUILT 2026-12-24** | No | — |
| **CR-99** | **The menu has six entries, and Projects is the first.** The owner's instruction ("fix every thing"). **BUILT 2026-12-24** | No | — |
| **CR-100** | **One question for everything that is installed together.** The owner's instruction ("fix every thing"). **BUILT 2026-12-24** | No | — |
| **CR-101** | **A folder is enough to open a project.** The owner's instruction ("fix every thing"). **BUILT 2026-12-24** | No | — |
| **CR-102** | **DevServer can live beside the clock.** The owner's instruction ("fix every thing"). **BUILT 2026-12-24** | No | — |
| **CR-103** | **Going back to an earlier version loses nothing, and two processes take turns.** The owner's instruction ("fix every thing"). **BUILT 2026-12-24** | No | — |
| **CR-104** | **Home is the dashboard again, and Packages, Services and Downloads have entries of their own.** The owner's instruction. **BUILT 2026-12-25** | No | — |
| **CR-105** | **The version, a look for updates when asked, and starting with Windows are in Settings.** The owner's instruction. **BUILT 2026-12-25** | No | — |
| **CR-106** | **The Downloads page shows the files that stayed, and removes the unused ones.** The owner's instruction. **BUILT 2026-12-25** | No | — |
| **CR-107** | **A server that somebody else installed is used, and never installed, repaired or removed.** The owner's instruction, for SQL Server. **BUILT 2026-12-25** | No | — |
| **CR-108** | **The databases of a server with damaged files are read into new files.** The owner's instruction, for MySQL and MariaDB. **BUILT 2026-12-25** | No | — |
| **CR-109** | **The user says how a database server is signed in to, and adds servers of their own.** The owner's instruction. **BUILT 2026-12-25** | No | — |
| **CR-110** | **The databases of MongoDB are listed, backed up, restored, moved and deleted.** The owner's instruction. **BUILT 2026-12-25** | No | — |
| **CR-64** | **Mailpit: the mail a site sends stays on this computer.** The owner's instruction. **BUILT 2026-12-23** | No | — |
| **CR-62** | **PHP's extensions and Xdebug are switches.** The owner's instruction. **BUILT 2026-12-23** | No | — |
| **CR-63** | **One page for the logs.** The owner's instruction. **BUILT 2026-12-23** | No | — |
| **CR-59** | **The details of a Package, and settings that take effect.** The owner's instruction. **BUILT 2026-12-23** | No | — |
| <a id="cr-27"></a>**CR-27** | **Whether the Local Cache Repository's directory is relocatable by the user.** CR-6 defines the Local Cache Repository as "the application's own download directory" — singular, and the application's — while the Repository Definitions format carries a per-repository `directory` that a user edits by hand, and `06` puts repository storage implementation out of scope. The two cannot both be taken at face value. If the directory is configurable then "the cache" is not one place: several `LocalCache` definitions may each name a different one, and nothing in the approved documents says which of them a *download* is written into — which the single `IArtifactCache` registration and §12.6's "one type decides the layout" both assume has an answer. If it is not configurable, the field exists only to state where artifacts are kept, and any other value is a configuration error. **Version 1 takes the second reading and reports the first**: a `LocalCache` definition naming any other folder is refused with `repository_definitions.cache_directory_unsupported`, because the previous behaviour — accepting the value and never reading it — was a setting the application honoured silently in the negative (§17.4 rule 1, Rule 12). What is needed is the product decision: may a user relocate the cache, and if so, which of several named directories receives a download. Not blocking: the reporting behaviour is complete and the default configuration is unaffected. | No | new |

---

# 22. Approval

**Status: revision 1.2 — corrected, awaiting re-approval.**

> **The gates and phases below are as they stood on 2026-07-31.** The requests they call open are answered, except CR-8 and CR-21, and the checks
> of G14 run with the tests. See the [index](#index-of-the-decisions).

Phase 1 was implemented against revision 1.0 on 2026-07-31. Revision 1.1
corrected the defects that implementation and review exposed. Revision 1.2
corrects the defects revision 1.1 introduced. Sections 1–20 stand as approved
**as corrected here**; the corrections are listed below so that re-approval is a
decision about specific changes rather than about a document of unstated
difference.

**What changed in revision 1.2**

| Section | Correction |
|---|---|
| 22 | **Blocking is per slice, not per phase.** Rev 1.1's wording froze all six phases at once — including Phase 1, already built — because every phase carried an open request after CR-13, CR-18 and CR-8 were raised |
| 22 | **G1 and G14 corrected from Pass to Fails.** G1 was declared passing while Section 20.2 listed two unowned responsibilities; G14 was declared passing while its checks did not exist in the test project |
| 6.14 | **New.** Module identity in code — one namespace per module, contracts by position. Without it, C6 and C7 were not computable, so "enforced by executable tests" was an enforcement claim with no mechanism |
| 20 preamble | Validation is mixed — reviewed, executed and decided — not "review only, since no code exists" |
| 20.3 | Phases 4 and 5 have no blocking requests of their own; rev 1.1 listed CR-6 and CR-23 there while Section 21 assigns both to Phase 2 |
| 21 | CR-14 and CR-17 raised to blocking for Phase 2, resolving a third register that `13`'s slice gates had created |
| 7.2 rule 12, C48 | **New.** CR-7 was answered and produced no architectural rule; layout direction and culture now have one |
| 11.2, 3.1, 17.3 | Remnants of CR-7 and CR-9 that still read as open although Section 21 records both answered |
| 4.6, 6 preamble, 16.1 | Broken cross-references: 6.6→6.11, 6.10→6.12, startup stage 3→4 |
| 6.13 | Restore points moved out of interaction contracts — nobody is asked anything |
| C39 | Given a mechanism, like C43–C45 |

**Editorial pass closing revision 1.2** (applied before approval, after the third
review):

| Section | Correction |
|---|---|
| 6.14 | Rules 3a, 3b and 5a added. Without them the convention was **not sufficient to write the checks it promised**: the domain vocabulary had no home, so a Service Manager contract mentioning a Package would have raised a false module-edge violation; L5 and L6 had no namespaces, so a ViewModel opening a dialog passed every check; and "published by position" was satisfiable by promoting a type one level |
| 3.6, 5.6 | The tool-name scan covers `DevServer.Packages` as well as the Core. Section 5.6 claimed the check existed there; it did not |
| 21, 20.3 | CR-4 extended to Phase 1, CR-12 raised to Phase 2 — closing two slice gates that sat outside the register, the same defect this revision had corrected elsewhere. **CR-24** created |
| 22 | Phase closure now also requires every slice complete and G14 passing. Without it Phase 1 could close on its exit condition alone, with the conformance checks unbuilt, carrying every later phase under the review-only exception |
| 22 | The Phase 1 statement now names all three open gates and the three slices they hold, and says plainly that 1.5 and 1.9 are unblocked |

**What changed in revision 1.1**

| Section | Correction |
|---|---|
| 2.1 | The single-process property is stated as a consequence of the requirements, not a constraint that pre-decides CR-13 |
| 2.2 | The "data addition, not a code change" claim is marked unproven, with the two admissible outcomes and a demonstration required before CR-1 is closed |
| 5.1 | Layer numbering is a naming convention; the per-layer allowed/forbidden lists are the dependency rule. C9 refers to those, never to the numbering |
| 5.5, 6.12, 7.2, 8.2, 13.3 | The repair-approval contract moves from L5 to L3. In L5 it was unreachable by its only consumer and forced the destructive path to be the unverifiable one |
| 3.6, 20.1, 20.4 | Structural constraints are enforced by executable checks, not by review. New gate G14 |
| 6.10 | Environment work is scheduled even though its owner is undetermined; the five operations and five states are stated |
| 6.13 | **New.** The published contract surface is enumerated, so C7 and G1 are checkable |
| 7.2 | Display scaling is separated from theming; design tokens do not produce DPI correctness |
| 10.4 | Bounded exception to "reference, never copy": an operation records what it actually did |
| 12.5 | **New.** The artifact trust chain — transport, provenance of the integrity reference, verification before extraction |
| 14.3 | Stage order is corrected in this document first; nothing is corrected only in a code comment |
| 19.3, 19.5 | New constraints C43–C47: restore points, transport, integrity provenance, machine-modification boundary, no executable content in declarations |
| 20.1 | New gates G13 (deliverability) and G14 (enforcement) |
| 20.3 | Restated as derived from Section 21 rather than maintained independently; four omitted blocking requests restored |
| 21 | CR-13 and CR-18 raised to Phase 1; CR-8 raised to Phase 6; CR-21, CR-22 and CR-23 added; CR-22 restores a blocking question lost in consolidation |

**Gate status**

| Gate | Status | Why |
|---|---|---|
| G1 — Specification traceability | **Fails** | G1 passes only when no requirement is unowned, and Section 20.2 records two: the Environment responsibilities (CR-2) and Development Profiles (CR-21). Revision 1.1 marked this gate passing while its own matrix contradicted it |
| G6 — Single ownership | **Fails** | Same two responsibilities. G1 and G6 fail together and are answered together |
| G7 — Storage policy | **Fails** | Project and Package configuration have no authoritative store (CR-5) |
| G12 — Clarification closure | **Fails for Phase 1** | CR-13 and CR-18 are blocking for Phase 1 and open. Evaluated per phase, and within a phase per slice |
| G13 — Deliverability | **Fails** | The work item exists (`13` slices 6.4–6.6), but what it produces — deliverable form, signing, self-update — is CR-8 and open |
| G14 — Enforcement | **Fails** | The mechanism now exists on paper (Section 6.14 makes module edges computable) but not in the build. `DevServer.Tests` currently checks project references and Core tool names only — nothing for module edges or layer rules. The gate passes when `13` slice 1.5 is complete and its checks run |
| G2–G5, G8–G11 | Pass as corrected | |

Revision 1.1 declared G1 and G14 passing. Both were wrong in the same way: a
gate was marked closed on the strength of a mechanism that had been *described*
rather than built. G1's own matrix listed the unowned responsibilities two pages
earlier, and G14's checks did not exist in the test project. A gate status table
is what an approver reads; recording a pass there closes a finding without
fixing it, which is the most expensive kind of documentation error.

**Approval gate**

1. This Solution Architecture is approved at this revision.
2. `docs/history/13-IMPLEMENTATION_PLAN.md` is approved at the matching revision.
3. **Blocking is evaluated per slice, not per phase.** A slice may not begin
   until every clarification request it names is answered. The authoritative
   list of requests and their phases is Section 21; `13` names, per slice, which
   of them that slice depends on.
4. **A phase may not be closed** until every request Section 21 marks blocking
   for it is answered, its exit condition in `13` is demonstrated, **every slice
   listed for it is complete, and gate G14 passes.**

   The last two conditions are not redundant. A phase exit condition describes
   user-visible behavior, so a phase can satisfy it while foundation slices
   remain unbuilt — Phase 1 satisfies its exit condition on disk today with the
   conformance checks incomplete. Closing it in that state would carry every
   later phase under the review-only exception of `13` §5.3 rule 2, which is
   precisely the unenforced condition R11 describes as erosion.

Revision 1.1 stated rule 3 as "no work inside a gated phase may begin". After
CR-13, CR-18 and CR-8 were raised, every one of the six phases carried an open
request — so the literal reading froze the entire project, including work already
completed on disk. That is not what gating is for. A request gates the slices
that depend on it and the closure of the phase that carries it; it does not
suspend unrelated work.

**Phase 1 is not closed.** Its originally blocking requests — CR-7, CR-9, CR-11,
CR-20 — are answered. Three remain open and gate three slices: **CR-4** (slice
1.14, the shutdown sequence), **CR-13 and CR-18** (slice 1.15, the manifest,
process model and store-opening behavior). Those three slices wait; **every other
Phase 1 slice may proceed**, including 1.5 and 1.9, which are unblocked and
outstanding. The phase closes when the three requests are answered, all fifteen
slices are complete, and G14 passes.

**Standing rule.** If approval requires changes, this document is corrected first
and implementation follows the corrected document (Rule 15 — Documentation
First). Where implementation and this document disagree, this document is the
one that is wrong until it is corrected — and correcting it is the remedy, not
annotating the code.
