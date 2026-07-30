# 13 - Implementation Plan

Version: 1.0
Status: DRAFT — AWAITING APPROVAL

---

# Preamble

This document describes **how** Version 1 will be implemented according to the
approved specification documents `00` through `12`.

Binding constraints on this document:

- It does **not** define requirements. Requirements live in `00`–`12`.
- It does **not** introduce features.
- It does **not** modify the architecture defined in `02-SYSTEM_ARCHITECTURE.md`.
- It contains **no implementation code**, no classes, no interfaces, no project
  files, and no database schema.
- Where the specifications are silent or ambiguous, no assumption is made. Every
  such point is recorded in **Section 16 - Questions**.

If any statement in this document conflicts with `00-ARCHITECTURE_RULES.md`, that
document takes precedence and this document must be corrected.

Implementation must not begin until this document is approved and the blocking
questions in Section 16 are answered.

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

**5. Verified, not assumed.**
Each phase ends with the acceptance checks that `12-TEST_ACCEPTANCE_SPECIFICATION.md`
defines for its capabilities, plus a regression pass over previously accepted
capabilities. A build result is read, not predicted.

## 1.4 What This Plan Deliberately Does Not Do

- It does not choose the internal design of individual classes.
- It does not define the user interface layout, navigation or visual design —
  `08-APPLICATION_WORKFLOW.md` explicitly excludes these.
- It does not define the Package metadata format in detail; it defines only where
  that format lives and who owns it. The detailed format requires its own
  specification (see Section 16).
- It does not plan any Version 2 capability.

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
DevServer.sln
├── src/
│   ├── DevServer.Core            (class library, platform-neutral)
│   ├── DevServer.Packages        (class library, platform-neutral)
│   ├── DevServer.Infrastructure  (class library, Windows)
│   └── DevServer.App             (WPF application, Windows — entry point)
└── tests/
    └── DevServer.Tests           (test project — pending approval, Q14)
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
its own scope and calls them implementation decisions. This project is therefore
proposed, not assumed — see Q14.

Depends on: all production projects.

## 2.4 Target Frameworks

Per `10-TECHNOLOGY_STACK.md`: C#, .NET 10 LTS, WPF, MVVM, Windows 10/11.

- `DevServer.Core`, `DevServer.Packages`: platform-neutral target — they must not
  be able to reach Windows-only APIs, which is part of how Rule 3 is enforced.
- `DevServer.Infrastructure`, `DevServer.App`: Windows target; `DevServer.App`
  enables WPF.

Availability of the .NET 10 SDK on the development machine must be confirmed
before Phase 1 begins (Q1).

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

4. **A dependency-direction check is part of the definition of done for every
   phase.** A violation is treated as a defect, not as a style issue.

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
is not specified anywhere in `00`–`12` and is a blocking question (Q4).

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

No assumption is made about which. This is a **blocking** question — Q2.

Until it is answered, the plan records the Environment responsibilities as
unassigned and does not schedule them into a phase.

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
| Dialog & Notification Services | User confirmation (including Repair Approval) and messages, so ViewModels stay free of UI types | App |

---

# 5. Implementation Order

The order is taken directly from `09-IMPLEMENTATION_ROADMAP.md`. Phases are not
reordered, merged or skipped.

## Phase 1 — Foundation

**Roadmap objectives:** project structure, core infrastructure, configuration
loading, logging foundation.
**Roadmap completion criteria:** the application starts successfully; core
infrastructure is operational.

Work:

1. Create the solution and the five projects with the dependency graph of
   Section 3, and verify the direction is enforced by the build.
2. Establish the composition root: dependency registration, service lifetimes.
3. Establish logging: structured logging, rolling files with retention, under the
   user's local application data directory — never beside the executable.
4. Establish global error handling: the three failure channels (UI thread,
   non-UI thread, unobserved task), so that no failure from this point forward is
   silent (`11`, Reliability).
5. Establish Application Configuration loading and validation, and persistence
   between sessions (`05-CONFIGURATION_SYSTEM.md`).
6. Establish operational storage: database location, creation, and schema
   versioning mechanism (schema content is defined later, per phase).
7. Establish the shell window, navigation service, and the design system
   foundation including both themes.

**Exit condition:** the application launches, writes a structured log, loads and
persists its own configuration, opens its database, and shows an empty shell.

**Why first:** every later phase writes to configuration, storage and logs. Built
later, these become retrofits threaded through finished code, which contradicts
`11`'s maintainability requirement and Rule 8.

