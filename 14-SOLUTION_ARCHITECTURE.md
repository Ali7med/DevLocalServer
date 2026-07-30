# 14 - Solution Architecture

Version: 1.0
Status: DRAFT — AWAITING APPROVAL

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
- It contains no code, no project files, no folder structures, no interfaces, no
  classes and no database schema.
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
service boundary, no inter-process communication, and no runtime plugin loading
in Version 1.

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

Consequence, and the test of whether the architecture is being honored: **adding
support for a new development tool must be a data addition, not a code change.**
If supporting a new tool ever requires a new branch in shared code, the
architecture has been violated.

The detailed content of a package declaration is not defined by any approved
document — **CR-1**.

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
| 5 | `DevServer.Tests` | Verification (pending approval — CR-9) | Test host |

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

**Status:** `12-TEST_ACCEPTANCE_SPECIFICATION.md` places unit and integration
tests outside its own scope and calls them implementation decisions. This project
is therefore **proposed, not assumed** — **CR-9**.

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
`02-SYSTEM_ARCHITECTURE.md`** and reproduced in Section 6.6. No other edge may be
created. A need for a new edge is an architecture change and requires a document
change first (Rule 15).

---

# 5. Layered Architecture

## 5.1 The Layers

Six layers plus one cross-cutting concern. Numbering runs from the outside in;
dependencies flow from higher numbers toward lower numbers only.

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

**Allowed dependencies:** the base class library only.

**Forbidden dependencies:** everything else — every other layer, every external
library, and every named development tool (Rule 3). This layer is where an
accidental reference does the most damage and where it is easiest to prevent.

---

## 5.6 L2 — Package Definition

**Responsibility:** the shape of a package declaration, its validation, the
catalog, and the resolution of a declared operation into generic ordered steps.

**Allowed dependencies:** L3 and cross-cutting abstractions.

**Forbidden dependencies:** L1 (no IO), L4, L5, L6. Also forbidden: any branch
keyed on a specific tool's identity. If such a branch is ever needed, the
declaration format is insufficient and must be revised — the fix belongs in the
format, never in the interpreter.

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
restates each one's contract position; Section 6.10 lists the supporting
architectural components that are not modules.

## 6.1 Project Manager

**Purpose:** manage local development projects (`04-PROJECT_SYSTEM.md`).
**Responsibilities:** registration; import of existing projects without modifying
project files; project type identification with manual fallback; per-project
configuration isolation; required-package verification before start; start, stop,
restart; status reporting; removal without deleting user files unless explicitly
requested.
**Owner layer:** L4, on L3 concepts. Persistence and project inspection are L1.
**Dependencies:** Package Manager, Service Manager (per `02`).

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
**Dependencies:** none among the modules — it is a leaf in the module graph.
**Undetermined:** the control mechanism — **CR-3**. Behavior on application exit
— **CR-4**.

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

## 6.10 Environment — Unassigned

`05-ENVIRONMENT_SYSTEM.md` defines a complete subsystem: identity, states,
components, validation, assignment and operations. `02-SYSTEM_ARCHITECTURE.md`
lists nine core modules and none of them is an Environment Manager.

Rule 1 requires exactly one owner per responsibility. This architecture therefore
**does not assign** the Environment responsibilities to any module, and does not
invent a tenth module, because doing either would modify the approved
architecture.

The area is marked undetermined — **CR-2**. Every Project references an
Environment, so this must be resolved before the Project module is implemented.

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

These are the **only** permitted module-to-module edges.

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
| Dialog / Confirmation / Notification | User interaction behind contracts, so L5 stays free of UI types | L5 contract, L6 realization |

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
   environment-modifying repair. That approval is expressed as a declared
   interaction contract satisfied at the presentation boundary — never as a
   dialog invoked from inside a ViewModel or a workflow. Otherwise the
   destructive path becomes the one path that cannot be verified.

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
    the design system, so both themes and DPI scaling work by construction.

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

### Category B — Package definition services (L2)

Catalog loading, declaration validation, and resolution of a declared operation
into generic ordered steps.

**Responsibility:** interpret declarations. They perform no IO and hold no
mutable application state.

### Category C — Application services (declared L5, realized L6)

Services that exist only because there is a user interface: navigation, dialogs
and confirmations, notifications, theming, and presentation-level culture
handling.

