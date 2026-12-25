> **Not current.** Kept for its reasons, and because comments in the code name its slices. What comes next is in [`22`](../../22-COMPETITIVE_ROADMAP.md), what is open in [`15`](../../15-TASK_BOARD.md).

# 13 - Implementation Plan

Version: 1.2
Status: CORRECTED — AWAITING RE-APPROVAL

Revision 1.1 removed this document's separate question list;
`14-SOLUTION_ARCHITECTURE.md` Section 21 is now the single register of open
decisions for the project. Revision 1.2 corrects the defects revision 1.1
introduced — chiefly an approval gate that suspended all six phases at once, and
slice boundaries that could not be built in their own order. The full list is in
the Approval section at the end.

---

# Preamble

This document describes **how** Version 1 will be implemented according to the
approved specification documents `00` through `12`, in the software structure
defined by `14-SOLUTION_ARCHITECTURE.md`.

**Relationship to `14`.** The two documents answer different questions and
neither supersedes the other:

| Question | Answered by |
|---|---|
| Where does a responsibility live, and what may it depend on? | `14` |
| In what order is it built, in what slices, and how is "done" demonstrated? | `13` (this document) |
| Which decisions are still open, and which phase does each one gate? | `14`, Section 21 — **the single register** |

Where this document and `14` disagree about structure, `14` governs and this
document is corrected. Where they disagree about sequencing, this document
governs. Neither may resolve an open decision by assumption.

Binding constraints on this document:

- It does **not** define requirements. Requirements live in `00`–`12`.
- It does **not** introduce features.
- It does **not** modify the architecture defined in `02-SYSTEM_ARCHITECTURE.md`
  or `14`.
- It contains **no implementation code**, no classes, no interfaces, no project
  files, and no database schema.
- Where the specifications are silent or ambiguous, no assumption is made. Every
  such point is a Clarification Request in `14` Section 21. This document
  **raises no questions of its own** — revision 1.0 did, and maintaining two
  numbered lists with two different blocking states produced contradictory
  instructions about when work could start.

If any statement in this document conflicts with `00-ARCHITECTURE_RULES.md`, that
document takes precedence and this document must be corrected.

Implementation of a phase must not begin until this plan is approved, `14` is
approved, and the requests that `14` Section 21 marks blocking for that phase are
answered.

---

# 1. Project Understanding

## 1.1 Project Objective

The product is a **Windows desktop application for managing Local Development
Environments** (`01-PRODUCT_VISION.md`).

It allows a developer to install only the development tools they actually need,
register and run local projects against those tools, manage multiple tool
versions, control local services, diagnose a broken environment, and repair
supported problems — from a single interface.

The user's primary object of interaction is the **Project**
(`00-ARCHITECTURE_RULES.md`, Rule 11). Packages, Services, Versions and
Configuration exist to serve Projects and should remain as invisible as the task
allows.

## 1.2 Governing Constraints

The implementation is bounded by rules that are not negotiable during
implementation:

| Constraint | Source | Implementation consequence |
|---|---|---|
| Core must be technology-independent | Rule 3 | No PHP/Apache/MySQL/Nginx/Node/Git identifiers, paths, ports or command lines anywhere in the Core |
| Every installable tool is a Package | Rule 4 | The Core manages Packages generically; per-tool knowledge lives with the Package |
| Configuration never hardcoded | Rule 5 | Configuration is data, loaded and validated, never compiled constants |
| All Package operations follow a defined workflow | Rule 6 | Install / Update / Repair / Remove each execute through the same orchestrated pipeline; no shortcut paths |
| Simplicity first | Rule 8 | The smallest structure that satisfies the specs is chosen; abstraction without a demonstrated need is rejected |
| Predictable behavior | Rule 12 | Same operation, same conditions, same result; no hidden state, no ambient singletons |
| Recoverability | Rule 13 | Every state-modifying operation reports its outcome; partial states are detected and reported, never left silent |
| Windows only | Rule 17 | No cross-platform abstraction layers |
| Documentation first | Rule 15 | This document precedes code; architectural change requires a document change first |

## 1.3 Overall Implementation Approach

The approach has five characteristics.

**1. Specification-driven, phase-by-phase.**
Implementation follows the six phases of `09-IMPLEMENTATION_ROADMAP.md` in order.
No phase is skipped. A phase is finished only when its stated completion criteria
are demonstrated, not when the code merely compiles.

**2. Contract-first between modules.**
Each of the nine modules in `02-SYSTEM_ARCHITECTURE.md` is defined by a public
contract before its implementation is written. Modules consume each other only
through those contracts (Rule 2). This is what allows a module to be built,
replaced or tested without touching its neighbours.

**3. Core-neutral, edge-specific.**
Everything that knows about a concrete technology (a download URL, an executable
name, a service name, a default port, a configuration file layout) is pushed to
the outer edge of the system as **data**, not code. The Core sees only a generic
Package with a generic lifecycle. This is the single most important structural
decision in the plan, and it is what makes Rule 3 and Rule 4 achievable together.

**4. Vertical slices inside each phase.**
Within a phase, work is completed end-to-end — persistence, module logic,
ViewModel, View — before moving to the next capability. A capability that is
implemented in the Core but not reachable by the user is not counted as complete,
because `12-TEST_ACCEPTANCE_SPECIFICATION.md` verifies user-observable behavior.

Revision 1.0 declared this principle and then contradicted it: every phase listed
its views as the last numbered item, which is horizontal layering with a vertical
label. The practical cost is that nothing is demonstrable until the phase is
nearly over, and a mistake in a contract is discovered after seven items were
built on top of it.

Section 5 is now organized as numbered slices, and **every capability slice
carries its own view**. No phase has a separate "views and ViewModels" item.

The principle applies to capabilities, not to everything. Some slices build what
a capability stands on — a logging sink, an operation pipeline, a restore-point
mechanism — and these have no user-visible surface by their nature. Section 5.1
separates the two kinds and gives each a completion test it can actually meet;
revision 1.1 claimed every slice carried a view, which was untrue for roughly
eighteen of them and made the rule unenforceable.

**5. Verified, not assumed.**
Each phase ends with the acceptance checks that `12-TEST_ACCEPTANCE_SPECIFICATION.md`
defines for its capabilities, plus a regression pass over previously accepted
capabilities. A build result is read, not predicted.

## 1.4 What This Plan Deliberately Does Not Do

- It does not choose the internal design of individual classes.
- It does not define the user interface layout, navigation or visual design —
  `08-APPLICATION_WORKFLOW.md` explicitly excludes these.
- It does not define the Package metadata format in detail; it defines only where
  that format lives, who owns it, and the work item that must demonstrate it
  before Phase 2 proceeds (slice 2.0). The format itself requires its own
  approved specification — `14` CR-1.
- It does not plan any Version 2 capability.
- It does not decide anything `14` Section 21 lists as open. Where a slice
  depends on such a decision, the slice names the request that gates it.

---

# 2. Solution Structure

## 2.1 Structural Principle

The solution is split so that each project maps to one architectural
responsibility, and so that the dependency graph enforces Rule 3 mechanically
rather than by discipline alone: if the Core project cannot see the SQLite,
WPF or HTTP assemblies, technology leakage into the Core becomes a compile
error instead of a review finding.

## 2.2 Solution Layout

The solution is a single Visual Studio solution containing five projects:
four production projects and one test project.

```
DevServer.slnx
├── Directory.Build.props         (shared build settings)
├── src/
│   ├── DevServer.Core            (class library, platform-neutral)
│   ├── DevServer.Packages        (class library, platform-neutral)
│   ├── DevServer.Infrastructure  (class library, Windows)
│   └── DevServer.App             (WPF application, Windows — entry point)
└── tests/
    └── DevServer.Tests           (test project — authorized, `14` CR-9)
```

Source paths in this document are repository-relative. Absolute machine paths are
never recorded in tracked documents.

## 2.3 Project Responsibilities

### DevServer.Core

**Responsibility:** the technology-independent heart of the system.

Contains:

- The domain concepts defined by the specifications: Package, Package Type,
  Package State, Project, Project Type, Project Status, Environment, Environment
  Status, Configuration Level, Diagnostic Result, Severity, Repair Operation,
  Operation Result.
- The public contracts of the nine modules of `02-SYSTEM_ARCHITECTURE.md`.
- The workflow orchestration required by Rule 6 — the ordered, mandatory steps of
  Install, Update, Repair, Remove, Start, Stop, Diagnose.
- Validation rules that are independent of storage and UI.

Must never contain:

- Any reference to WPF, SQLite, HTTP, the file system, the Windows registry, the
  process API, or the service control manager.
- Any knowledge of a specific development tool (Rule 3).

This project has **no dependency on any other project in the solution**.

### DevServer.Packages

**Responsibility:** the Package definition layer — how a Package describes
itself, and how a generic operation is carried out for an arbitrary tool.

Contains:

- The Package Template model and its validation: what a template must declare for
  a Package to be installable, identifiable, startable and repairable.
- The catalog loader that reads Package Templates and Repository Definitions from
  their JSON sources (`10-TECHNOLOGY_STACK.md`).
- The generic execution engine that turns a declared Package operation into the
  ordered steps the Core's workflow will invoke.

This is where per-technology knowledge is *permitted* to exist, and it exists as
**declared data interpreted by generic code** — not as one code path per tool.
Adding support for a new tool must be a template addition, not a code change.

Depends on: `DevServer.Core` only.

### DevServer.Infrastructure

**Responsibility:** every interaction with the outside world.

Contains the implementations of the Core contracts that require the platform:

- SQLite persistence for operational data.
- JSON reading/writing for human-editable configuration, with atomic writes.
- File system operations: install locations, archive extraction, path resolution
  and containment checks.
- Process execution and lifetime control for local services.
- Windows environment inspection used by Package Discovery and Diagnostics.
- Network transport for Package retrieval.
- The logging sink configuration behind the logging abstraction.

Depends on: `DevServer.Core`, and `DevServer.Packages` only where a package
operation requires platform execution.

Contains **no UI types** and **no business decisions** — it performs what it is
asked to perform and reports the result.

### DevServer.App

**Responsibility:** the WPF application — presentation and composition.

Contains:

- Views (XAML with minimal code-behind).
- ViewModels — one per view, plus shared bases.
- The design system: tokens, control styles, Light and Dark themes.
- Converters, behaviors, and view-local controls.
- The **composition root**: dependency registration, logging setup, global error
  handlers, and the startup sequence (Section 12).

This is the only project that references all others, and the only place that is
allowed to know the full set of concrete implementations.

Depends on: `DevServer.Core`, `DevServer.Packages`, `DevServer.Infrastructure`.

### DevServer.Tests

**Responsibility:** automated verification of Core and Packages behavior, and of
Infrastructure adapters that can be exercised without a live environment.

`12-TEST_ACCEPTANCE_SPECIFICATION.md` places unit and integration tests outside
its own scope and calls them implementation decisions, so the project needed a
decision. **It is authorized** — `14` CR-9. Test-only dependencies never ship
with the application.

It also carries the solution's **architecture conformance checks**, which are not
optional and not a convenience. `14` Section 4.6 records that the nine modules
mostly share one project, so the compiler cannot enforce their edges; C6, C7 and
C9 are therefore enforced here, as tests that fail the build:

- no forbidden project reference (`14` Section 4.3),
- no forbidden layer dependency (`14` Sections 5.2–5.9),
- no module-to-module edge outside those `02` permits,
- no named development tool anywhere in `DevServer.Core` (Rule 3).

Without these, R11 — Rule 3 erosion — has no mitigation except a reviewer
remembering to look, and `14` Section 20.4's per-phase re-validation is not
repeatable.

Depends on: all production projects.

## 2.4 Target Frameworks

Per `10-TECHNOLOGY_STACK.md`: C#, .NET 10 LTS, WPF, MVVM, Windows 10/11.

- `DevServer.Core`, `DevServer.Packages`: platform-neutral target — they must not
  be able to reach Windows-only APIs, which is part of how Rule 3 is enforced.
- `DevServer.Infrastructure`, `DevServer.App`: Windows target; `DevServer.App`
  enables WPF.

Availability of the .NET 10 SDK on the development machine was confirmed before
Phase 1 — `14` CR-20, answered.

The platform-neutral target on `DevServer.Core` and `DevServer.Packages` is not a
preference: it is the mechanism that turns Rule 3 from a review finding into a
compile error, because those projects cannot reference the Windows-only surface
at all. Changing either target framework is an architecture change (`14`
Section 3.2), not a build-configuration tweak.

---

# 3. Project Dependencies

## 3.1 Dependency Graph

```
                     DevServer.App
                    (composition root)
                     /      |       \
                    /       |        \
                   v        v         v
   DevServer.Infrastructure |   DevServer.Packages
                   \        |        /
                    \       |       /
                     v      v      v
                      DevServer.Core
```

## 3.2 Dependency Direction

Dependencies point **inward, toward the Core**, and never outward.

| From | To | Permitted | Reason |
|---|---|---|---|
| App | Core | Yes | Consumes domain contracts and workflows |
| App | Packages | Yes | Composition root registers the catalog loader |
| App | Infrastructure | Yes | Composition root registers concrete implementations |
| Packages | Core | Yes | Implements Core package contracts |
| Infrastructure | Core | Yes | Implements Core platform contracts |
| Infrastructure | Packages | Yes | Executes declared package steps on the platform |
| Core | anything | **No** | Core independence (Rule 3) |
| Packages | Infrastructure | **No** | Package definitions must not perform platform IO directly |
| Infrastructure | App | **No** | Would invert the graph and drag UI into services |
| Any | Any (cycle) | **No** | Circular dependencies are prohibited (`02`, Architectural Principles) |

## 3.3 Rules That Preserve The Direction

