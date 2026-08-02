# DevServer

A Windows desktop tool for managing **local development environments** — installing only
the development tools you actually need, registering and running local projects against
them, managing multiple tool versions, controlling local services, diagnosing a broken
environment, and repairing what can be repaired.

Available in **English and Arabic**, with full right-to-left layout.

> **Status: Version 1 — Phase 1 (Foundation) complete.**
> Package, project, repository and diagnostics capabilities arrive in later phases.
> See [Roadmap status](#roadmap-status).

---

## Table of contents

- [Requirements](#requirements)
- [Getting started](#getting-started)
- [Solution structure](#solution-structure)
- [Where your data lives](#where-your-data-lives)
- [Specification documents](#specification-documents)
- [Roadmap status](#roadmap-status)
- [Development rules](#development-rules)
- [Open decisions](#open-decisions)

---

## Requirements

| | |
|---|---|
| Operating system | Windows 10 or Windows 11 |
| SDK | .NET 10 (LTS) — includes the Windows Desktop runtime |
| IDE (optional) | Visual Studio 2022 17.14+, or JetBrains Rider |

Verify your toolchain:

```bash
dotnet --list-sdks
```

> The solution uses the XML solution format (`DevServer.slnx`), which needs a recent
> Visual Studio. Building from the command line has no such requirement.

---

## Getting started

Build everything:

```bash
dotnet build
```

Run the test suite:

```bash
dotnet test
```

Launch the application:

```bash
dotnet run --project src/DevServer.App
```

A clean build produces **zero warnings**. Treat a new warning as a defect, not as noise.

---

## Solution structure

Five projects. The split exists to make architectural rules enforceable by the compiler
rather than by review.

| Project | Layer | Responsibility |
|---|---|---|
| `DevServer.Core` | Domain · Application | Domain concepts, module contracts, workflows, the shared result and error model. **Depends on nothing.** |
| `DevServer.Packages` | Package definition | How a package describes itself, and how a declared operation resolves into generic ordered steps. Performs no I/O. |
| `DevServer.Infrastructure` | Platform adapters | Everything outside the process: SQLite, JSON files, the file system, processes, transport, the logging sink. |
| `DevServer.App` | Presentation · Composition root | WPF views, view models, the design system, and the only place that names concrete implementations. |
| `DevServer.Tests` | Verification | Unit and architecture tests. Test-only dependencies never ship. |

### Dependency direction

```
                    DevServer.App
                  (composition root)
                   /      |       \
                  v       |        v
  DevServer.Infrastructure|   DevServer.Packages
                  \       |       /
                   v      v      v
                    DevServer.Core
                  (depends on nothing)
```

Dependencies point **inward only**. `DevServer.Core` and `DevServer.Packages` target a
platform-neutral framework, so WPF, SQLite and networking APIs are unreachable from them —
a violation of the Core-independence rule becomes a compile error, not a review comment.

Four tests in `DevServer.Tests/Architecture` assert this continuously, including that the
Core mentions no specific development tool by name.

---

## Where your data lives

Nothing is ever written next to the executable — the installation directory is not
writable for a standard user.

| What | Location |
|---|---|
| Application settings (human-editable JSON) | `%APPDATA%\DevServer\settings.json` |
| Operational store (SQLite) | `%LOCALAPPDATA%\DevServer\devserver.db` |
| Logs (rolling daily, 14 days retained) | `%LOCALAPPDATA%\DevServer\logs\` |
| Retrieved package artifacts | `%LOCALAPPDATA%\DevServer\cache\` |

`settings.json` is meant to be read and edited by hand:

```json
{
  "settingsVersion": 1,
  "language": "English",
  "theme": "Dark",
  "downloadLocation": null
}
```

If you write something invalid into it, the application starts anyway on defaults, keeps
your file for inspection, and tells you what it rejected — it never silently overwrites
what you wrote.

---

## Specification documents

The specifications are the source of truth. Code follows them; where they are silent,
nothing is assumed — a clarification request is raised instead.

| | Document | Subject |
|---|---|---|
| 00 | [Architecture Rules](00-ARCHITECTURE_RULES.md) | The 18 binding rules. Takes precedence over everything |
| 01 | [Product Vision](01-PRODUCT_VISION.md) | Scope, goals, non-goals |
| 02 | [System Architecture](02-SYSTEM_ARCHITECTURE.md) | The nine core modules and their relationships |
| 03 | [Package System](03-PACKAGE_SYSTEM.md) | What a Package is |
| 04 | [Project System](04-PROJECT_SYSTEM.md) | What a Project is |
| 05 | [Configuration System](05-CONFIGURATION_SYSTEM.md) | The three configuration levels |
| 05 | [Environment System](05-ENVIRONMENT_SYSTEM.md) | Development Environments |
| 06 | [Repository System](06-REPOSITORY_SYSTEM.md) | Package discovery and retrieval |
| 07 | [Diagnostics and Repair](07-DIAGNOSTICS_AND_REPAIR.md) | Detection, reporting, repair, validation |
| 08 | [Application Workflow](08-APPLICATION_WORKFLOW.md) | The eight primary workflows |
| 09 | [Implementation Roadmap](09-IMPLEMENTATION_ROADMAP.md) | Phase order |
| 10 | [Technology Stack](10-TECHNOLOGY_STACK.md) | Approved technologies and storage strategy |
| 11 | [Non-Functional Requirements](11-NON_FUNCTIONAL_REQUIREMENTS.md) | Quality attributes |
| 12 | [Test Acceptance Specification](12-TEST_ACCEPTANCE_SPECIFICATION.md) | What must be verified |
| 13 | [Implementation Plan](13-IMPLEMENTATION_PLAN.md) | How Version 1 is built |
| 14 | [Solution Architecture](14-SOLUTION_ARCHITECTURE.md) | How the code is organized |

> Two documents share the number **05**. Renumbering is an open request (CR-2).

---

## Roadmap status

Phases follow [`09-IMPLEMENTATION_ROADMAP.md`](09-IMPLEMENTATION_ROADMAP.md) in order.
No phase is skipped.

| Phase | Objective | Status |
|---|---|---|
| 1 | Foundation — structure, core infrastructure, configuration, logging | **Complete** |
| 2 | Package management — discovery, installation, removal, version selection | Blocked on CR-1, CR-6, CR-13 |
| 3 | Project management — registration, configuration, start, stop | Blocked on CR-2, CR-3, CR-4, CR-5, CR-15, CR-16 |
| 4 | Repository — connection, search, retrieval | Not started |
| 5 | Diagnostics and repair | Not started |
| 6 | Stabilization — acceptance, regression, non-functional review | Not started |

### What Phase 1 delivered

- Solution structure with the dependency direction enforced by the build.
- Composition root with validated dependency registration and deliberate service lifetimes.
- Startup sequence ordered so every stage's failure is reportable by the stages before it.
- Global error handling on all three failure channels — no failure is silent.
- Application configuration: load, validate, persist atomically, recover from a damaged file.
- Operational store: creation, connection settings, and a transactional schema-versioning
  mechanism. The migration list is intentionally empty — tables belong to the phases that
  introduce their concepts.
- Structured logging with rolling files and retention, behind an abstraction.
- Design system with Light and Dark themes, and English/Arabic localization with RTL.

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

---

## Open decisions

Where the specifications do not answer a question, the implementation stops and asks
rather than guessing. Open requests are listed in
[`14-SOLUTION_ARCHITECTURE.md` §21](14-SOLUTION_ARCHITECTURE.md).

The ones gating the next phases:

| | Question |
|---|---|
| **CR-1** | What does a Package Template declare? This format is what lets the Core stay technology-independent while every tool is a Package |
| **CR-2** | Which module owns the Environment System? No module currently does, and every Project references an Environment |
| **CR-3** | Are local services child processes, or registered Windows services? |
| **CR-5** | Where do Project and Package configuration authoritatively live? |
| **CR-6** | What is the Official Repository? |
| **CR-13** | Does the application require administrator elevation? |
| **CR-16** | Does "start required components" include writing web server configuration or changing host name resolution? |

Answered before Phase 1: CR-7 (Arabic + English with RTL), CR-9 (test project authorized),
CR-11 (Serilog approved), CR-20 (toolchain confirmed).