**Responsibility:** let ViewModels express interaction intent without referencing
any UI type. This is the mechanism that keeps rule 7.1 ("ViewModel never owns a
UI type") enforceable rather than aspirational.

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

**Undetermined:** the scope of the Language setting — whether Version 1 must ship
more than one language, and whether right-to-left layout is required — **CR-7**.
The meaning of Update Preferences, given that no document specifies application
self-update — **CR-8**.

## 11.3 Project Configuration

**Scope:** one Project. `04-PROJECT_SYSTEM.md` and
`05-CONFIGURATION_SYSTEM.md` require every Project to maintain its own
configuration, and require that changes to one Project never affect another.

**Isolation rule (architectural):** no Project's configuration may be reachable
as a side effect of loading another Project's. Isolation is a property of the
storage layout, not of caller discipline.

**Store:** undetermined — **CR-5**.

## 11.4 Package Configuration

**Scope:** one Package. `05-CONFIGURATION_SYSTEM.md` requires independence, and
`03-PACKAGE_SYSTEM.md` requires that changes to one Package never affect
unrelated Packages.

**Isolation rule (architectural):** as for Projects. Additionally, because a
Package may exist in several versions, configuration isolation must not be
weaker than version isolation (`03`).

**Store:** undetermined — **CR-5**.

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

## 12.5 Undetermined

The Official Repository is named but never defined by any approved document —
**CR-6**. This also determines what constitutes a trusted source for artifact
verification.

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
   is a declared interaction contract satisfied at the presentation boundary —
   never a dialog invoked from inside the workflow (Section 7.2, rule 5).
2. **Scope is restricted to the components related to the reported issue.** A
   repair that touches anything else is out of contract.
3. **Repair follows the Rule 6 workflow discipline**, like every other
   state-modifying operation.
4. **On failure, the environment is preserved as safely as possible and the
   outcome is reported** (`07`, Failure Handling; Rule 13). A repair that fails
   silently is worse than one that never ran.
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

| # | Stage | Purpose | Failure policy |
|---|---|---|---|
| 1 | Process start | The application process begins | — |
| 2 | **Global error handling established** | All failure channels hooked before any other work: user-interface thread, background threads, unobserved asynchronous operations | Fatal — without this, nothing later can be reported |
| 3 | **Logging established** | Sink configured, retention applied, application start recorded | Degraded — the application continues without file logging, and the condition is surfaced |
| 4 | **Application paths resolved** | Data, configuration, cache and log locations resolved and created if absent. Nothing is ever written to the installation directory | Fatal — no writable location means no reliable operation |
| 5 | **Application Configuration loaded and validated** | Section 11.5, stage 2 | Degraded — defaults apply, invalid configuration is preserved and not applied, user notified. Startup never fails because of a settings file |
| 6 | **Operational storage opened** | Store opened or created; schema version checked and brought current transactionally | Fatal — the application cannot function without operational storage |
| 7 | **Declarative catalog loaded** | Package Templates and Repository Definitions read and validated | Degraded per declaration — an invalid declaration is excluded and reported; the rest remain usable. See **CR-10** |
| 8 | **Dependency graph composed** | All registrations applied, lifetimes set, graph built and validated | Fatal — a missing registration is a defect, not a runtime condition |
| 9 | **Theme and language applied** | From Application Configuration | Degraded — defaults apply |
| 10 | **Shell presented** | The main window appears in an empty or skeleton state | Fatal if it cannot be presented |
| 11 | **Deferred load** | Registered Projects, installed Packages and current status load asynchronously, with visible progress | Degraded — failures appear in the interface as reportable conditions, not as startup failures |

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
   a failure and is an architecture change.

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
| 4 | **Running services handled** | Services started by the application are dealt with according to the policy that **CR-4** must establish |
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

## 15.4 Undetermined

What happens to services started by the application when it exits — stop them,
leave them running, or ask the user — is not specified by any approved document,
and Rule 12 requires a defined answer. **CR-4**.

---

# 16. Logging Architecture

## 16.1 Organization

Three layers, so that `10-TECHNOLOGY_STACK.md`'s statement that logging
technology is implementation-defined remains genuinely true:

| Layer | Role |
|---|---|
| **Abstraction** (X / L3) | Every module and service records events through a logging abstraction it receives by injection. No module names a logging product |
| **Sink** (L1) | The concrete recording mechanism: destination, format, rolling, retention |
| **Initialization** (Composition Root) | The sink is configured once, at startup stage 3, before any other subsystem |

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
and requires documented justification for every dependency. **No logging library
is selected by this document.** The architecture is deliberately
library-neutral, and any selection requires approval — **CR-11**.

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
   language support a presentation concern — see **CR-7**).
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
| C10 | Approved technology stack only: C#, .NET 10 LTS, WPF, MVVM | `10` |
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
| C30 | No silent failure anywhere in the solution | Rule 13, `11` |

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
| C39 | Application data and configuration are protected against unintended modification | `11` |
| C40 | Nothing is written to the installation directory; user data lives in the user's application data locations | `11` |
| C41 | User-facing messages disclose no internals | `11` |
| C42 | No sensitive value appears in logs or messages | `11` |