## Phase 2 — Package Management

**Roadmap objectives:** package discovery, installation, removal, version
selection.
**Roadmap completion criteria:** packages can be managed successfully.

Work:

1. Package Template model and catalog loading (`DevServer.Packages`).
2. Package identity, types and states per `03-PACKAGE_SYSTEM.md`; persistence of
   installed packages and versions.
3. Package Discovery, including detection and registration of tools already
   installed on the operating system without reinstallation.
4. The Rule 6 operation workflow: a single ordered pipeline through which
   Install, Remove, Update and Repair all pass.
5. Dependency verification and compatibility checking before installation.
6. Version Manager: enumeration, isolation and selection.
7. Removal, including notification when another Package depends on the target.
8. Package Management views and ViewModels.

**Exit condition:** the acceptance items under "Package Management" in
`12-TEST_ACCEPTANCE_SPECIFICATION.md` are demonstrable, with retrieval sourced as
allowed by Q6.

**Why second:** the roadmap places it second, and it is also the correct order
technically — a Project verifies its required Packages before starting, so
Projects cannot be completed without Packages.

## Phase 3 — Project Management

**Roadmap objectives:** register existing projects, project configuration,
project start, project stop.
**Roadmap completion criteria:** projects can be managed independently.

Work:

1. Project identity, types and statuses per `04-PROJECT_SYSTEM.md`.
2. Registration and import of existing projects, with project files left
   unmodified on import.
3. Project type identification from standard project structure, with manual
   selection when automatic identification fails.
4. Per-project configuration, isolated from other projects.
5. Required-package verification before start.
6. Start, stop, restart, and status reporting, using the Service Manager.
7. Removal without deleting user files unless explicitly requested.
8. Project views and ViewModels; the Project becomes the user's primary object.

**Exit condition:** the acceptance items under "Project Management" and
"Configuration" in `12` are demonstrable.

**Why third:** it consumes Phase 2 and delivers the product's central user value.

## Phase 4 — Repository

**Roadmap objectives:** repository connection, package search, package retrieval.
**Roadmap completion criteria:** packages can be retrieved from the supported
repository.

Work:

1. Repository Definitions loading (JSON) and repository selection between the
   Official Repository and the Local Cache Repository.
2. Package search and version listing.
3. Retrieval, artifact verification, and caching into the local repository.
4. Availability and failure reporting, with the guarantee that a repository
   failure never corrupts already-installed Packages.
5. Repository views and ViewModels.

**Exit condition:** the acceptance items under "Repository" in `12` are
demonstrable.

**Why fourth:** this is the roadmap's order. Note the sequencing consequence:
Phase 2 needs a package source before Phase 4 exists. The plan therefore treats
Phase 2 retrieval as operating against a minimal source and Phase 4 as the full
Repository System behind the same Core contract, so no Phase 2 code is rewritten.
Confirmation of this reading is Q7.

## Phase 5 — Diagnostics and Repair

**Roadmap objectives:** environment diagnostics, problem reporting, supported
repair operations.
**Roadmap completion criteria:** supported problems can be detected and repaired.

Work:

1. Diagnostic execution across the five categories of `07`.
2. Diagnostic results with description, severity, affected component and
   recommended repair; persistence of diagnostics history.
3. Repair operations restricted to the affected components.
4. Explicit user approval before any environment-modifying repair.
5. Post-repair verification, and safe preservation of the environment on failure.
6. Diagnostics and Repair views and ViewModels.

**Exit condition:** the acceptance items under "Diagnostics and Repair" in `12`
are demonstrable.

**Why fifth:** diagnostics inspect Packages, Services, Projects and
Configuration. They can only be meaningfully implemented once those exist.

## Phase 6 — Stabilization

**Roadmap objectives:** bug fixing, performance improvements, documentation
review, acceptance testing.
**Roadmap completion criteria:** Version 1 meets all documented acceptance
criteria.

Work:

1. Full acceptance pass over `12-TEST_ACCEPTANCE_SPECIFICATION.md`.
2. Full regression pass over every previously accepted capability.
3. Non-functional review against `11`: startup time, responsiveness, resource
   use, error message quality, input validation, data protection.
4. Accessibility, DPI scaling, and Light/Dark verification.
5. Documentation consistency review: implementation versus `00`–`12`.
6. Release criteria confirmation: all specifications implemented, all acceptance
   criteria satisfied, no critical defects, no future-version features included.