1. **Contracts live with the consumer, implementations with the provider.**
   A contract required by the Core is declared in the Core and implemented in
   Infrastructure or Packages. This is what keeps the arrows pointing inward.

2. **The composition root is the only place that names concrete types.**
   No module resolves its own dependencies from a container at runtime. Every
   dependency arrives through its constructor, as an abstraction. This makes each
   module's dependency set visible in its signature and testable in isolation.

3. **Module-to-module calls follow `02-SYSTEM_ARCHITECTURE.md` exactly.**
   The relationships listed there are the permitted call directions:
   Project Manager → Package Manager → Repository Manager; Project Manager →
   Service Manager; Package Manager → Version Manager; Package Manager →
   Configuration Manager; Health Manager → Configuration/Service/Package
   Managers; Repair Manager → Health/Package/Service Managers; Logging Manager
   receives events from all modules. No other module-to-module edge is created
   during implementation. Any need for a new edge is an architecture change and
   requires a documented decision first (Rule 15).

4. **The dependency-direction check is automated, and it is part of the
   definition of done for every phase.** A violation is a defect, not a style
   issue — and a defect that only a reviewer can find is a defect that ships.
   The check lives in `DevServer.Tests` (Section 2.3) and fails the build. Rule 3
   is covered too: the Core is scanned for the name of any development tool named
   in `03`, and one occurrence fails.

   This matters most where the compiler cannot help. Project references are
   enforced by the build; **module edges are not**, because most modules share
   `DevServer.Core`. Rule 3 above is a call-direction rule the compiler is blind
   to, so without a test it is enforced by memory alone — which is exactly how
   R11 describes erosion happening.

---

# 4. Module Breakdown

## 4.1 Core Modules

These are the nine modules of `02-SYSTEM_ARCHITECTURE.md`. Their responsibilities
are restated here only to bind them to implementation ownership — the
specification remains authoritative.

### M1 — Project Manager

Owns the Project concept of `04-PROJECT_SYSTEM.md`: registration, discovery and
import of existing projects, per-project configuration, start, stop, restart, and
status reporting. Verifies required Packages before starting a Project. Removing
a Project does not delete user files unless explicitly requested.

Uses: Package Manager, Service Manager.
Project: `DevServer.Core` (contract + workflow); `DevServer.Infrastructure`
(persistence, project-structure inspection).

### M2 — Package Manager

Owns the Package lifecycle of `03-PACKAGE_SYSTEM.md`: install, remove, update,
repair, version identification, health status reporting, dependency verification,
compatibility checking, and discovery of tools already installed on the operating
system. Enforces the Rule 6 workflow for every operation.

Uses: Version Manager, Configuration Manager, Repository Manager.
Project: `DevServer.Core` (contract + workflow); `DevServer.Packages` (declared
steps); `DevServer.Infrastructure` (execution, persistence).

### M3 — Service Manager

Owns the runtime control of local services (web servers, database servers, cache
servers). Starts, stops and reports the state of the processes or services that a
Package exposes as controllable.

Uses: nothing above it.
Project: `DevServer.Core` (contract); `DevServer.Infrastructure` (process/service
control).

The mechanism of control — child process versus registered Windows service —
is not specified anywhere in `00`–`12` and is blocking for Phase 3 (`14` CR-3).

### M4 — Version Manager

Owns multiple versions of a Package: enumerating installed versions, selecting
the version a Project or Environment resolves to, and keeping versions isolated
from one another.

Used by: Package Manager.
Project: `DevServer.Core` (contract + rules); `DevServer.Infrastructure`
(persistence, on-disk layout).

### M5 — Configuration Manager

Owns the three configuration levels of `05-CONFIGURATION_SYSTEM.md`: Application,
Project, Package. Loads on demand, validates before applying, persists between
sessions, rejects invalid values, and reports invalid configuration to the user
without applying it.

Used by: Package Manager, Health Manager.
Project: `DevServer.Core` (levels, validation contract); `DevServer.Infrastructure`
(JSON and SQLite persistence).

### M6 — Repository Manager

Owns Package discovery, retrieval, version listing and availability reporting
across the Official Repository and the Local Cache Repository
(`06-REPOSITORY_SYSTEM.md`). It must remain independent of the transport
mechanism, and must not install, configure, start or modify anything.

Used by: Package Manager.
Project: `DevServer.Core` (contract); `DevServer.Packages` (repository
definitions); `DevServer.Infrastructure` (transport, cache storage).

### M7 — Health Manager

Owns environment diagnostics for the five categories of
`07-DIAGNOSTICS_AND_REPAIR.md`: missing packages, invalid configuration, port
conflicts, missing project dependencies, unavailable services. Produces results
carrying description, severity, affected component, and recommended repair when
one exists.

Uses: Configuration Manager, Service Manager, Package Manager.
Project: `DevServer.Core` (diagnostic model, rules); `DevServer.Infrastructure`
(environment probing).

### M8 — Repair Manager

Owns execution of supported repair operations, restricted to components related
to the reported issue, requiring explicit user approval before any operation that
modifies the environment, verifying the result afterwards, and preserving the
environment safely on failure.

Uses: Health Manager, Package Manager, Service Manager.
Project: `DevServer.Core` (repair workflow); `DevServer.Infrastructure`
(execution).

### M9 — Logging Manager

Records application events and operations from all modules
(`02`, `11-NON_FUNCTIONAL_REQUIREMENTS.md`). Supports structured logging as
required by `10-TECHNOLOGY_STACK.md`.

Receives from: all modules.
Project: `DevServer.Core` (abstraction only); `DevServer.Infrastructure` (sink
configuration); `DevServer.App` (initialization, in-app log surface if any).

## 4.2 Environment

`05-ENVIRONMENT_SYSTEM.md` defines a Development Environment with its own
identity, states, validation, assignment and operations — but
`02-SYSTEM_ARCHITECTURE.md` does not list an Environment module among the core
modules. Every Project must reference an Environment, and validation must occur
before a Project starts, so this responsibility must be owned by exactly one
module (Rule 1).

No assumption is made about which. This is blocking for Phase 3 — `14` CR-2.

**Unassigned, but scheduled.** Revision 1.0 left these responsibilities out of
every phase, which made Phase 3 look smaller than it is and left a required
capability with no time allocated to it. Not knowing the owner does not reduce
the work. The scope is fixed by `05-ENVIRONMENT_SYSTEM.md` regardless of who owns
it:

| Responsibility | Detail |
|---|---|
| Operations | Create, assign to a Project, validate, activate, deactivate |
| States | The full set that document defines — including the running and stopped states, not only the three validation outcomes |
| Validation before start | Required by `04` and by `08` Workflow 4 |
| Compatibility | Multiple Projects may share an Environment "when compatible"; the criterion is `14` CR-15 |

These are carried as **slices 3.4 and 3.9** in Section 5, sized and sequenced now
— split because activation and the running/stopped states require service control
(slice 3.8) and identity, assignment and validation do not. CR-2 decides which
module they are implemented in, not whether they exist. If CR-2
is answered by adding a module to `02`, that is an amendment to `02` and to `14`
Section 6 first (Rule 15) — this plan does not create modules.

## 4.3 Supporting Implementation Modules

These are not features and not new architecture. They are the implementation
concerns that the specifications imply, listed so that ownership is explicit.

| Module | Responsibility | Project |
|---|---|---|
| Persistence | SQLite access, connection lifetime, schema versioning, transactions | Infrastructure |
| Configuration Store | JSON read/write with atomic replacement and corrupt-file recovery | Infrastructure |
| File System Services | Install roots, archive extraction, path resolution and containment validation | Infrastructure |
| Process Services | Launching, observing and terminating external processes | Infrastructure |
| Transport | Retrieval of package artifacts; isolated so `06`'s transport-independence rule holds | Infrastructure |
| Catalog | Loading and validating Package Templates and Repository Definitions | Packages |
| Composition Root | Service registration, lifetimes, startup and shutdown | App |
| Shell & Navigation | Single-window shell, view switching behind a service | App |
| Design System | Tokens, typography, spacing, component styles, Light/Dark themes | App |
| Dialog & Notification Services | Presentation-initiated prompts and messages, so ViewModels stay free of UI types | App |
| **Workflow Approval Contract** | The approval an L4 workflow must obtain before modifying the environment (`07`) | **Core** — see below |
| **Backup / Restore Point** | Capture and restore of state a modifying operation is about to change, so Rule 13 has a mechanism | Core (contract), Infrastructure (realization) — policy is `14` CR-23 |
| Localization | String resources per culture, culture applied before any window exists, flow direction at the shell root | App |
| Architecture Conformance | Executable checks for project references, layer rules, module edges, Rule 3 | Tests |

**Why approval is not a dialog service.** Revision 1.0 listed Repair Approval
under "Dialog & Notification Services" in `DevServer.App`. Its consumer is the
Repair Manager, which lives in `DevServer.Core` — and `Core` cannot reference
`App` (Section 3.2). The only way to satisfy that arrangement in code is for the
ViewModel to ask the user *before* calling the workflow, which makes the
destructive path the one path that cannot be tested — precisely what Section 11.2
rule 3 says must not happen. The contract is declared in `DevServer.Core` and
realized in `DevServer.App`; see `14` Sections 5.5, 6.12 and 8.2.

---

# 5. Implementation Order

The order is taken directly from `09-IMPLEMENTATION_ROADMAP.md`. Phases are not
reordered, merged or skipped.

## 5.1 How to Read This Section

Each phase is a numbered list of **slices**. A slice is a unit of work that ends
in something demonstrable and carries everything it needs to get there. For a
capability slice that includes its persistence, module logic, ViewModel and view;
no phase has a separate "views" item. A slice whose result can be neither seen
nor exercised is not finished.

Each slice carries a **size**, which is a rough relative measure and nothing
more: **S** is about a day, **M** about a week, **L** more than a week. No
document in `00`–`14` states a schedule, a team size or a deadline, and this plan
invents none. The sizes exist for one purpose: to expose slices hiding a phase's
worth of work behind a single sentence. Revision 1.0 had several — "establish the
design system including both themes" was one item.

**An L is a slice that has not finished being planned**, unless the reason it
cannot be split is stated. Where an L survives below, the reason is given.

Each slice is one of three kinds, because "done" means different things:

- **Capability slices (C)** end in something a user can see and use. Completion
  test: Section 5.3 rules 5–6 — reachable and observable in the running
  application.
- **Foundation slices (F)** end in something a capability slice consumes. They
  are not user-visible, and pretending otherwise produces either a fake screen or
  a slice that can never be closed. Completion test: Section 5.3 rules 7–8 —
  exercised by an automated test, and named as a dependency by at least one
  capability slice.
- **Verification slices (V)** end in a documented result rather than in code:
  the acceptance pass, the non-functional review, the accessibility and scaling
  check, the documentation review. They exist only in Phase 6, they consume
  everything and are consumed by nothing, and the foundation test cannot apply to
  them — there is no later phase for a capability slice to sit in. Completion
  test: Section 5.3 rule 9 — executed against the whole product, with the result
  recorded.

Revision 1.1 applied the observability test to all slices and simultaneously
claimed "each slice carries its own view", which was untrue for roughly eighteen
of them. Revision 1.2 split capability from foundation and left Phase 6's review
slices holding a foundation test they could never satisfy. Three kinds is the
version where every slice has a test it can actually meet — which is the only
kind of completion rule that gets applied rather than ignored.

A slice may name a **gate**: a Clarification Request from `14` Section 21 that
must be answered before that slice starts. Gating is **per slice** — an open
request stops the slices that name it and prevents the phase from closing; it
does not suspend the rest of the phase. Every gate named here appears in `14`
Section 21 with the matching phase; this document creates no gates of its own.

## Phase 1 — Foundation

**Roadmap objectives:** project structure, core infrastructure, configuration
loading, logging foundation.
**Roadmap completion criteria:** the application starts successfully; core
infrastructure is operational.
**Gates:** CR-7, CR-9, CR-11, CR-20 — answered. **CR-4, CR-13, CR-18 — open.**
CR-4 is blocking here as well as in Phase 3: `14` §15.2 stage 4 — what happens to
services the application started — is a Phase 1 artifact, and slice 1.14 cannot
be built without it.

Slices. **Kind:** C = capability, F = foundation (Section 5.1). **Status**
reflects what exists in `src/` and `tests/` today.