---

# 20. Architecture Validation

The architecture is validated **before** implementation begins. Validation is a
review activity against the approved documents — not a test run, since no code
exists at this stage.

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
| **G12 — Clarification closure** | Are all blocking clarification requests answered? | Section 21 has no unanswered blocking entry |

## 20.2 Traceability Matrix

| Specification | Owning elements in this architecture |
|---|---|
| `00` Rules 1–18 | Section 2.3, Section 5, Section 19 |
| `01` Version 1 scope | Section 6 modules; Section 19.4 |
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

The architecture is checked against `09-IMPLEMENTATION_ROADMAP.md` to confirm no
phase requires an element scheduled later:

| Phase | Required elements | Available |
|---|---|---|
| 1 Foundation | Composition Root, logging, error handling, configuration, storage, shell | Yes |
| 2 Package Management | Package Definition layer, Package Manager, Version Manager, retrieval contract | Yes, subject to CR-1 and CR-6 |
| 3 Project Management | Project Manager, Service Manager, Configuration Manager, Environment | **Blocked by CR-2, CR-3, CR-5** |
| 4 Repository | Repository Manager, transport, cache | Yes, subject to CR-6 |
| 5 Diagnostics and Repair | Health Manager, Repair Manager, diagnostics pipeline | Yes |
| 6 Stabilization | All of the above | Yes |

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
5. **Per-phase re-validation**: gates G3, G4, G5, G6, G8 and G9 are re-checked at
   the end of every phase, because architectural erosion is incremental and is
   never visible in a single change.

---

# 21. Clarification Requests

Per the rules governing this document, no assumption has been made where the
approved specifications are silent. Each item below is a request for a decision,
not a proposal. Items marked **BLOCKING** must be answered before the named
phase begins.

These consolidate and supersede the questions raised in
`13-IMPLEMENTATION_PLAN.md`; the mapping is given for traceability.