## 5.2 Why This Order

- It is the order mandated by `09-IMPLEMENTATION_ROADMAP.md`, whose own
  acceptance criteria state that development follows the defined phase order and
  that no phase is skipped.
- It matches the dependency direction of `02-SYSTEM_ARCHITECTURE.md`: each phase
  builds on modules already delivered, and no phase requires a module scheduled
  later — with the single sequencing caveat recorded as Q7.
- It front-loads the cross-cutting concerns (configuration, logging, error
  handling, storage) that are cheap to build first and expensive to insert later.
- It makes value observable early: after Phase 3 a developer can already register
  and run a project.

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
| `Serilog` + `Serilog.Extensions.Logging` + `Serilog.Sinks.File` | App (composition root), Infrastructure | `10` requires structured logging. Provides structured event capture plus rolling files with retention, which `11` requires for troubleshooting and which unbounded hand-rolled logging cannot safely provide. | A hand-written logger that also implements rolling, retention, formatting and structured properties is a re-implementation of a solved problem — Rule 8. Subject to Q11. |

Explicitly **not** taken as dependencies, because the platform already provides
them: JSON serialization, HTTP transport, archive extraction, process control,
cryptographic hashing, and file IO.

## 6.2 Packages Requiring a Decision

| Package | Purpose | Recommendation |
|---|---|---|
| `Dapper` | Removes per-query row-mapping boilerplate over `Microsoft.Data.Sqlite` | Adopt only if the query surface grows past a handful of statements. Start without it; revisit at the end of Phase 2 with evidence. Decision recorded as Q12. |
| Test framework, runner and substitute library | Automated verification | Required only if the test project is approved (Q14). Test-only dependencies never ship in the application. |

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
- Development Profiles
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

## 7.5 Open Storage Question

`05-CONFIGURATION_SYSTEM.md` requires Project Configuration and Package
Configuration to be independent and persistent, but `10` lists neither under
SQLite nor under JSON. Their authoritative location is therefore undetermined and
cannot be assumed without violating storage rule 1. This is blocking — Q3.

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
Operation History table in SQLite is not stated — see Q10.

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
   come from the design system resources, so that both themes and DPI scaling
   work by construction rather than by patching (`11`, Usability: consistent user
   experience).
9. **Both Light and Dark themes exist from Phase 1**, because retrofitting theme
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

The sequence below is ordered so that each step's failure can be reported by the
steps already completed. This is why logging and error handling come before
everything else: a failure earlier than its handler is a failure with no trace.

**Step 1 — Process start.**
The WPF application starts. Single-instance behavior is not specified in `00`–`12`
(Q13).

**Step 2 — Global error handlers registered.**
All three failure channels are hooked before any other work. From this moment,
no failure is silent.

**Step 3 — Logging initialized.**
Log location resolved under the user's local application data directory; rolling
and retention configured; application start recorded.

**Step 4 — Application paths resolved.**
Data, configuration, cache and log directories resolved and created if absent.
Nothing is written to the installation directory.

**Step 5 — Application Configuration loaded and validated.**
Per `05-CONFIGURATION_SYSTEM.md`: load, validate, reject invalid values. If the
file is missing, defaults apply. If it is invalid or corrupt, it is preserved for
diagnosis, the user is notified, and the invalid configuration is not applied.
Startup does not fail because of a settings file.

**Step 6 — Operational storage opened.**
Database opened or created at its resolved location; schema version checked and
brought current in an ordered, transactional manner. A failure here is fatal and
is reported clearly, because the application cannot function without operational
storage.

**Step 7 — Declarative catalogs loaded.**
Package Templates and Repository Definitions read and validated. An invalid
individual template is reported and excluded; it does not prevent startup, since
the remaining packages are still usable. (Confirmation: Q9.)

**Step 8 — Dependency container built.**
All service groups registered, lifetimes applied, container built. A failure here
is a defect — a missing registration — and is fatal.

**Step 9 — Theme and language applied.**
From Application Configuration (`05-CONFIGURATION_SYSTEM.md` lists Language and
Theme). The scope of Language support is Q8.

**Step 10 — Shell window shown.**
The window appears promptly with an empty or skeleton state. No environment
scanning, no repository access, and no package discovery runs before the window
is visible — `11` requires the application to start within an acceptable time.

**Step 11 — Deferred load.**
Registered projects, installed packages and current status load asynchronously
after the shell is visible, with visible progress. Failures here are reported in
the UI, not as startup failures.