| # | Slice | Kind | Size | Gate | Status |
|---|---|---|---|---|---|
| 1.0 | **Reconcile the existing Phase 1 code with this revision.** One item, not four: `App.xaml.cs` still carries a comment saying "§14.2 lists the container as stage 8 … the document needs the same correction", which was true against revision 1.0 and is stale now that §14.2 is corrected. A code comment asserting that the architecture is wrong, after it has been fixed, is how the next reader concludes the divergence is still live. The namespace convention (`14` §6.14) applies from Phase 2, when module code first exists; the approval contract is slice 2.5; the DPI rules are slice 1.9 | F | S | — | Not started |
| 1.1 | Solution, five projects, dependency graph of Section 3 — with the build proving the direction, not a reviewer | F | M | — | Done |
| 1.2 | Global error handling across all three failure channels. **First**, because from here on no failure is silent — `14` §14.2 puts it at stage 2, before the container | F | S | — | Done |
| 1.3 | Logging: structured events, rolling files with retention, under the user's local application data directory. Startup stage 4, after path resolution — the log location derives from it | F | S | — | Done |
| 1.4 | **Composition root: container assembly only** — registration groups, lifetimes, and startup stages 1–6. The stages that consume the container (7–12) belong to the slices that own them | F | M | — | Done |
| 1.5 | Architecture conformance checks in `DevServer.Tests`: forbidden project references, layer rules including the L5/L6 separation, **module edges per `14` §6.14**, and the tool-name scan across `DevServer.Core` **and `DevServer.Packages`**. Gate G14 passes when this is complete | F | M | — | Partial — project references and a Core-only tool-name scan exist; module edges, layer rules and the Packages scan do not |
| 1.6 | Application Configuration: load, validate, reject invalid values, persist between sessions. Startup stage 7 | F | M | — | Done |
| 1.7 | Operational storage: location, creation, schema versioning. Startup stage 9. Whether the open is exclusive is CR-18 — the slice can be built either way and the decision applied at one place | F | M | — | Done |
| 1.8 | Localization: per-culture string resources, culture and flow direction applied at the shell root before any view is constructed (`14` C48). Startup stage 8 | F | M | — | Done |
| 1.9 | **Per-monitor DPI awareness declared in the application manifest**, and vector iconography as the design-system default. Moved before the design system: every later view is laid out against whatever this establishes, and it depends on neither CR-13 nor CR-18. **Note:** `DevServer.App.csproj` currently sets `ApplicationHighDpiMode`, which is a WinForms property with no effect in a WPF application — the declaration looks present and is not | F | S | — | Not started |
| 1.10 | Design system foundation: tokens, typography, spacing, control styles. **L, not splittable:** tokens, type scale, spacing and control styles are one coherent set — splitting them produces styles written against tokens that do not exist yet, then rewritten | F | L | — | Done |
| 1.11 | Both themes, switchable at runtime | F | M | — | Done |
| 1.12 | Shell window and navigation | F | M | — | Done |
| 1.13 | **Settings screen** — the first capability slice: reads and writes Application Configuration, switches language and theme, persists both across a restart | **C** | M | — | Done |
| 1.14 | Shutdown sequence (`14` §15.2). Stage 4 — the disposition of services started by the application — is CR-4 | F | S | **CR-4** | Partial — `App.xaml.cs` `OnExit` already unhooks handlers, disposes the container and closes the log last; stages 2–4 and 6 are missing |
| 1.15 | Elevation posture and single-instance behavior in the manifest and the composition root | F | S | **CR-13, CR-18** | Not started |

**Exit condition:** the application launches, writes a structured log, opens its
database, and the user can open a settings screen, change the language and theme,
close the application, and see both choices still in effect on the next start —
in both languages, with the layout mirrored in Arabic.

Revision 1.0's exit condition was "shows an empty shell", which demonstrates
nothing a user could observe and leaves the configuration path unexercised until
Phase 2. Slice 1.13 replaces it.

**Why first:** every later phase writes to configuration, storage and logs. Built
later, these become retrofits threaded through finished code, which contradicts
`11`'s maintainability requirement and Rule 8. Slices 1.8, 1.9 and 1.11 belong
here for a sharper reason: layout direction, display scaling and theming are
structural properties of every view, and adding any of them after the views exist
means revisiting all of them.

**Three corrections to revision 1.1's ordering**, each of which made the phase
unbuildable as written:

- **1.4 was scoped to "the startup and shutdown sequence of Section 12"** — all
  twelve stages. But stages 7–12 are configuration, culture, storage, catalog and
  shell, which are slices 1.6, 1.8, 1.7, Phase 2 and 1.12. The composition root
  slice cannot deliver work that belongs to six other slices and one later phase.
  It now covers container assembly and stages 1–6; each later stage ships with
  its owner.
- **Shutdown was folded into the same slice** while `14` §15.2 stage 4 is
  governed by CR-4, a Phase 3 request that appeared nowhere in Phase 1. It is now
  slice 1.14, gated explicitly.
- **Global error handling described itself as "first" while listed fourth.** It
  is now second, matching `14` §14.2 stage 2. A handler installed after the work
  it is meant to catch is decoration.

**Note on slices 1.9 and 1.15.** Revision 1.1 bundled the DPI manifest with the
elevation posture and single-instance decision, gated the bundle on CR-13 and
CR-18, and placed it after every user-interface slice. The consequence: the
design system, both themes, the shell and the settings screen would all have been
laid out and tested at 100% scaling, with the manifest arriving weeks later and
every layout fault surfacing at once. DPI awareness depends on neither request,
so it is now slice 1.9, before the design system. What genuinely waits on CR-13
and CR-18 is slice 1.15.

## Phase 2 — Package Management

**Roadmap objectives:** package discovery, installation, removal, version
selection.
**Roadmap completion criteria:** packages can be managed successfully.
**Gates:** CR-1 ✅, CR-5 ✅, CR-6 ✅, CR-12 ✅, CR-14 ✅, CR-17 ✅, CR-22 ✅, CR-23 ✅ —
all answered in `14` §21. **No slice in this phase is gated.**

**CR-25** was raised while answering CR-5 and is now **answered** — it gated slice 4.5,
not anything in this phase.

Slices. **Kind:** C = capability, F = foundation.

| # | Slice | Kind | Size | Gate |
|---|---|---|---|---|
| 2.0 | **Declaration format demonstration.** Draft the format and show it expressing install, update, repair, remove, discovery and diagnostics for three deliberately dissimilar tools: an archive to unpack, a tool needing its data directory initialized and a configuration file written before it will run, and a vendor installer. No tool-keyed branch, no free-form command to execute. The outcome closes CR-1 one way or the other — `14` §2.2. **L, not splittable:** the point is that the six operations and three shapes are proven *together*; proving install alone is the failure R2 describes | F | L | **CR-1, CR-17** |
| 2.1 | Declaration model, validation and catalog loading (`DevServer.Packages`) | F | M | CR-1 |
| 2.2 | **A real catalog.** Author and validate the declarations produced by slice 2.0 as shipped product content. Without this, every later slice runs against an empty catalog and nothing is demonstrable | F | M | CR-1 |
| 2.3 | Package identity, types and states per `03`; persistence of installed packages and versions, including the installation record of `14` §10.4 | F | M | — |
| 2.4 | **Operation History** — the store every state transition writes to (§13.10, §14.10, §8.2 Class 2). Every later slice records into it; nothing created it | F | S | CR-12 |
| 2.5 | **Approval contract** — declared in `DevServer.Core` (§4.3, `14` §5.5), realized at the presentation boundary. Required by the first destructive operation, which is slice 2.14, not by Phase 5 | F | S | — |
| 2.6 | **Restore-point mechanism**: capture and restore the state a modifying operation is about to change; a failed operation leaves the prior state in force. Built before the first operation that modifies anything | F | M | **CR-23** |
| 2.7 | The Rule 6 operation pipeline: one ordered path that Install, Remove, Update and Repair all pass through, with partial completion reported (Rule 13) and every transition recorded in Operation History. **L, not splittable:** Rule 6 requires one pipeline, and building it per operation produces the four separate paths the rule exists to forbid | F | L | — |
| 2.8 | **Discovery slice** — detect tools already installed on the operating system, register them without reinstallation, and show them in a package list. First capability of the phase | **C** | M | **CR-17** |
| 2.9 | **Installation slice** — retrieve from the Phase 2 source, verify integrity against a trusted reference (`14` §12.5), install version-isolated, initialize Package Configuration from the declared defaults into a JSON file inside the versioned root (`14` CR-5 — **not** into the installation record, which is SQLite and holds operational data only), show progress and outcome. **L, splittable if needed** into retrieve-and-verify, then place-and-register — but the failure path spans both, so splitting means demonstrating a partial install that neither half owns | **C** | L | **CR-5, CR-6, CR-22** |
| 2.10 | Dependency verification and compatibility checking, surfaced before the user commits | **C** | M | — |
| 2.11 | Version Manager: enumeration, isolation, selection — selected version visible and changeable | **C** | M | — |
| 2.12 | **Package status reporting** — a Package reports its current state and version on request (`03` Responsibilities; `12`, Package Management). Required by `12` and scheduled nowhere in revision 1.1 | **C** | M | — |
| 2.13 | **Package repair slice** — repair through the Rule 6 pipeline with approval and a restore point, verified afterwards. `03` lists repair as a Package operation; revision 1.1 mentioned it only inside the pipeline description and never surfaced it | **C** | M | CR-23 |
| 2.14 | **Removal slice** — dependency check, notification when another Package depends on the target, approval before deletion, removal driven by the installation record rather than by today's declaration | **C** | M | **CR-14** |

**Exit condition:** the acceptance items under "Package Management" in
`12-TEST_ACCEPTANCE_SPECIFICATION.md` that `09` assigns to this phase —
**discovery, installation, removal, version selection, status reporting and
package repair** — are demonstrable against the real catalog of slice 2.2; a
deliberately failed installation leaves no partial state and reports what did and
did not complete; and a regression pass over Phase 1's accepted capabilities
passes.

**On Package Configuration.** §13.5 requires installation to initialize it from
the declared defaults, but its authoritative store is **CR-5**, which this plan
had listed only against Phase 3. A slice that must write configuration to a store
nobody has chosen leaves the developer one option: invent one — which §5.3 rule 4
forbids, and which slice 3.6 would then have to migrate. CR-5 is therefore a gate
on slice 2.9 as well. Until it is answered, installation writes the resolved
defaults into the **installation record** (`14` §10.4), which is operational data
and needs no decision; independent editing and per-Package isolation begin at
slice 3.6.

**Package update is explicitly not in this exit condition.** Revision 1.0
required the whole "Package Management" section of `12`, which includes update;
`08` Workflow 6 defines update as beginning with *detecting available versions*,
and version listing is Phase 4 (`09`, Repository: package search). The old
criterion could only be met by building half the Repository Manager inside Phase
2 — which is the rework R5 exists to prevent. Update moves to Phase 4.

**Why second:** the roadmap places it second, and it is also the correct order
technically — a Project verifies its required Packages before starting, so
Projects cannot be completed without Packages.

**Why slice 2.0 comes before everything.** The declaration format is the
load-bearing element of the Rule 3 / Rule 4 design (R2). Designing it against
install alone and discovering its limits in Phase 5 means redesigning the format
after five phases depend on it. Proving it against three dissimilar tools costs a
fraction of that and produces the answer CR-1 needs.

## Phase 3 — Project Management

**Roadmap objectives:** register existing projects, project configuration,
project start, project stop.
**Roadmap completion criteria:** projects can be managed independently.
**Gates:** CR-2, CR-3, CR-4, CR-5, CR-15, CR-16, CR-21, CR-24 — ~~all open.~~
**Corrected 2026-08-13 — all answered except CR-21**, per `14` §21, which is the
register and not this line. CR-26 (project type identification, slice 3.3) and
CR-43 and CR-46 (slices 3.8 and 3.9) were added to this phase's gate set after
revision 1.1 was written; of those, only **CR-26** is still open.

Slices. **Kind:** C = capability, F = foundation.

| # | Slice | Kind | Size | Gate |
|---|---|---|---|---|
| 3.1 | Project identity, types and statuses per `04`; persistence | F | M | — |
| 3.2 | **Registration slice** — register a new Project or import an existing one, with the user's source tree left byte-for-byte unmodified, and see it listed | **C** | M | — |
| 3.3 | Type identification from standard structure, with manual selection when automatic identification cannot complete | **C** | M | — |
| 3.4 | **Environment — identity, assignment and validation.** Create an Environment, assign it to a Project, declare its required Packages, validate before start, and report the outcome as Ready, Incomplete or Invalid. Owner assigned by CR-2; the work exists either way (Section 4.2). Whether one Environment may serve several Projects is CR-24 — `05-ENVIRONMENT_SYSTEM.md` says both, and the answer is the storage shape | **C** | M | **CR-2, CR-15, CR-24** |
| 3.5 | Per-project configuration, isolated from every other Project | **C** | M | **CR-5** |
| 3.6 | **Package Configuration** — the third level of `05-CONFIGURATION_SYSTEM.md` (`14` §11.4): initialized from declared defaults at install, editable, validated before applying, isolated per Package. Required by `12` and by `14`; revision 1.1 left it inside a sentence about installation | **C** | M | **CR-5** |
| 3.7 | Required-package verification before start, with the missing packages named | **C** | M | — |
| 3.8 | **Start / stop slice** — start required components, report status, stop only what this Project started, restart through the same workflows. **L, not splittable:** "stop only what this Project started" is a property of how start records what it started, so start and stop are one design; restart is the two composed | **C** | L | **CR-3, CR-4, CR-16** |
| 3.9 | **Environment — activation.** Activate and deactivate an Environment, and the running and stopped states that go with them. **Deliberately after 3.8**: activation means starting the components the Environment declares, so it cannot exist before service control does | **C** | M | **CR-2, CR-3** |
| 3.10 | Removal without deleting user files unless explicitly requested, with approval before any deletion (slice 2.5) | **C** | S | — |
| 3.11 | **Development Profiles** — `01` lists this in the Version 1 capability set and `10` assigns its storage to JSON, but no document defines it and no module owns it. Either implemented here, or removed from `01` by a recorded decision | **C** | M | **CR-21** |

**Exit condition:** the acceptance items under "Project Management" and
"Configuration" in `12` are demonstrable — including all three configuration
levels — a regression pass over Phases 1 and 2 passes, and, if CR-21 is answered
by keeping the capability, Development Profiles with it.

**Why third:** it consumes Phase 2 and delivers the product's central user value.

**Why the Environment is two slices.** Revision 1.1 had one slice claiming "the
five operations and five states" at size L, placed before service control. Two of
those operations are activate and deactivate, and two of those states are running
and stopped — none of which can be built before something can start a service.
The slice as written was unbuildable in its own position, and its L size was the
symptom. Identity, assignment and validation (3.4) genuinely come early, because
`04` requires validation before a Project starts. Activation (3.9) follows 3.8
and inherits CR-3 with it.

**On slice 3.11.** Revision 1.0 mentioned Development Profiles once, as a line in
a storage table, and scheduled no work for it. It is required by `01` with the
same force as every other Version 1 capability, so `09`'s release criterion
"all specification documents are implemented" cannot pass while it is unbuilt.
Discovering that in Phase 6 means either extending the project or quietly
dropping a required capability. It is raised as CR-21 and scheduled here.