| # | Subject | Blocking | Maps to `13` |
|---|---|---|---|
| **CR-1** | **Package declaration format.** `10` names "Package Templates" and `03` excludes package implementation from its scope. No document defines what a declaration contains. This format is what makes Rule 3 and Rule 4 achievable together (Section 2.2), and it must serve install, update, repair, remove, discovery and diagnostics — not install alone. Should a dedicated specification be produced? May a user supply their own declarations? | Yes — Phase 2 | Q9 |
| **CR-2** | **Environment System ownership.** `05-ENVIRONMENT_SYSTEM.md` defines a complete subsystem; `02` lists no module that owns it; Rule 1 requires exactly one owner. Options: add an Environment module to `02`; assign the responsibilities to the Project Manager; or another disposition. Note also that two documents both carry the number **05**, which should be resolved so references are unambiguous. | Yes — Phase 3 | Q2 |
| **CR-3** | **Service control mechanism.** Are local services controlled as child processes owned by the application, or as registered Windows services? The two produce materially different designs for start, stop, status, crash detection and elevation. | Yes — Phase 3 | Q4 |
| **CR-4** | **Service lifetime on application exit.** If the application closes while a Project is running, are its services stopped, left running, or is the user asked? Rule 12 requires a defined answer; Section 15 cannot be completed without one. | Yes — Phase 3 | Q5 |
| **CR-5** | **Authoritative store for Project and Package configuration.** `10` assigns them to neither SQLite nor JSON, while its own rules require exactly one authoritative location per datum and prohibit duplication. Sections 10 and 11 cannot be completed without this. | Yes — Phase 3 | Q3 |
| **CR-6** | **Definition of the Official Repository.** `06` names it without defining it. Is it each vendor's own source declared per package, a project-hosted index, or something else? This also determines what "trusted source" means for artifact verification (C38). | Yes — Phase 2 | Q6 |
| **CR-7** | **Scope of the Language setting.** `05-CONFIGURATION_SYSTEM.md` lists Language as an application setting, but no document specifies localization, supported languages, or right-to-left layout. If more than one language is required — Arabic in particular — RTL support is a structural decision for the presentation layer and must be settled before views are built, not after. | Yes — Phase 1 | Q8 |
| **CR-8** | **Meaning of Update Preferences.** The same document lists Update Preferences, implying the application updates itself, but no document specifies application distribution, installation or self-update. Is application self-update in Version 1 scope, or does this setting govern package updates only? | No | Q20 |
| **CR-9** | **Automated test project.** `12` places unit and integration tests outside its scope, calling them implementation decisions. Is a test project authorized, and are test-only dependencies acceptable under `10`'s justification requirement? | Yes — Phase 1 | Q14 |
| **CR-10** | **Invalid declaration policy at startup.** Sections 11.5 and 14.2 assume an individual invalid Package Template is excluded and reported while the remaining catalog stays usable. Is that the intended behavior, or must an invalid declaration prevent startup? | No | new |
| **CR-11** | **Logging library approval.** `10` states logging technology is implementation-defined but requires structured logging and documented justification for every dependency. Is an external structured-logging library approved, or must logging be implemented without one? | Yes — Phase 1 | Q11 |
| **CR-12** | **Operation History versus the log.** `10` assigns Operation History and Diagnostics History to SQLite; `02` defines a Logging Manager; `11` requires recording operational events. Are these distinct by intent (queryable history plus diagnostic log), and what retention applies to the history data so it does not grow without bound? | No | Q10 |
| **CR-13** | **Administrator privileges.** Does the application require elevation? Installing to shared locations, registering services, binding privileged ports and modifying system files all require it, while running elevated by default carries consequences that `11` would weigh against. | Yes — Phase 2 | Q16 |
| **CR-14** | **Package removal semantics.** `03` requires that removal not affect unrelated Packages, but does not state whether removal deletes installed files, what happens to that Package's configuration, or what happens to Projects and Environments referencing it. `04` protects user project files explicitly; no equivalent statement exists for package data. | No | Q17 |
| **CR-15** | **Environment compatibility criterion.** `05-ENVIRONMENT_SYSTEM.md` permits multiple Projects to share an Environment "when compatible" without defining compatibility. | Yes — Phase 3 | Q18 |
| **CR-16** | **Meaning of "start required components".** `08` Workflow 4 requires starting the components a Project needs. Does this include writing or modifying web server configuration for the project, and does it include modifying system-level host name resolution? Both are common expectations for this product category; neither appears in `00`–`12`; Rule 10 forbids adding them on assumption. | Yes — Phase 3 | Q19 |
| **CR-17** | **Existing-installation detection method.** `03` requires detecting supported tools already installed on the operating system. How far should detection go — declared well-known locations, the system search path, the Windows registry, or a combination? `11`'s security requirements constrain what may be executed to probe a candidate. | No | Q15 |
| **CR-18** | **Single instance.** May multiple instances run simultaneously? Two instances sharing one operational store and controlling the same services has direct consequences for Rule 12 and for data integrity, but no document addresses it. | No | Q13 |
| **CR-19** | **Data-access approach.** Is a lightweight mapping library over the storage provider acceptable if the query surface grows, or must Version 1 use the provider alone? (`10` permits NuGet with justification; Rule 8 prefers the simplest sufficient approach.) | No | Q12 |
| **CR-20** | **Platform toolchain confirmation.** `10` mandates .NET 10 LTS and mentions "Visual Studio 2022/2026". Which is the target development environment, and is the required SDK available? | Yes — Phase 1 | Q1 |

---

# 22. Approval

This document is a **draft**.

Implementation must not begin until:

1. This Solution Architecture is approved.
2. `13-IMPLEMENTATION_PLAN.md` is approved.
3. All **BLOCKING** clarification requests for Phase 1 are answered — **CR-7,
   CR-9, CR-11, CR-20**.

Blocking requests for later phases may be answered before the phase they gate,
but no work inside a gated phase may begin beforehand.

Gates G6 and G7 in Section 20.1 currently **fail** — the Environment
responsibilities have no owner (CR-2) and two configuration levels have no
authoritative store (CR-5). The architecture is not complete until both are
resolved.

If approval requires changes, this document is corrected first and implementation
follows the corrected document (Rule 15 — Documentation First).