**Shutdown.**
Running operations are cancelled or allowed to complete safely; state is
persisted; log buffers are flushed. What happens to services started by the
application when it exits is not specified anywhere in `00`–`12` and is a
blocking question — Q5.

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

The detailed content of that declaration requires its own specification — Q9.

## 13.2 Stage 2 — Discovery

Two independent discovery paths, both required by the specifications:

- **Repository discovery** (`06`): the user searches configured repositories; the
  system reports available Packages and their versions.
- **Existing-installation discovery** (`03`): the system detects supported tools
  already installed on the operating system and registers them **without
  requiring reinstallation**.

A Package discovered but not installed is *Available*. The detection method for
existing installations is not specified — Q15.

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

Retrieved artifacts are verified for integrity before use. A repository failure
is reported and must not corrupt already-installed Packages (`06`).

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
and whether elevation is required — is not specified. Q4 and Q16.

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

## 13.8 Stage 8 — Repair

Repair follows the same Rule 6 workflow discipline. State *Repairing*, then
verification of whether the reported issue was resolved (`07`, Validation). A
repair that modifies the environment requires explicit user approval beforehand
(`07`, Repair Approval).

## 13.9 Stage 9 — Removal

Before removal, the system checks whether another Package depends on the target
and notifies the user if so (`03`, Package Removal). Removal must not affect
unrelated Packages. State: *Removed*.

Whether removal deletes the installed files from disk, and what happens to the
Package's configuration and to Projects referencing it, is not specified — Q17.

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
undetermined — Q2 and Q18.

## 14.4 Stage 4 — Configuration

The Project maintains its own configuration, independent of every other Project
(`04`, `05-CONFIGURATION_SYSTEM.md`). Changes to one Project never affect
another. The storage location of that configuration is Q3.

## 14.5 Stage 5 — Validation

Before the Project starts, the system verifies that the required Packages and
Configuration are available (`04`; `05-ENVIRONMENT_SYSTEM.md`, Environment
Validation). If validation fails, the detected problems are reported and the
Project does not start. Environment status reflects the outcome: Ready,
Incomplete or Invalid.

## 14.6 Stage 6 — Start

Per `08`, Workflow 4: required Packages verified, project configuration verified,
required components started, project status reported. State: *Running*, or
*Failed* with a report of what started and what did not (Rule 13).

What "start required components" entails for each project type is declared by the
Environment and the Package templates, not decided by the Core (Rule 3). The
extent of that responsibility — in particular whether it includes writing web
server configuration or modifying system-level host resolution — is not specified
and is a blocking question, Q19.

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
**Mitigation:** treat Q4, Q16 and Q19 as blocking. Do not begin Phase 3 service
control until answered. Design the Service Manager contract so the control
mechanism is an implementation detail behind it, limiting the blast radius of a
late answer.

## R2 — Package declaration format underspecified

**Risk:** `03-PACKAGE_SYSTEM.md` explicitly excludes package implementation, and
`10` names "Package Templates" without defining them. The template format is the
load-bearing element of the whole Rule 3 / Rule 4 design.
**Impact:** high. A format designed ad hoc during Phase 2 will be discovered to
be insufficient in Phase 4 or 5, when repository retrieval and repair place new
demands on it.
**Mitigation:** Q9 requests a dedicated Package Template specification before
Phase 2. Design the format against all four operation workflows (install, update,
repair, remove) plus discovery and diagnostics simultaneously, not just install.

## R3 — Storage-ownership gap for Project and Package configuration

**Risk:** `10`'s storage rules require exactly one authoritative location per
datum, but Project Configuration and Package Configuration are assigned to
neither store.
**Impact:** high. A wrong choice produces duplication across SQLite and JSON,
which `10`'s acceptance criteria explicitly prohibit — an acceptance failure, not
a preference.
**Mitigation:** Q3 is blocking for Phase 3. Until answered, the configuration
contract is defined in the Core without binding it to a store, so the decision
affects only the Infrastructure implementation.

## R4 — Environment ownership is undefined

**Risk:** `05-ENVIRONMENT_SYSTEM.md` defines a full subsystem with no owning
module in `02-SYSTEM_ARCHITECTURE.md`, while Rule 1 requires exactly one owner.
**Impact:** medium-high. Every Project references an Environment, so this cannot
be deferred past Phase 3.
**Mitigation:** Q2 is blocking for Phase 3. Phase 1 and Phase 2 are unaffected
and can proceed.