**Correction, 2026-08-06 — slice 3.4's "assign it to a Project" clause is now
built.** It had shipped only as `CanAssignAsync`, a question with nothing keeping
the answer — recorded in `14` §6.10 as "a gap in `13`, not a decision" rather than
filled on assumption. `ProjectEnvironmentAssigner` closes it: the same question,
through the module edge CR-2 already licensed, and on a compatible answer the
reference is persisted (migration 7). No new slice number, because this is 3.4's
own stated scope finishing, not new work — 3.4 stays **C** and stays 🟡 on the
board regardless, per `13` §5.3 rule 5: nothing here is reachable from a screen,
because no Projects or Environments screen exists yet.

**Correction, 2026-08-13 — slices 3.8 and 3.9 have their workflow halves built,
and neither slice is complete.** Both were gated on decisions that are now
answered: **CR-43** (which module resolves a Project's supplied Packages into
startable services — answered as a Category A capability contract belonging to no
module) and **CR-46** (the order supplied services start in, and what a failure
takes with it — answered as topological order over the declared dependencies, with
a failure contained to the failing service's dependency closure). Both were built
the same day they were answered. Slice 3.8's Project half is `ProjectStarter` —
start, stop and restart, restart being the two composed, exactly as the slice
description says; slice 3.9's is `EnvironmentActivator` — activate and deactivate,
with the running and stopped states that go with them. The order and the failure
containment are one shared definition rather than two, so a Project's start and its
Environment's activation cannot disagree about the same three services. The refusal
these slices shipped behind, `environment.activation_unavailable`, is retired.

**What that does *not* mean.** Both are Kind **C**, and §5.3 rule 5 is unambiguous:
a capability slice is finished when the capability is reachable and observable in
the running application. ~~The screens that reach these workflows are being wired
as this note is written, so **both slices stay open** and stay 🟡 on the board —
the same standing slice 3.4 was given above, for the same reason.~~ **Closed later
the same day**: the Environments screen gained Activate and Deactivate, the
Projects screen's Start, Stop and Restart now reach the module, and both rows are
✅. A workflow with tests and stable codes is a workflow with tests and stable
codes; it is not a capability a user has — which is why the mark waited for the
screens rather than moving with the code. `14` §21 records the decisions and §6.1
and §6.10 record what was built.

**Reachability was read structurally, not clicked.** The commands are bound in
views already in the shell's navigation, the build is clean and the suite passes;
live UI-Automation confirmation is unavailable on this machine and is recorded as
outstanding in `16` rather than claimed.

**One new request came out of the work: CR-48**, raised in `14` §21 and not
answered — whether a Project's Stop should skip services that another still-running
Project shares, which CR-24's many-Projects-to-one-Environment cardinality makes
unavoidable. It does not gate either slice: the current behaviour stops them
plainly and visibly, and is complete.

## Phase 4 — Repository

**Roadmap objectives:** repository connection, package search, package retrieval.
**Roadmap completion criteria:** packages can be retrieved from the supported
repository.
**Gates:** none of its own. It inherits CR-6, answered for Phase 2 (`14` §20.3).

Slices. **Kind:** C = capability, F = foundation.

| # | Slice | Kind | Size | Gate |
|---|---|---|---|---|
| 4.1 | Repository Definitions loading and selection between the Official Repository and the Local Cache Repository | F | M | — |
| 4.2 | **Search slice** — search repositories and see results, with unavailability reported as a state the user can act on rather than as an error | **C** | M | — |
| 4.3 | **Version listing slice** — available versions per Package, visible and selectable | **C** | M | — |
| 4.4 | **Retrieval slice** — retrieve over an authenticated transport, verify integrity against a trusted reference independent of the declaration, cache into the local repository (`14` §12.5). Failure reporting is part of this slice, with the guarantee that a repository failure never touches an installed Package. **L, not splittable:** the trust chain is one path — transport, verification and placement each mean nothing without the other two | **C** | L | — |
| 4.5 | **Package update slice** — detect available versions, select, update, report; existing Projects and configuration preserved (Rule 16). Moved here from Phase 2, where it could not be built. **L, not splittable:** preservation across the update is the whole requirement (Rule 16), and it can only be demonstrated end to end. **Partly landed early — see below** | **C** | L | CR-25 ✅ |

**Exit condition:** the acceptance items under "Repository" in `12` are
demonstrable, **plus** package update — which depends on version listing from
slice 4.3 and therefore could not be completed in Phase 2 — and a regression pass
over Phases 1–3 passes.

**⚠️ Slice 4.5's third verb landed during Phase 2, and the other three did not.**
The update *operation* was built alongside the Phase 2 work — CR-25 answered, the
configuration carry-forward implemented, `IPackageOperations.UpdateAsync` and
`UpdateWorkflow` complete and tested. What is **not** built is what this slice
actually opens with: **detect available versions** and **select** one. Both need the
cross-repository version listing of slice 4.3, which is the half of the Repository
System CR-22 deliberately deferred.

So the slice stays open, and it stays here rather than moving back to Phase 2. Its
exit condition is unchanged: preservation across the update, demonstrated end to end.
What the early work removes is the risk that mattered — the semantics of an update
were decided and recorded (CR-25) before anything depended on them, rather than under
Phase 4 deadline pressure with three other slices already built on top.

Recording this rather than marking the slice done is the point. A slice whose first
two verbs have no implementation is not a slice that is finished, and a board that
said otherwise would be the third list this plan keeps having to correct.

Revision 1.1 listed failure reporting as a separate slice at size M. It is not
separate work: it is the acceptance criterion of retrieval, and Section 5.3 rule
2 already requires every slice to exercise its failure path. Splitting a criterion
out as its own slice makes the plan look larger without adding anything to it.

**Why fourth:** this is the roadmap's order. The sequencing consequence is real:
Phase 2 needs a package source before Phase 4 exists. The plan's reading is that
Phase 2 retrieval operates against a minimal source behind the same Core
contract that Phase 4 completes, so Phase 2 code is extended rather than
rewritten — this reading is **CR-22** and it gates Phase 2, not this phase.

## Phase 5 — Diagnostics and Repair

**Roadmap objectives:** environment diagnostics, problem reporting, supported
repair operations.
**Roadmap completion criteria:** supported problems can be detected and repaired.
**Gates:** none of its own. It inherits CR-23, answered for Phase 2, and reuses
the approval contract from slice 2.5 and the restore-point mechanism from 2.6.

Slices. **Kind:** C = capability, F = foundation.

| # | Slice | Kind | Size | Gate |
|---|---|---|---|---|
| 5.1 | **Diagnostics slice** — execute the five categories of `07` and show findings with description, severity, affected component and recommended repair. **L, not splittable by category:** the five share one finding model and one presentation, and building them one at a time would rebuild both five times | **C** | L | — |
| 5.2 | Diagnostics history: persisted, reviewable after the fact | **C** | S | — |
| 5.3 | **Environment repair slice** — a repair restricted to the components related to the finding, executed only after approval (slice 2.5), with a restore point captured first (slice 2.6), verified afterwards by re-running the detection rule that produced the finding rather than by trusting the repair's own report (`14` §13.4). **L, not splittable:** approve → capture → repair → verify → restore-on-failure is one contract; a repair delivered without any link in that chain is the dangerous version of the feature | **C** | L | — |

**Exit condition:** the acceptance items under "Diagnostics and Repair" in `12`
are demonstrable, a regression pass over Phases 1–4 passes, **and** two negative
cases hold: a refused approval leaves the environment untouched, and a repair
failed deliberately mid-operation restores the prior state or reports why it
could not.

Revision 1.1 had six slices here. Three of them were not work: the approval
contract belongs to Phase 2, where the first destructive operation lives, and
post-repair verification and the failure path are acceptance criteria of the
repair slice, not separate deliverables — Section 5.3 rules 2 and 5 already
require both of every slice. Listing a criterion as a slice inflates the plan
and, worse, implies the repair slice could be considered finished without them.

Those two cases are the point of the phase. A repair feature that works only on
the happy path is more dangerous than no repair feature, because the user has
already trusted it with a broken environment.

**Why fifth:** diagnostics inspect Packages, Services, Projects and
Configuration. They can only be meaningfully implemented once those exist.

## Phase 6 — Stabilization

**Roadmap objectives:** bug fixing, performance improvements, documentation
review, acceptance testing.
**Roadmap completion criteria:** Version 1 meets all documented acceptance
criteria.
**Gates:** CR-8 — open.

Slices:

| # | Slice | Kind | Size | Gate |
|---|---|---|---|---|
| 6.1 | Full acceptance pass over `12`, plus a regression pass over every previously accepted capability. **L, not splittable:** it is one pass over one specification | **V** | L | — |
| 6.2 | Non-functional review against `11`: startup time, responsiveness, resource use, error message quality, input validation, data protection | **V** | M | — |
| 6.3 | Accessibility, **display scaling verified at 100%, 125% and 150% including a monitor change while the window is open**, both themes, and right-to-left layout across every screen | **V** | M | — |
| 6.4 | **Packaging and signing** — an installer produced by the build, code-signed, with the runtime deployment mode (framework-dependent or self-contained) decided rather than inherited | **C** | M | **CR-8** |
| 6.5 | **Clean-machine verification** — the installer installs and the application runs on a clean Windows 10 and a clean Windows 11 machine with no development tooling and no runtime pre-installed | **C** | M | **CR-8** |
| 6.6 | **Self-update disposition** — implemented, or deferred by a recorded decision that also says what the Update Preferences setting governs in Version 1. Application self-update is a subsystem, not a configuration switch; if CR-8 keeps it in scope, this slice is **L** and belongs in its own phase | **C** | M–L | **CR-8** |
| 6.7 | Documentation consistency review: implementation versus `00`–`12` and `14`, with any divergence corrected in the document first (Rule 15) | **V** | M | — |
| 6.8 | Release criteria confirmation: all specifications implemented, all acceptance criteria satisfied, no critical defects, no future-version features | **V** | S | — |

**Exit condition:** `09`'s release criteria are met **and** a signed installer
installs and runs the application on a clean machine of each supported version.

Revision 1.1 had these three as one L-sized slice that included the phrase
"self-update disposition implemented". Implementing application self-update is a
subsystem — update channel, download, verification, replacement, rollback — and
burying it inside a packaging item is exactly the kind of hidden work the size
column exists to expose. It is now slice 6.6, and its size depends on how CR-8 is
answered.

**On slice 6.4.** Revision 1.0 had no packaging, signing or distribution work
anywhere in six phases — the words do not appear in it. `09`'s release criteria
say "Version 1 is ready when…" without defining what the *it* is, and
`05-CONFIGURATION_SYSTEM.md` lists Update Preferences, which implies a self-update
path that nothing builds. The result would be a project that reports itself
complete while producing only a build output: unsigned, so the operating system
warns the first user who runs it; framework-dependent or self-contained by
accident rather than by decision; and carrying a settings screen for an update
mechanism that does not exist. That is weeks of work discovered after
"finished". CR-8 is now blocking for this phase.

## 5.2 Why This Order

- It is the order mandated by `09-IMPLEMENTATION_ROADMAP.md`, whose own
  acceptance criteria state that development follows the defined phase order and
  that no phase is skipped.
- It matches the dependency direction of `02-SYSTEM_ARCHITECTURE.md`: each phase
  builds on modules already delivered, and no phase requires a module scheduled
  later — with the single sequencing caveat recorded as CR-22, and with package
  update moved to Phase 4 where its dependency actually lands.
- It front-loads the cross-cutting concerns (configuration, logging, error
  handling, storage) that are cheap to build first and expensive to insert later.
- It makes value observable early: Phase 1 ends with a working settings screen,
  and after Phase 3 a developer can already register and run a project.

## 5.3 What Every Slice Owes

A slice is finished when all of the following hold.

**Every slice:**

1. Its failure path is exercised, not only its success path — and it reports what
   completed and what did not (Rule 13).
2. The automated architecture conformance checks pass (Section 2.3). *Exception:
   slice 1.5 builds those checks; until it is complete they are enforced by
   review, and this is the only exception in the plan.*
3. Nothing in `DevServer.Core` names a development tool (Rule 3, R11).
4. No decision listed as open in `14` Section 21 was resolved by assuming an
   answer. A slice that needed an answer and invented one is not finished; it is
   a documented decision that was never documented (C34).

**Capability slices, additionally:**

5. The capability is reachable and observable in the running application.
6. Its acceptance items in `12`, if it has any, are demonstrable and repeatable.

**Foundation slices, additionally:**

7. It is exercised by an automated test rather than by a screen.
8. At least one capability slice, in this phase or a later one, names it as a
   dependency. A foundation slice nothing consumes is speculative work — Rule 8.

**Verification slices, additionally:**

9. It was executed against the whole product and its result is recorded, so that
   `12`'s requirement that acceptance results be repeatable and documented is met
   by the record rather than by someone's recollection. Rules 7 and 8 do not
   apply: a review is not exercised by a test, and nothing consumes it.

Revision 1.1 applied rule 5 to every slice, which is unsatisfiable for the
roughly eighteen slices that build no user-visible surface — the logging sink,
the operation pipeline, the restore-point mechanism, the conformance checks. The
practical effect of an unsatisfiable completion rule is that it gets ignored, and
an ignored rule protects nothing.

**Per phase**, additionally: a regression pass over every capability accepted in
earlier phases. `09` and R12 both require verification not to accumulate at the
end; every phase exit condition in Section 5 names it explicitly.

---

# 6. External Dependencies

`10-TECHNOLOGY_STACK.md` permits NuGet for approved third-party libraries and
requires documented justification for every dependency. Rule 8 forbids complexity
without measurable value.

Two sets follow: those the plan considers required, and those that require an
explicit decision. Nothing outside these sets may be added without a documented
justification.

## 6.1 Required Packages

| Package | Used by | Justification | Why not hand-written |
|---|---|---|---|
| `CommunityToolkit.Mvvm` | App | `10` mandates MVVM. Supplies the observable-object and command infrastructure through compile-time source generation. | Hand-writing change notification and command plumbing for every ViewModel produces large volumes of duplicated logic, which `11` (Maintainability: minimize duplicated logic) prohibits. Microsoft-maintained, no runtime reflection. |
| `Microsoft.Extensions.DependencyInjection` | App (+ abstractions where registration is described) | Rule 2 requires independent modules communicating through interfaces; constructor injection with a container is how that is realized without a service locator. | A hand-rolled container is unmanaged complexity with no measurable value over the platform-standard one. |
| `Microsoft.Extensions.Logging.Abstractions` | Core, Packages, Infrastructure | Lets every module log through an abstraction, so no module depends on a logging product. Preserves Rule 3 and keeps `10`'s "logging technology is implementation-defined" genuinely replaceable. | Abstractions only; no sink, no runtime weight. |
| `Microsoft.Data.Sqlite` | Infrastructure | `10` mandates SQLite for operational data. This is the official ADO.NET provider. | SQLite cannot be used without a provider. |
| `Serilog` + `Serilog.Extensions.Logging` + `Serilog.Sinks.File` | App (composition root), Infrastructure | `10` requires structured logging. Provides structured event capture plus rolling files with retention, which `11` requires for troubleshooting and which unbounded hand-rolled logging cannot safely provide. | A hand-written logger that also implements rolling, retention, formatting and structured properties is a re-implementation of a solved problem — Rule 8. **Approved: `14` CR-11.** Named only in the composition root and in one Infrastructure type; every other type logs through the abstraction, so replacing it is a two-place change. |

Explicitly **not** taken as dependencies, because the platform already provides
them: JSON serialization, HTTP transport, archive extraction, process control,
cryptographic hashing, and file IO.

## 6.2 Packages Requiring a Decision

| Package | Purpose | Recommendation |
|---|---|---|
| `Dapper` | Removes per-query row-mapping boilerplate over `Microsoft.Data.Sqlite` | Adopt only if the query surface grows past a handful of statements. Start without it; revisit at the end of Phase 2 with evidence. Decision is `14` CR-19. |
| Architecture-testing library | Executable enforcement of project references, layer rules and module edges (Section 2.3, `14` §6.14) | Required by slice 1.5. Test-only; never ships. Hand-rolling reflection over assemblies to answer "does this project reference that one" is a re-implementation of a solved problem — Rule 8. |

## 6.3 Explicitly Rejected

| Rejected | Reason |
|---|---|
| Entity Framework Core | Heavier than the storage need; `10` describes a small, query-shaped operational store. Adds startup cost and a migration model that a desktop app of this size does not need. Rule 8. |
| Any third-party UI control/theme library | `10` approves WPF; the design system is defined in-project. A control library imports visual opinions, a versioning liability and a large surface for no requirement in `00`–`12`. |
| `Newtonsoft.Json` | The platform's JSON support satisfies `10`'s JSON responsibilities. |
| Mediator / mapping / plugin frameworks | No requirement in `00`–`12`. Complexity without measurable value — Rule 8. |
| Docker, Node.js, Python runtimes | Forbidden as application dependencies by `10`. |

---

# 7. Storage Strategy

This section follows `10-TECHNOLOGY_STACK.md` exactly. It adds no storage
responsibility that `10` does not list.

## 7.1 Ownership Split

**SQLite — operational data:**

- Registered Projects
- Installed Packages
- Package Versions
- Application State
- Operation History
- Diagnostics History

**JSON — human-editable configuration:**

- Application Settings
- Package Templates
- Repository Definitions
- Development Profiles — *storage assigned by `10`, but the capability has no
  owning module and no definition; `14` CR-21, scheduled as slice 3.11*
- Default Configurations

## 7.2 The Four Storage Rules

`10` states four rules that govern every persistence decision:

1. Every piece of data has exactly one authoritative storage location.
2. Operational data is never stored in JSON.
3. Human-editable configuration is never stored in SQLite.
4. The same information is never duplicated across SQLite and JSON.

Implementation consequences:

- No caching of JSON content into database tables, and no mirroring of database
  rows into JSON files. Where a JSON-declared value is needed during an
  operation, it is read from its authoritative source at the time it is needed.
- Where an operational record must refer to declared configuration, it stores a
  **reference** (an identifier), not a copy of the declared values.
- Any proposal to store something in both places is a specification conflict and
  must be resolved in the documents, not in code.

**One bounded exception — the installation record** (`14` Section 10.4). When an
operation completes, the operational store records **what was actually done**:
the resolved paths, the resolved version and the declaration revision in force at
the time. This is not a cached copy of configuration; it is a record of an event,
which is exactly what rule 2 assigns to SQLite.

Without it, removal and repair read *today's* declaration to undo *yesterday's*
installation. Declarations are shipped product content and are replaced with every
application update, so a changed layout between versions means a removal that
deletes paths never created and leaves behind the ones that were — breaking
Rule 16, Rule 12 and `03`'s requirement that removing a Package not affect
anything unrelated.

## 7.3 Locations

| Data | Location | Reason |
|---|---|---|
| Operational database | User's local application data directory, under an application-specific folder | It grows, it is machine-specific, and it must never live in the installation directory, which is read-only for a standard user |
| User-editable configuration | User's roaming application data directory, under an application-specific folder | It is user preference data, and it must be visible and editable by the user, per `05-CONFIGURATION_SYSTEM.md` |
| Shipped read-only declarations (Package Templates, Repository Definitions, Default Configurations as delivered) | Application installation directory, read-only | They are product content, versioned with the application |
| Logs | User's local application data directory | Troubleshooting data; rolling with retention |
| Retrieved package artifacts (Local Cache Repository) | Location determined by the Download Location setting in Application Configuration (`05-CONFIGURATION_SYSTEM.md`) | The specification makes it user-configurable |

No absolute machine path appears in code or in tracked documents; locations are
resolved at runtime from platform-provided folders and from configuration.

## 7.4 Integrity and Recovery

Derived from `11` (Reliability: prevent data corruption, recover gracefully) and
Rule 13.

- **JSON writes are atomic:** write to a temporary file, then replace. A crash
  mid-write must never destroy the previous file.
- **A corrupt or unreadable configuration file never crashes startup.** The file
  is preserved for diagnosis, defaults are applied where the specification allows
  defaults, and `05-CONFIGURATION_SYSTEM.md`'s Configuration Recovery rule
  applies: the user is notified and the invalid configuration is not applied.
- **Database changes that span multiple statements run in a transaction**, so a
  failed operation cannot leave a half-written record — this is the storage-level
  expression of Rule 13.
- **Schema evolution is versioned and ordered**, so a database created by an
  earlier build opens in a later build (Rule 16, Backward Compatibility). The
  schema content itself is out of scope for this document and is defined per
  phase.
- **Configuration files carry a version marker**, so settings written by an
  earlier version load in a later one.
- **All database access is parameterized** (`11`, Security: validate user input).
- **All external paths are resolved and verified to lie inside their permitted
  root** before use (`11`, Security: protect application data from unintended
  modification).
- **State that a modifying operation is about to change is captured before it is
  changed**, so that a failure mid-operation can restore it. Rule 13 requires
  safe recovery and `07` requires the environment to be "preserved as safely as
  possible" on failure; neither is achievable by intention alone. The mechanism
  is built in slice 2.6 and its policy — which operations, what is captured, how
  long it is retained — is `14` CR-23.

## 7.5 Open Storage Question

`05-CONFIGURATION_SYSTEM.md` requires Project Configuration and Package
Configuration to be independent and persistent, but `10` lists neither under
SQLite nor under JSON. Their authoritative location is therefore undetermined and
cannot be assumed without violating storage rule 1. This is blocking for Phase 3
— `14` CR-5.

---

# 8. Error Handling Strategy

## 8.1 Requirements Being Satisfied

- Rule 12 — predictable behavior.
- Rule 13 — recoverability; the environment is never left partially configured
  **without reporting it**.
- `07-DIAGNOSTICS_AND_REPAIR.md` — failure handling and safe preservation.
- `11` — recover gracefully, prevent data corruption, report recoverable errors,
  present meaningful error messages, never surface internals.

## 8.2 Three Classes of Failure

The strategy distinguishes three classes, handled differently. Collapsing them is
the usual source of both silent failures and alarming dialogs.

**Class 1 — Expected outcomes.**
A repository is unavailable; a required Package is missing; a port is in use; a
configuration value is invalid; a dependency is unsatisfied. These are described
by the specifications as reportable conditions, not as errors.

They are represented as **outcomes of the operation**, carried back to the caller
as part of the result, surfaced in the UI as a state the user can act on, and
logged at an informational or warning level. They never travel as exceptions and
never reach a global handler.

**Class 2 — Operational failures.**
An extraction fails; a process will not start; a file is locked; a download is
interrupted. The operation cannot complete.

The active workflow (Rule 6) stops at the failed step, performs the recovery its
workflow defines, reports what completed and what did not (Rule 13), records the
attempt in Operation History, and returns a failure result. The user sees what
failed, on which component, and what the environment's state now is. Technical
detail goes to the log only.

**Class 3 — Defects.**
Anything unanticipated. These are caught by the global handlers established in
Phase 1 on all three failure channels: the UI thread, non-UI threads, and
unobserved asynchronous operations.

The failure is logged in full, the user receives a generic message plus the log
location, and the application either continues or shuts down deliberately based
on whether state may be inconsistent. A defect reaching a global handler is
treated as a bug to be fixed, not as normal operation.

## 8.3 Rules

1. **No silent failure.** Swallowing an exception without logging is a defect. If
   a failure is genuinely tolerable, it is logged with the reason it is
   tolerated.
2. **Handle at the point of decision.** A failure is handled where something can
   actually be decided about it — usually the module workflow — not re-wrapped at
   every layer it passes through.
3. **Report partial completion explicitly.** Rule 13's requirement is that a
   partially configured environment is never left *unreported*. Every workflow
   that modifies state can therefore describe what it completed.
4. **User messages carry no internals.** No paths, stack traces, connection
   strings or command lines in the UI (`11`, Security and Usability). They belong
   in the log.
5. **Destructive and environment-modifying operations require explicit
   approval.** `07` mandates this for repairs; the same discipline applies to
   package removal and to project removal that deletes files.
6. **Cancellation is not failure.** Long operations are cancellable, and a
   cancelled operation reports as cancelled with a defined resulting state.
7. **Validation precedes modification.** Configuration is validated before it is
   applied (`05-CONFIGURATION_SYSTEM.md`); required Packages are verified before
   a Project starts (`04`, `05-ENVIRONMENT_SYSTEM.md`).

---

# 9. Logging Strategy

## 9.1 Requirements Being Satisfied

- `02` — a Logging Manager module receiving events from all modules.
- `10` — structured logging; logging technology is implementation-defined.
- `11` — record important operational events for troubleshooting.

## 9.2 Architecture

Three layers, so that `10`'s "implementation-defined" remains true:

1. **Abstraction layer.** Every module logs through a logging abstraction it
   receives by injection. No module references a logging product. Replacing the
   product changes only the composition root.
2. **Sink layer.** Configured once in the composition root, before any other
   subsystem starts, so that failures during startup are already captured.
3. **Consumption layer.** Log files on disk. Whether the application also
   presents an in-application log view is a UI decision, excluded from `08`.

## 9.3 What Is Logged

Driven by `11`'s "important operational events":

- Application lifecycle: start, configuration loaded, storage opened, shutdown.
- Every Package operation: start, outcome, affected package and version.
- Every Project operation: start, stop, restart, registration, removal.
- Every Service state transition.
- Every repository interaction and its outcome.
- Every diagnostic run and its findings.
- Every repair execution, its approval, and its verification result.
- Every configuration validation rejection.
- All Class 2 and Class 3 failures from Section 8.

## 9.4 Rules

1. **Structured, not interpolated.** Events are recorded with named properties
   (operation, component, version, outcome, duration) so that logs are
   searchable. Formatting values into a message string destroys this and is
   prohibited.
2. **Levels carry meaning.** Developer detail, domain events, handled-but-abnormal
   conditions, failed operations, and fatal conditions are distinct levels. If
   every event is logged at the same level, the log carries no information.
3. **Log once, at the point of handling.** One failure logged at five layers
   reads as five failures.
4. **Bounded on disk.** Rolling files with a retention limit. An unbounded log is
   a defect, not a feature.
5. **Never beside the executable.** Logs live under the user's local application
   data directory.
6. **No sensitive content.** No credentials, tokens, or user secrets — `11`,
   Security.
7. **Logging never breaks the application.** A failure to write a log entry is
   contained and never propagates into an operation.

Note that `02` defines the Logging Manager as receiving events *from all
modules*, which the injected-abstraction approach satisfies. Whether `02`
additionally intends a queryable in-application operation log distinct from the
Operation History table in SQLite is not stated — `14` CR-12.

---

# 10. Dependency Injection Strategy

## 10.1 Purpose

Rule 2 requires independent modules communicating through well-defined
interfaces, and prohibits direct dependencies between unrelated modules.
Dependency injection is how that is enforced at construction time rather than by
convention.

## 10.2 Composition Root

There is exactly one composition root: the WPF application's startup path in
`DevServer.App`. It is the only place in the solution that:

- names concrete implementation types,
- decides service lifetimes,
- knows the full module graph.

No other type resolves services from the container at runtime. Service-location
scattered through the code hides dependencies from the compiler and from readers,
and makes modules untestable in isolation — both of which conflict with Rule 2
and with `11`'s maintainability requirements.

## 10.3 Registration Organization

Registration is grouped per project so that each project declares its own
services and the root simply composes the groups:

| Group | Registers |
|---|---|
| Core services | Module workflows and domain services that have no platform dependency |
| Package services | Catalog loading, template validation, generic operation engine |
| Infrastructure services | Persistence, configuration store, file system, process, transport, logging sinks |
| Application services | Navigation, dialogs, notifications, theming |
| ViewModels | One registration per ViewModel |

This keeps the root readable as the application grows and prevents one project's
implementation details from appearing in another project's registration.

## 10.4 Lifetime Rules

Lifetimes are chosen deliberately, because a wrong lifetime is a correctness bug,
not a performance detail.

| Lifetime | For | Rationale |
|---|---|---|
| Singleton | Stateless services and services owning a single application-wide resource: configuration service, logging, catalog, navigation, dialog service, theme service | One instance, shared, cheap to resolve |
| Transient | Units of work: an individual package operation, a diagnostic run, a repair execution, a database unit of work | Each carries its own state and must not leak into the next execution; also required for Rule 12's predictability |
| Per-window / per-view | ViewModels bound to a view instance | A ViewModel must not survive its view and must not be shared between two open views |

Rules:

- **Database connections are never singletons.** They are opened, used, and
  disposed per operation.
- **Anything that owns unmanaged resources, timers, or subscriptions is
  disposable**, and the container's disposal is respected — a ViewModel that
  leaves the navigation stack while still subscribed is a leak, which `11`
  ("avoid unnecessary resource consumption") forbids.
- **Constructor injection of abstractions only.** A module that takes a concrete
  implementation in its constructor has bypassed Rule 2.
- **No circular constructions.** A cycle in the object graph is a symptom of a
  module-boundary error and must be resolved by correcting the boundary, not by
  deferring resolution.

## 10.5 Testability Consequence

Because every module receives its dependencies as abstractions, each of the nine
modules can be exercised without the platform: storage, transport, processes and
the file system can all be substituted. This is what makes the acceptance
verification of `12` feasible below the UI level.

---

# 11. MVVM Strategy

`10-TECHNOLOGY_STACK.md` mandates WPF with MVVM. `08-APPLICATION_WORKFLOW.md`
excludes UI layout and navigation from specification, so this section defines
responsibility boundaries only — not screens.

## 11.1 Responsibility Boundaries

| Layer | Contains | Never contains |
|---|---|---|
| **View** (XAML + minimal code-behind) | Layout, bindings, styles, templates, purely visual behavior. Code-behind limited to view wiring — initialization, focus, scroll position. | Business logic, module calls, application state, decisions |
| **ViewModel** | UI state, commands, orchestration of module calls, presentation formatting, validation feedback, busy and error state | Any UI framework type — windows, dialogs, message boxes, brushes. Any domain logic that belongs to a module |
| **Model** (Core domain + module contracts) | Domain concepts, rules, workflows | UI concerns, change-notification obligations imposed by binding, dispatcher awareness |

The Model layer here is `DevServer.Core` and the module contracts it defines.
ViewModels consume modules only through those contracts.

## 11.2 Rules

1. **One ViewModel per view**, plus shared base types for common state (busy,
   error, title).
2. **User actions are commands, not event handlers.** A command is bindable,
   testable, and can express whether it is currently allowed. An action wired
   directly to a code-behind event handler is none of those.
3. **ViewModels never reference UI types.** Confirmation prompts, file pickers,
   and navigation go through injected services. This matters concretely here:
   `07` requires explicit user approval before a repair, and if that approval is
   a direct dialog call inside the ViewModel, the destructive path becomes the
   one path that cannot be tested.
4. **Domain objects are not bound directly to editable UI.** ViewModels expose
   presentation-shaped state, so binding requirements do not contaminate the Core
   (which would violate Rule 3's spirit and Rule 1).
5. **The UI thread is never blocked.** All module operations are asynchronous;
   the UI shows progress and offers cancellation for long operations (`11`,
   Performance: remain responsive).
6. **UI-bound collections are mutated on the UI thread.** Results computed in the
   background are marshalled before they reach a bound collection.
7. **Long operations report progress and are cancellable**, so the user is never
   trapped in an unresponsive state.
8. **No visual values are hardcoded in views.** Colors, sizes, spacing and radii
   come from the design system resources, so that **theming** works by
   construction rather than by patching (`11`, Usability: consistent user
   experience).
9. **Display scaling is a separate mechanism.** Design tokens make a value
   replaceable, not scalable — a token holding a fixed size is as wrong at 150%
   as a literal would be. Correct scaling requires per-monitor DPI awareness
   declared in the application manifest, vector rather than raster iconography,
   and verification at 100%, 125% and 150% including a monitor change while the
   window is open (`14` Section 7.2, rule 11). Revision 1.0 folded this into
   rule 8 and thereby claimed it for free; it is slices 1.9 and 6.3.
10. **Layout direction and culture are structural** (`14` Section 7.2, rule 12,
    and C48). No view encodes a direction; direction and culture are applied once
    at the shell root before any view is constructed; no user-facing string is
    embedded in a view or ViewModel; machine-readable values — paths, versions,
    ports — stay culture-invariant and left-to-right.
11. **Both Light and Dark themes exist from Phase 1**, because retrofitting theme
    support after the views exist means revisiting every view.

## 11.3 View-to-ViewModel Association

A single-window shell hosts the current ViewModel; views are associated with
ViewModels declaratively, and switching is performed by a navigation service. The
consequence that matters architecturally: no ViewModel ever creates or references
a window, so `08`'s exclusion of navigation and window structure from the
specification remains an implementation decision rather than an architectural
one.

---

# 12. Startup Sequence

This sequence is the one in `14` Section 14.2. It is reproduced here because the
plan schedules it — stages 1–6 in slice 1.4, and each later stage with the slice
that owns it — not because this document defines it: **`14` is authoritative and
any change is made there first** (Rule 15).

Revision 1.0 of this document listed the container at step 8, after configuration
and storage. That could not be implemented: configuration and storage services
are resolved *from* the container, so building them beforehand means constructing
them twice — a second settings instance and a second connection to the
operational store, which is a Rule 12 defect rather than an implementation
detail. Path *resolution* likewise has to precede logging, because the log
location is derived from it, though directory *creation* can follow. The order
below is the corrected one.

| # | Stage | Purpose | Failure policy |
|---|---|---|---|
| 1 | Process start | The application process begins. Whether a second instance is permitted is `14` CR-18 | — |
| 2 | Global error handling established | All three channels hooked before any other work: user-interface thread, background threads, unobserved asynchronous operations | Fatal — without this, nothing later can be reported |
| 3 | Application paths resolved | Locations derived from the platform's user folders. Pure resolution, no disk access, which is what lets logging be configured from the result | Fatal |
| 4 | Logging established | Sink configured, rolling and retention applied, application start recorded | Degraded — the application continues without file logging and says so |
| 5 | Writable directories created and verified | Configuration, data, cache and log directories created if absent. Nothing is ever written to the installation directory | Fatal — an application that cannot write cannot record what went wrong |
| 6 | Dependency graph composed | All registrations applied, lifetimes set, graph built and validated. Stages 2–5 register their already-built objects as ready instances; nothing is constructed twice | Fatal — a missing registration is a defect |
| 7 | Application Configuration loaded and validated | Load, validate, reject invalid values (`05-CONFIGURATION_SYSTEM.md`) | Degraded — defaults apply, the invalid file is preserved for diagnosis and not applied, the user is notified. Startup never fails because of a settings file |
| 8 | Language and theme applied | From Application Configuration, before anything is shown, so no other language or theme is briefly visible and any later message appears in the user's own language | Degraded — defaults apply |
| 9 | Operational storage opened | Store opened or created; schema version checked and brought current transactionally. Whether the open is exclusive depends on `14` CR-18 | Fatal — the application cannot function without operational storage |
| 10 | Declarative catalog loaded | Package Templates and Repository Definitions read and validated. *Phase 2 onwards; Phase 1 has no catalog* | Degraded per declaration — an invalid declaration is excluded and reported, the rest stay usable (`14` CR-10) |
| 11 | Shell presented | The main window appears in an empty or skeleton state | Fatal if it cannot be presented |
| 12 | Deferred load | Registered Projects, installed Packages and current status load asynchronously, with visible progress | Degraded — failures appear in the interface as reportable conditions, not as startup failures |

No environment scanning, repository access or package discovery runs before stage
11 — `11` requires the application to start within an acceptable time, and work
that can wait, waits.

**Shutdown.**
Running operations are cancelled or allowed to complete safely; state is
persisted; log buffers are flushed. What happens to services started by the
application when it exits is not specified anywhere in `00`–`12` and is blocking
for Phase 3 — `14` CR-4.

---

# 13. Package Lifecycle

This section describes the flow of a Package from discovery to usage, as defined
by `03-PACKAGE_SYSTEM.md`, `06-REPOSITORY_SYSTEM.md` and
`08-APPLICATION_WORKFLOW.md`. The states used are exactly those of `03`:
Available, Downloading, Installed, Ready, Running, Updating, Repairing, Failed,
Removed.

## 13.1 Stage 1 — Definition

A Package exists in the system first as a **declaration**: identity, name, type
(Runtime, Web Server, Database Server, Development Tool, Command Line Tool),
available versions, dependencies, and the steps its operations require. This
declaration is data, not code (Rule 3, Rule 4).

The detailed content of that declaration requires its own specification — `14`
CR-1 — and must be demonstrated against three dissimilar tools before it is
approved (slice 2.0, `14` Section 2.2). A declaration never carries a command
line or a script for the application to run; it is interpreted into generic
steps, never executed (`14` C47).

## 13.2 Stage 2 — Discovery

Two independent discovery paths, both required by the specifications:

- **Repository discovery** (`06`): the user searches configured repositories; the
  system reports available Packages and their versions.
- **Existing-installation discovery** (`03`): the system detects supported tools
  already installed on the operating system and registers them **without
  requiring reinstallation**.

A Package discovered but not installed is *Available*. The detection method for
existing installations is not specified — `14` CR-17.

## 13.3 Stage 3 — Selection

The user selects a Package and a supported version (`08`, Workflow 2). Before
proceeding, the system verifies declared dependencies and rejects known
incompatible combinations where compatibility information is available (`03`).

## 13.4 Stage 4 — Retrieval

The Repository Manager retrieves the artifact — from the Official Repository or
from the Local Cache Repository, or the Package is sourced from an existing local
installation (`03`, Package Source). State: *Downloading*.

Retrieval only makes the artifact available. It does not install, configure or
start anything — `06` forbids the Repository System from doing so.

Retrieved artifacts are verified for integrity before use — and "verified" has a
defined meaning (`14` Section 12.5): the transport is authenticated and
encrypted, the expected hash or signature comes from a source trusted
independently of the declaration that supplied the download location, and nothing
is unpacked, executed or placed in an installation location before that check
passes. A declaration carrying both the location and its own expected hash proves
nothing. What the trusted source is depends on `14` CR-6.

A repository failure is reported and must not corrupt already-installed Packages
(`06`).

## 13.5 Stage 5 — Installation

Installation runs through the Rule 6 workflow: preconditions verified, artifact
placed in its versioned location, package configuration initialized from its
declared defaults, package registered in operational storage, result verified.
States: *Installed* then *Ready*.

If a step fails, the workflow stops, performs its defined recovery, reports what
completed and what did not (Rule 13), and the Package is *Failed* rather than
silently half-installed.

Installation is version-isolated: installing a version must not disturb another
installed version of the same Package (`03`, multiple versions; `12`, regression).

The installation mechanism itself — archive extraction versus vendor installer,
and whether elevation is required — is not specified: `14` CR-3 and CR-13. CR-13
is blocking for **Phase 1**, not Phase 2, because elevation determines the
application manifest and the process model.

Before any step that modifies state the operation did not create, the prior state
is captured through the restore-point mechanism of slice 2.6, so a failure
mid-installation can restore it (`14` C43, CR-23).

## 13.6 Stage 6 — Usage

A *Ready* Package is available to Projects and Environments. For Packages that
expose a controllable service, the Service Manager can start it — state
*Running* — and stop it. Packages report their current status and version on
request (`03`, Responsibilities).

## 13.7 Stage 7 — Update

Per `08`, Workflow 6: available versions detected, version selected, update
performed, result reported. State: *Updating*, then *Ready* or *Failed*.

Rule 16 applies: an update should preserve existing Projects and Configurations
wherever possible.

**Scheduled in Phase 4, not Phase 2.** The first step of this workflow is
detecting the available versions, and version listing is a Repository capability
that Phase 4 delivers (`09`). Requiring it as a Phase 2 exit criterion — as
revision 1.0 did — forces half a Repository Manager into Phase 2, which is the
rework R5 exists to prevent. It is slice 4.5.

## 13.8 Stage 8 — Repair

Repair follows the same Rule 6 workflow discipline. State *Repairing*, then
verification of whether the reported issue was resolved (`07`, Validation) — by
re-running the detection rule that produced the finding, never by trusting the
repair's own report.

A repair that modifies the environment requires explicit user approval beforehand
(`07`, Repair Approval). The approval contract is **declared in
`DevServer.Core`** and realized in the presentation layer (Section 4.3); the
workflow obtains it, so a refusal can be exercised in a test and a repair cannot
proceed on the assumption that someone asked first.

## 13.9 Stage 9 — Removal

Before removal, the system checks whether another Package depends on the target
and notifies the user if so (`03`, Package Removal). Removal must not affect
unrelated Packages. State: *Removed*.

Whether removal deletes the installed files from disk, and what happens to the
Package's configuration and to Projects referencing it, is not specified — `14`
CR-14.

What removal acts on is settled: the **installation record** written when the
Package was installed (Section 7.2), not whatever the declaration says today.

## 13.10 Cross-Cutting

Every stage transition is recorded in Operation History (SQLite, per `10`) and
logged (Section 9). Every stage reports its outcome. No stage bypasses its
workflow (Rule 6).

---

# 14. Project Lifecycle

Derived from `04-PROJECT_SYSTEM.md`, `05-ENVIRONMENT_SYSTEM.md` and
`08-APPLICATION_WORKFLOW.md`. States are exactly those of `04`: Registered,
Running, Stopped, Failed.

## 14.1 Stage 1 — Registration or Import

The user registers a new Project or imports an existing one (`08`, Workflow 3).
The Project's identity is established: unique identifier, name, location, type,
status.

**Importing must not modify the project files** (`04`, Project Discovery). This
is a hard constraint on the implementation: the import path is read-only with
respect to the user's source tree.

## 14.2 Stage 2 — Type Identification

The system identifies the project type from its standard structure where
possible; where identification cannot be completed automatically, the user
selects the type manually (`04`, Project Identification).

## 14.3 Stage 3 — Environment Association

Every Project references one Environment (`05-ENVIRONMENT_SYSTEM.md`). Multiple
Projects may reference the same Environment when compatible. The Environment
declares the required Packages and their configuration.

The compatibility criterion, and the module that owns this responsibility, are
undetermined — `14` CR-15 and CR-2. The work is scheduled regardless of the owner
(Section 4.2, slice 3.4).

## 14.4 Stage 4 — Configuration

The Project maintains its own configuration, independent of every other Project
(`04`, `05-CONFIGURATION_SYSTEM.md`). Changes to one Project never affect
another. The storage location of that configuration is `14` CR-5.

## 14.5 Stage 5 — Validation

Before the Project starts, the system verifies that the required Packages and
Configuration are available (`04`; `05-ENVIRONMENT_SYSTEM.md`, Environment
Validation). If validation fails, the detected problems are reported and the
Project does not start.

Validation produces one of three outcomes — Ready, Incomplete or Invalid — but
those are **validation outcomes, not the Environment's full state set**. An
Environment also has running and stopped states, which `05-ENVIRONMENT_SYSTEM.md`
defines and which revision 1.0 of this document omitted. Slices **3.4 and 3.9**
implement all five between them — 3.4 the validation outcomes, 3.9 the running
and stopped states, because those depend on service control (slice 3.8) and
cannot be built before it. Omitting two states made the Environment look like a
validator rather than a lifecycle.

## 14.6 Stage 6 — Start

Per `08`, Workflow 4: required Packages verified, project configuration verified,
required components started, project status reported. State: *Running*, or
*Failed* with a report of what started and what did not (Rule 13).

What "start required components" entails for each project type is declared by the
Environment and the Package templates, not decided by the Core (Rule 3). The
extent of that responsibility — in particular whether it includes writing web
server configuration or modifying system-level host resolution — is not specified
and is blocking for Phase 3: `14` CR-16. It is the same question CR-13 asks from
the elevation side, and the two are answered together (`14` C46).

## 14.7 Stage 7 — Running

The Project reports its status. Services it depends on are observable through the
Service Manager. Diagnostics can be run against it (`07`).

## 14.8 Stage 8 — Stop and Restart

Stop halts **all components started for that Project** (`08`, Workflow 5) — and
only those. A component shared with another running Project must not be stopped
out from under it; this constraint follows from the requirement that Projects are
managed independently (`04`, `09` Phase 3 completion criteria). State: *Stopped*.

Restart is stop followed by start, through the same workflows.

## 14.9 Stage 9 — Removal

Removing a Project from the application **does not delete the project files
unless the user explicitly requests it** (`04`). The Project's registration and
its configuration are removed from the application's storage.

## 14.10 Cross-Cutting

Every operation is logged and recorded in Operation History. Every failure is
reported with its affected component. No operation modifies the user's source
files as a side effect.

---

# 15. Risk Analysis

Risks are ordered by expected impact on Version 1 delivery.

## R1 — Unspecified environment-modification boundary

**Risk:** the specifications require starting projects, repairing environments
and resolving port conflicts, but never state how far the application may modify
the machine — service registration, web server configuration files, system host
resolution, or elevation.
**Impact:** high. This determines the Service Manager, Repair Manager and Project
start design. Guessing wrong invalidates work across three modules.
**Mitigation:** `14` CR-3, CR-13 and CR-16 are blocking — and **CR-13 was moved
forward to Phase 1**, because elevation determines the application manifest and
the process model, which are Phase 1 artifacts. Answering it in Phase 2 means
either shipping a manifest chosen by accident or reworking the foundation.
Design the Service Manager contract so the control mechanism stays an
implementation detail behind it, limiting the blast radius of a late answer.

## R2 — Package declaration format underspecified

**Risk:** `03-PACKAGE_SYSTEM.md` explicitly excludes package implementation, and
`10` names "Package Templates" without defining them. The template format is the
load-bearing element of the whole Rule 3 / Rule 4 design.
**Impact:** high. A format designed ad hoc during Phase 2 will be discovered to
be insufficient in Phase 4 or 5, when repository retrieval and repair place new
demands on it.
**Mitigation:** `14` CR-1 requests a dedicated specification before Phase 2, and
**slice 2.0 makes it falsifiable**: the format must be shown expressing install,
update, repair, remove, discovery and diagnostics for three deliberately
dissimilar tools — an archive, a tool needing initialization before it will run,
and a vendor installer — with no tool-keyed branch and no free-form command to
execute. If it cannot, the closed-set outcome of `14` Section 2.2 applies and
Sections 2.2, 5.6 and 18.3 of `14` are corrected before Phase 2 continues.
Designing against install alone and discovering the gap in Phase 5 is the failure
this risk describes.

## R3 — Storage-ownership gap for Project and Package configuration

**Risk:** `10`'s storage rules require exactly one authoritative location per
datum, but Project Configuration and Package Configuration are assigned to
neither store.
**Impact:** high. A wrong choice produces duplication across SQLite and JSON,
which `10`'s acceptance criteria explicitly prohibit — an acceptance failure, not
a preference.
**Mitigation:** `14` CR-5 is blocking for Phase 3. Until answered, the
configuration contract is defined in the Core without binding it to a store, so
the decision affects only the Infrastructure implementation.

## R4 — Environment ownership is undefined

**Risk:** `05-ENVIRONMENT_SYSTEM.md` defines a full subsystem with no owning
module in `02-SYSTEM_ARCHITECTURE.md`, while Rule 1 requires exactly one owner.
**Impact:** medium-high. Every Project references an Environment, so this cannot
be deferred past Phase 3.
**Mitigation:** `14` CR-2 is blocking for Phase 3. Phases 1 and 2 are unaffected.
The work is **scheduled as slice 3.4 regardless of the answer** — CR-2 decides
the owner, not whether five operations and five states have to be built. Revision
1.0 left them out of every phase, which understated Phase 3 by a large slice.

## R5 — Phase 2 depends on a source that Phase 4 delivers

**Risk:** Phase 2 requires package installation; Phase 4 delivers the Repository
System.
**Impact:** medium. Mishandled, it causes rework of Phase 2 in Phase 4.
**Mitigation:** define the retrieval contract in the Core during Phase 2 and
implement the full Repository System behind that same contract in Phase 4, so
Phase 2 code is extended rather than rewritten. Confirmation is `14` CR-22 —
which had to be **restored**: it existed as a blocking question in revision 1.0
and was lost when `14` consolidated the question list, leaving Phase 2 gated on a
decision no register contained.

Second half of the mitigation: **package update moved to Phase 4** (slice 4.5).
It is the one Package Management capability that genuinely cannot be built before
version listing exists, and requiring it as a Phase 2 exit criterion converted
this risk from mitigated into guaranteed.

## R6 — Scope creep through "obvious" additions

> **Narrowed 2026-12-22 by the owner (CR-51).** Virtual hosts and local HTTPS are Version 1
> scope now (`01` 1.1). Opening a terminal was already accepted (`21`, decision 11). The risk
> itself stands for everything else.

**Risk:** local development tooling invites adjacent features — virtual hosts,
SSL certificates, database clients, terminal integration. Rules 9 and 10 forbid
them in Version 1.

Revision 1.0 also listed "mail catching" here, which was wrong: `03-PACKAGE_SYSTEM.md`
names Mailpit as an example of a Version 1 Package. Rejecting a capability the
specification requires is the same defect as adding one it does not — the test is
`01`'s scope list, not intuition about what sounds adjacent.
**Impact:** medium; historically the most common cause of a Version 1 that never
ships.
**Mitigation:** every proposed capability is checked against `01`'s Version 1
scope list and Rule 9's four questions before any code is written. Anything that
fails is recorded for a future version, not implemented.

## R7 — External artifacts are untrusted input

**Risk:** package artifacts are downloaded and then executed or extracted.
Extraction paths, download URLs, and project paths all originate outside the
application. `11` requires input validation, avoiding execution of untrusted
content, and protecting application data.
**Impact:** high if mishandled — this is the class of defect that turns a
developer tool into an attack vector on the developer's machine.
**Mitigation:** the trust chain of `14` Section 12.5, in full — authenticated
encrypted transport with no downgrade path; the integrity reference obtained
from a source trusted independently of the declaration that supplied the download
location; verification before extraction, execution or placement; extraction
paths resolved and confirmed to remain inside their intended root; external
commands invoked with separated arguments rather than composed strings; and no
declaration carrying a command line for the application to run (`14` C44–C47).
`14` CR-6 defines what the trusted source is.

The severity of this risk depends on CR-13. If the application runs elevated,
every one of these controls is the difference between a package manager and a
remote-code-execution path that the developer installed deliberately.

## R8 — Environment probing is inherently unreliable

**Risk:** detecting existing installations, port conflicts and service
availability depends on machine state that varies widely, and false results
damage trust in diagnostics more than missing features do.
**Impact:** medium.
**Mitigation:** diagnostics report what was observed, with severity, and never
assert a conclusion they cannot support; repairs are proposed, never performed
without explicit approval (`07`); every detection rule is verifiable and
deterministic (Rule 12).

## R9 — .NET 10 toolchain availability

**Risk:** `10` mandates .NET 10 LTS; the development machine and the target
machines must have the corresponding SDK and runtime.
**Impact:** medium — blocks Phase 1 entirely if absent.
**Mitigation:** the SDK was verified before Phase 1 (`14` CR-20, answered).
Distribution mode — framework-dependent versus self-contained — affects end users
and is part of `14` CR-8, now blocking for Phase 6 and scheduled as slice 6.4.

## R10 — Long-running operations degrading the UI

**Risk:** installation, extraction, retrieval and diagnostics are slow.
Performed carelessly they freeze the interface, violating `11`'s responsiveness
requirement.
**Impact:** medium.
**Mitigation:** all module operations asynchronous end-to-end and cancellable;
progress reported; no blocking waits on the UI thread; deferred loading after the
shell is visible (Section 12).

## R11 — Rule 3 erosion over time

**Risk:** the fastest fix for a per-tool problem is a per-tool branch in shared
code. Each one is small; together they dissolve Core independence.
**Impact:** medium-high, and it accumulates silently.
**Mitigation:** the project structure makes it hard by construction — the Core
cannot reference the platform. That covers technology leakage but **not** the
tool-name form of this risk, which the compiler cannot see. Slice 1.5 therefore
adds an executable check that scans `DevServer.Core` **and `DevServer.Packages`**
for the name of any tool named in `03`, and fails the build on a single
occurrence. Both layers, because the Packages layer is where a per-tool branch is
most tempting (`14` §5.6). Revision 1.0 made this a review
question, which is precisely the mitigation this risk says does not work:
"each one is small; together they dissolve Core independence" describes something
no reviewer catches one commit at a time.

## R12 — Acceptance drift between implementation and specification

**Risk:** `12` requires implementation to remain consistent with the approved
documents, and `09` requires no future-version features.
**Impact:** medium — discovered late, it forces removal of finished work.
**Mitigation:** each phase closes with a specification-conformance review plus a
regression pass, rather than deferring all verification to Phase 6. The
structural half of that review is automated (slice 1.5), because `14` Section
20.4 requires re-validation at every phase and a check performed by reading does
not survive six of them.

## R13 — No deliverable

**Risk:** nothing in the plan produced an installable artifact. Six phases ended
with a build output — unsigned, with the framework-dependent versus
self-contained choice never made, and with an Update Preferences setting pointing
at a self-update path that nothing implemented.
**Impact:** high, and it lands after the project believes it is finished. `09`'s
release criteria cannot be evaluated against an undefined deliverable, and the
first user to run an unsigned binary meets an operating-system warning rather
than the application.
**Mitigation:** `14` CR-8 is raised to blocking for Phase 6, and slice 6.4 is
scheduled with a verifiable exit condition — a signed installer that installs and
runs on a clean Windows 10 and a clean Windows 11 machine with no development
tooling present.

## R14 — Recovery required, never designed

**Risk:** Rule 13 requires safe recovery and `07` requires the environment to be
"preserved as safely as possible" on failure, but no document described any
mechanism. Repair edits configuration files and service state; preservation with
no captured prior state is a wish.
**Impact:** high. A repair that fails halfway — a configuration file replaced,
then the service refuses to restart — leaves the developer's environment worse
than the fault being repaired, with no way back. That is worse than shipping no
repair capability at all, because the user has already trusted it.
**Mitigation:** the restore-point mechanism is built in slice 2.6, before the
first operation that modifies anything, and its policy is `14` CR-23. `14` C43
makes it a constraint. Phase 5's exit condition requires the failure path to be
demonstrated, not only the success path.

## R15 — Privilege model decided too late

**Risk:** whether the application requires elevation, and how far it may modify
the machine, determines the application manifest, the process model, install
locations and whether services are registered with the operating system. These
are Phase 1 artifacts; the question was scheduled for Phase 2.
**Impact:** high. Answering "elevation required" after Phase 1 either forces the
whole application to run elevated — which then handles every downloaded artifact
with administrative privilege (R7) — or introduces a separate elevated helper,
which contradicts `14` Section 2.1 and reopens Sections 3, 4, 5, 14 and 15.
**Mitigation:** `14` CR-13 is moved to blocking for Phase 1 and answered together
with CR-16, which asks the same question from the Project-start side. `14` C46
requires the machine-modification boundary to be recorded before code crosses it.

---

# 16. Open Decisions

**This document no longer maintains a question list.** The single register of
open decisions for the project is `14-SOLUTION_ARCHITECTURE.md`, **Section 21**.

Revision 1.0 of this plan carried twenty questions numbered Q1–Q20. `14` Section
21 then consolidated them as CR-1 onwards and declared that it superseded them —
but this document was never updated, so two numbered lists existed with two
different blocking states. The practical consequence was not cosmetic: this
document's approval gate named **one** blocking question for Phase 1 (the SDK
check), while `14` named **four**. A developer opening the file called
"Implementation Plan" — the natural place to look — would have started Phase 1
with the language and right-to-left decision still open, which is a structural
property of every view and cannot be retrofitted.

One question was lost outright in that consolidation: **Q7, the Phase 2 package
source**, marked blocking here and absent from `14`. It is restored as **CR-22**.

Mapping from the retired numbering, for anyone reading an older revision or a
commit message that cites a Q number:

| Retired | Now | Subject | Blocking |
|---|---|---|---|
| Q1 | CR-20 | Platform toolchain | Phase 1 — **answered** |
| Q2 | CR-2 | Environment System ownership | Phase 3 |
| Q3 | CR-5 | Store for Project and Package configuration | Phase 3 |
| Q4 | CR-3 | Service control mechanism | Phase 3 |
| Q5 | CR-4 | Service lifetime on application exit | **Phase 1** and Phase 3 |
| Q6 | CR-6 | Definition of the Official Repository | Phase 2 |
| **Q7** | **CR-22** | **Package source during Phase 2** | **Phase 2 — restored** |
| Q8 | CR-7 | Scope of the Language setting | Phase 1 — **answered** |
| Q9 | CR-1 | Package declaration format | Phase 2 |
| Q10 | CR-12 | Operation History versus the log | **Phase 2** — raised |
| Q11 | CR-11 | Logging library approval | Phase 1 — **answered** |
| Q12 | CR-19 | Data-access approach | No |
| Q13 | CR-18 | Single instance | **Phase 1** — raised |
| Q14 | CR-9 | Automated test project | Phase 1 — **answered** |
| Q15 | CR-17 | Existing-installation detection method | **Phase 2** — raised |
| Q16 | CR-13 | Administrator privileges and machine boundary | **Phase 1** — raised |
| Q17 | CR-14 | Package removal semantics | **Phase 2** — raised |
| Q18 | CR-15 | Environment compatibility criterion | Phase 3 |
| Q19 | CR-16 | Meaning of "start required components" | Phase 3 |
| Q20 | CR-8 | Distribution, installation and self-update | **Phase 6** — raised |
| — | CR-10 | Invalid declaration policy at startup | No |
| — | **CR-21** | **Development Profiles — owner and definition** | **Phase 3 — new** |
| — | **CR-23** | **Restore-point policy** | **Phase 2 — new** |
| — | **CR-24** | **Environment-to-Project cardinality** — `05` says both "One Project" and "Multiple Projects" | **Phase 3 — new** |

**Rule going forward.** An ambiguity found while implementing is raised as a new
CR in `14` Section 21, never as a question here. Two registers produce two
answers, and the one nobody read is the one that gated the work.

**The Gate column in Section 5 is not a third register.** This defect has now
appeared twice, in the same shape both times: a slice names a request as its gate
while `14` Section 21 calls that request non-blocking, so the plan quietly
promotes a decision the register says can wait.

- Revision 1.1: slices named **CR-17** and **CR-14**.
- Revision 1.2: slice 1.14 named **CR-4** (listed for Phase 3 only) and slice 2.4
  named **CR-12** (listed as non-blocking) — while `14` §22 stated that every
  Phase 1 slice other than 1.15 could proceed. Two documents, two answers about
  what a developer could build that day.

Both times the resolution was to promote the request **in the register**, because
each genuinely gates its slice — not to drop the gate. Going forward: a gate named
on a slice must exist in Section 21 with the matching phase; if it does not,
Section 21 is corrected first. The check is mechanical and belongs in any review
of either document: read the Gate column, and confirm every entry against Section
21's Blocking column.

---

# Approval

**Status: revision 1.2 — corrected, awaiting re-approval.**

Phase 1 was implemented against revision 1.0. Revision 1.1 corrected what that
implementation and its review exposed. Revision 1.2 corrects what revision 1.1
introduced.

**What changed in revision 1.2**

| Section | Correction |
|---|---|
| Approval, 5.1 | **Blocking is per slice, not per phase.** Rev 1.1's wording froze all six phases at once, including Phase 1 which is already built, because every phase carried an open request |
| 5.1, 5.3 | **Two kinds of slice.** Rev 1.1 required every slice to be "observable in the running application" while roughly eighteen build no user-visible surface. Foundation slices now have a completion test they can actually meet |
| 5.1 | An **L** is now a slice that has not finished being planned unless the reason is stated. Rev 1.1 flagged twelve and split none |
| 5, Phase 1 | 1.2 (error handling) moved to second, matching `14` §14.2; 1.4 rescoped to container assembly and stages 1–6 — it had claimed all twelve stages, six of which belong to other slices; shutdown split out as 1.14 and gated on CR-4; **DPI manifest split out as 1.9 and moved before the design system**, freeing it from CR-13/CR-18; new 1.0 reconciles the existing code with this revision; **Status column** added, since Phase 1 exists on disk |
| 5, Phase 2 | Four missing capabilities added: **Operation History** (2.4), **approval contract** (2.5 — needed by removal in this phase, not Phase 5), **package status reporting** (2.12), **package repair** (2.13). CR-14 and CR-17 now appear at the phase head, matching the register |
| 5, Phase 3 | **Environment split in two**: identity/assignment/validation (3.4) early, activation and the running/stopped states (3.9) after service control — the single slice was unbuildable in its own position. New **Package Configuration** slice (3.6) |
| 5, Phases 4, 5 | Criteria that had been listed as slices folded back into the slices they belong to; both phases now correctly have no blocking requests of their own |
| 5, Phase 6 | 6.4 split into packaging/signing, clean-machine verification, and self-update — the last is a subsystem, not a line item |
| 5, all phases | A regression pass over earlier phases is now named in every exit condition, as §1.3 and R12 require |
| 11.2 | "and DPI scaling" removed from rule 8; display scaling and layout direction are now rules 9 and 10 |
| 16 | CR-14 and CR-17 corrected to blocking; a note that the Gate column is not a third register |

**Editorial pass closing revision 1.2** (applied before approval, after the third
review):

| Section | Correction |
|---|---|
| Phase 1 head, 16 | **CR-4 raised to Phase 1** as well as Phase 3. Slice 1.14 named it as a gate while the register listed it for Phase 3 only, and `14` §22 said every Phase 1 slice but 1.15 could proceed — the two documents disagreed about what could be built that day |
| Phase 2 head, 16 | **CR-12 raised to Phase 2.** Slice 2.4 named it while the register called it non-blocking, so nobody would have been asked the question that gates every state-modifying slice in the phase |
| 5.1, 5.3 | **A third slice kind — verification (V)** for Phase 6's review slices. Revision 1.2 gave them a foundation test requiring a later capability slice to consume them; there is no later phase, so the rule was unsatisfiable — the same defect it had just corrected, one phase over |
| 5.1, Phase 1–5 tables | Every **L** now states why it is not split, as §5.1 claims. Seven did not |
| 1.3, 5.1 | "Each slice carries its own view" narrowed to capability slices, and §5.1's circular citation of it removed |
| 2.9 | **CR-5 added as a gate**, with the interim rule: installation writes resolved defaults into the installation record, and independent Package Configuration begins at 3.6. Without this the slice had to invent a store, which §5.3 rule 4 forbids |
| 3.4, Phase 3 head | **CR-24** added — `05-ENVIRONMENT_SYSTEM.md` says both "One Project" and "Multiple Projects", and the cardinality is the storage shape |
| 1.0, 1.5, 1.9, 1.14 | Slice 1.0 trimmed to its one real item; 1.5 and 1.9 given the specifics found in the code; 1.14 corrected from "Not started" to partial |
| 1.5, R11, `14` §5.6 | The tool-name scan covers `DevServer.Packages` as well as the Core |
| Approval rule 4 | Phase closure also requires every slice complete and G14 passing |
| §7.1, §13.5, §14.5, §4.2, R5, R11, R12 | Seven slice references left stale by the renumbering, one of which had §7.4 and §13.5 naming different slices for the same mechanism. Duplicated "On slice 3.9" paragraph removed |

**What changed in revision 1.1**

| Section | Correction |
|---|---|
| Preamble, 16 | This document no longer maintains its own question list. `14` Section 21 is the single register. Revision 1.0's gate named one blocking question for Phase 1 while `14` named four — two registers, two answers |
| 16 | Q7 (Phase 2 package source) was lost in consolidation and is restored as CR-22 |
| 1.3, 5 | Phases are rebuilt as vertical slices, each carrying its own view. Revision 1.0 declared vertical slices and then listed views last in every phase |
| 5.1 | Every slice carries a rough size (S/M/L), which exposes the ones that were hiding a phase's work in one sentence |
| 5, Phase 1 | New slices: architecture conformance checks (1.2), localization (1.8), a real settings screen (1.12), manifest and process model (1.13). Exit condition is now something a user can observe, not "an empty shell" |
| 5, Phase 2 | New slices: declaration-format demonstration (2.0), a real catalog (2.2), restore-point mechanism (2.4). Exit criteria no longer include package update |
| 5, Phase 3 | New slices: Environment (3.4) and Development Profiles (3.9) — both were required and neither was scheduled |
| 5, Phase 4 | Package update moves here (4.6), where version listing exists |
| 5, Phase 5 | Exit condition requires the two negative cases: refused approval changes nothing, failed repair restores |
| 5, Phase 6 | New slice 6.4 — packaging, signing, verification on clean machines. Revision 1.0 produced no deliverable |
| 5.3 | A single definition of done, applied to every slice |
| 2.2, 2.3, 2.4, 6.1, 6.2 | Aligned with the repository as it exists and with the decisions `14` CR-9, CR-11 and CR-20 already recorded |
| 4.2 | Environment work is scheduled even though CR-2 is open; the owner is the open question, not the existence of the work |
| 4.3 | The repair-approval contract moves from the App project to the Core. In the App it was unreachable by the workflow that needs it |
| 7.2, 7.4 | The installation record; restore points before modification |
| 12 | Startup sequence corrected to match `14` Section 14.2 — the container cannot come after the services resolved from it |
| 14.5 | Environment has five states, not the three validation outcomes |
| 15 | R6 no longer rejects mail catching, which `03` requires. New risks R13 (no deliverable), R14 (recovery never designed), R15 (privilege model decided too late) |

**Approval gate**

1. This plan is approved at this revision.
2. `14-SOLUTION_ARCHITECTURE.md` is approved at the matching revision.
3. **A slice may not begin** until every clarification request it names in its
   Gate column is answered.
4. **A phase may not be closed** until every request `14` Section 21 marks
   blocking for it is answered, its exit condition is demonstrated, **every slice
   listed for it is complete, and gate G14 passes.**

   The last two conditions matter because an exit condition describes
   user-visible behavior, and a phase can satisfy one while foundation slices
   remain unbuilt. Phase 1 meets its exit condition on disk today with the
   conformance checks incomplete; closing it in that state would carry every
   later phase under the review-only exception of Section 5.3 rule 2 — the
   unenforced condition R11 calls erosion.

Revision 1.1 stated rule 3 as "no work inside a gated phase may start". Once
CR-13, CR-18 and CR-8 were raised, every one of the six phases carried an open
request, so the literal reading suspended the entire project — including work
already finished on disk. Gating exists to stop work that would be built on an
unanswered question, not to stop everything.

**Phase 1 is not closed, and most of it is done.** Its originally blocking
requests — CR-7, CR-9, CR-11, CR-20 — are answered. What remains:

| Slice | State | Blocked? |
|---|---|---|
| 1.0 | Stale comment in `App.xaml.cs` asserting the architecture needs a correction that has since been made | **No — start now** |
| 1.5 | Partial: project references and a Core-only tool-name scan exist; module edges, layer rules and the Packages scan do not, so G14 fails | **No — start now** |
| 1.9 | DPI awareness in the manifest — and `ApplicationHighDpiMode` in the csproj is a WinForms property doing nothing | **No — start now** |
| 1.14 | Shutdown sequence, partial: `OnExit` covers stages 1, 5 and 8–9; stages 2–4 and 6 are missing | Yes — CR-4 |
| 1.15 | Elevation posture and single instance | Yes — CR-13, CR-18 |

Everything else in Phase 1 is built. **Three slices are unblocked and can be
started today**; two wait on three decisions. Until CR-13 and CR-18 are answered,
the application manifest, the process model and the store-opening behavior are
provisional.

**Standing rule.** If approval requires changes to this plan, the plan is
corrected first and code follows the corrected plan (Rule 15 — Documentation
First). Where the code and this plan disagree, the plan is corrected — the
divergence is not recorded in a comment and left there.