## R5 — Phase 2 depends on a source that Phase 4 delivers

**Risk:** Phase 2 requires package installation; Phase 4 delivers the Repository
System.
**Impact:** medium. Mishandled, it causes rework of Phase 2 in Phase 4.
**Mitigation:** define the retrieval contract in the Core during Phase 2 and
implement the full Repository System behind that same contract in Phase 4, so
Phase 2 code is extended rather than rewritten. Confirmation is Q7.

## R6 — Scope creep through "obvious" additions

**Risk:** local development tooling invites adjacent features — virtual hosts,
SSL certificates, mail catching, database clients, terminal integration. Rules 9
and 10 forbid them in Version 1.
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
**Mitigation:** artifact integrity verified before use; extraction paths resolved
and verified to remain inside their intended root; external commands invoked with
separated arguments rather than composed command strings; no execution of content
from an unverified source. Q6 must define what the trusted sources are.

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
**Mitigation:** verify the installed SDK before Phase 1 (Q1). Distribution mode
(framework-dependent versus self-contained) affects end users and is Q20.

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
cannot reference the platform. Additionally, a review check per phase:
"does any name of a specific tool appear in Core?" A single occurrence is a
defect.

## R12 — Acceptance drift between implementation and specification

**Risk:** `12` requires implementation to remain consistent with the approved
documents, and `09` requires no future-version features.
**Impact:** medium — discovered late, it forces removal of finished work.
**Mitigation:** each phase closes with a specification-conformance review plus a
regression pass, rather than deferring all verification to Phase 6.

---

# 16. Questions

Every ambiguity found while reading `00`–`12` is listed here. No assumption has
been made about any of them. Questions marked **BLOCKING** must be answered
before the phase named; the rest can be answered during the phase.

## Document Consistency

**Q1 — .NET 10 SDK availability.** *(BLOCKING — Phase 1)*
`10-TECHNOLOGY_STACK.md` mandates .NET 10 LTS. Is the .NET 10 SDK installed on
the development machine, and is the target Visual Studio version confirmed? The
document mentions "Visual Studio 2022/2026" — which is to be used?

**Q2 — Environment System ownership.** *(BLOCKING — Phase 3)*
`05-ENVIRONMENT_SYSTEM.md` defines a complete subsystem — identity, states,
validation, assignment, operations — but `02-SYSTEM_ARCHITECTURE.md` lists nine
core modules and none of them is an Environment Manager. Rule 1 requires exactly
one owner per responsibility. Which is intended:
(a) add an Environment Manager module to `02`,
(b) assign Environment responsibilities to the Project Manager, or
(c) something else?
Related: two documents both carry the number **05** (`05-CONFIGURATION_SYSTEM.md`
and `05-ENVIRONMENT_SYSTEM.md`). Should one be renumbered, so that references in
this and future documents are unambiguous?

**Q3 — Authoritative storage for Project and Package configuration.**
*(BLOCKING — Phase 3)*
`05-CONFIGURATION_SYSTEM.md` defines three configuration levels. `10` assigns
Application Settings to JSON, and Registered Projects / Installed Packages to
SQLite — but says nothing about **Project Configuration** or **Package
Configuration**. `10`'s storage rules require exactly one authoritative location
per datum and prohibit duplication. Where do these two live?

## Behavioral Scope

**Q4 — Service control mechanism.** *(BLOCKING — Phase 3)*
`02` defines a Service Manager controlling Apache, Nginx, MySQL, MariaDB and
Redis. Are these to be controlled as:
(a) child processes owned by the application for the duration of a session, or
(b) registered Windows services?
The two produce different designs for start/stop, status reporting, crash
detection and elevation.

**Q5 — Service lifetime on application exit.** *(BLOCKING — Phase 3)*
If the application closes while a Project is running, should its services be
stopped, left running, or should the user be asked? No document states this, and
Rule 12 (predictable behavior) requires a defined answer.

**Q6 — Definition of the Official Repository.** *(BLOCKING — Phase 2)*
`06-REPOSITORY_SYSTEM.md` names an "Official Repository" without defining it. Is
it:
(a) each vendor's own download source, declared per package,
(b) a project-hosted index of approved packages, or
(c) something else?
This also determines what "trusted source" means for artifact verification (R7).

**Q7 — Package source during Phase 2.** *(BLOCKING — Phase 2)*
Phase 2 (Package Management) precedes Phase 4 (Repository) in
`09-IMPLEMENTATION_ROADMAP.md`, but installation needs a source. Is it correct
to implement a minimal retrieval path in Phase 2 behind the same Core contract
that Phase 4 completes? If not, what source should Phase 2 use?

**Q8 — Scope of the Language setting.**
`05-CONFIGURATION_SYSTEM.md` lists Language among Application Configuration
settings, but no document specifies localization, supported languages, or
right-to-left layout support. Is Version 1 required to ship more than one
language? If Arabic is intended, RTL layout support must be designed in from
Phase 1, not added later.

**Q9 — Package Template specification.** *(BLOCKING — Phase 2)*
`10` assigns "Package Templates" to JSON; `03` excludes package implementation
from its scope. No document defines what a template declares. Since this format
is what allows the Core to remain technology-independent (Rule 3) while every
tool is a Package (Rule 4), it needs its own approved specification. Should one
be produced before Phase 2 begins? Related: are Package Templates shipped with
the application only, or may a user add their own?

**Q10 — Operation History versus the log.**
`10` assigns Operation History and Diagnostics History to SQLite; `02` defines a
Logging Manager; `11` requires recording operational events. Are these two
distinct stores by intent — a queryable in-application history, plus diagnostic
log files — or is one of them meant to serve both purposes? Also: what retention
applies to the history tables, so they do not grow without bound?

**Q11 — Third-party logging library approval.**
`10` states logging technology is implementation-defined but requires structured
logging, and requires documented justification for every dependency. Is a
third-party structured-logging library approved (Section 6.1), or must logging be
implemented without an external dependency?

**Q12 — Data-access approach.**
Is a lightweight mapping library over the SQLite provider acceptable if the query
surface grows, or must Version 1 use the provider alone? (`10` permits NuGet with
justification; Rule 8 prefers the simplest sufficient approach.)

**Q13 — Single instance.**
Should the application permit multiple simultaneous instances? Two instances
sharing one operational database and controlling the same services has clear
consequences for Rule 12 and for data integrity, but no document addresses it.

**Q14 — Automated tests.**
`12-TEST_ACCEPTANCE_SPECIFICATION.md` places unit and integration tests outside
its scope, calling them implementation decisions. Is a test project authorized in
the solution, and are test-only NuGet dependencies acceptable under `10`'s
justification requirement?

**Q15 — Existing-installation detection method.**
`03` requires detecting supported tools already installed on the operating
system. How deep should detection go — declared well-known locations only, the
system PATH, the Windows registry, or a combination? Each has different false-
positive characteristics, and `11`'s security requirements limit what may be
executed to probe a candidate.

**Q16 — Administrator privileges.** *(BLOCKING — Phase 2)*
Does the application require elevation? Installing to shared locations,
registering services, binding privileged ports and modifying system files all
require it; running elevated by default has security consequences that `11`
would weigh against. What is the intended default?

**Q17 — Package removal semantics.**
`03` states that removing a Package must not affect unrelated Packages, but does
not state whether removal deletes installed files, what happens to that Package's
configuration, or what happens to Projects and Environments that reference it.
`04` protects user project files explicitly; no equivalent statement exists for
package data.

**Q18 — Environment compatibility criterion.**
`05-ENVIRONMENT_SYSTEM.md` allows multiple Projects to share an Environment
"when compatible" without defining compatibility. What makes two Projects
compatible with one Environment?

**Q19 — Meaning of "start required components".** *(BLOCKING — Phase 3)*
`08`, Workflow 4 requires starting the components a Project needs. Does this
include writing or modifying web server configuration for the project (for
example a per-project site definition), and does it include modifying system-level
host name resolution? Both are common expectations for this product category, but
neither appears in `00`–`12`, and Rule 10 forbids adding them on assumption.

**Q20 — Distribution and self-update.**
`05-CONFIGURATION_SYSTEM.md` lists "Update Preferences" among Application
Configuration settings, implying the application updates itself, but no document
specifies application distribution, installation or self-update. Is application
self-update in Version 1 scope? If not, what does the Update Preferences setting
govern — package updates only?

---

# Approval

This document is a **draft**. Implementation must not begin until:

1. This plan is approved.
2. The **BLOCKING** questions relevant to Phase 1 (Q1) are answered.

Blocking questions for later phases may be answered before the phase they gate,
but no work inside a gated phase may start beforehand.

If approval requires changes to this plan, the plan is corrected first and code
follows the corrected plan (Rule 15 — Documentation First).
