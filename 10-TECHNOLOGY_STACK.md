# 10 - Technology Stack

Version: 1.1 Status: LOCKED

Amended 2026-12-24: .NET 11, in use since 2026-12-22, in place of .NET 10 LTS. The reasons "Latest
Long-Term platform for the project" and "Long-term support" went with it. See
[`14`](14-SOLUTION_ARCHITECTURE.md#net-11).

------------------------------------------------------------------------

# Purpose

Define the approved technology stack for Version 1.

This document specifies the required technologies and architectural
constraints.

------------------------------------------------------------------------

# Target Platform

-   Microsoft Windows 10
-   Microsoft Windows 11

------------------------------------------------------------------------

# Programming Language

-   C#
-   .NET 11

Reason:
- Native Windows performance.
- Best compatibility with modern C# features.
- Excellent tooling in Visual Studio 2022/2026.

------------------------------------------------------------------------

# User Interface

Framework:
- Windows Presentation Foundation (WPF)

Architecture Pattern:
- MVVM

Reason:

- Native Windows application.
- Mature ecosystem.
- Excellent tooling.
- High maintainability.
- Long-term stability.

------------------------------------------------------------------------

# Application Type

-   Native Desktop Application

Web-based or hybrid desktop technologies are out of scope.

------------------------------------------------------------------------

# Package Distribution

-   NuGet for approved third-party libraries.

Every dependency must have documented justification.

------------------------------------------------------------------------

# Data Storage Strategy

Version 1 adopts a Hybrid Storage Architecture.

The application shall use:

- SQLite for operational data.
- JSON for human-editable configuration files.

---

# SQLite Responsibilities

SQLite shall store:

- Registered Projects
- Installed Packages
- Package Versions
- Application State
- Operation History
- Diagnostics History

---

# JSON Responsibilities

JSON shall store:

- Application Settings
- Package Templates
- Repository Definitions
- Development Profiles
- Default Configurations

---

# Storage Rules

The application shall follow these rules:

- Every piece of data shall have exactly one authoritative storage location.
- Operational data shall never be stored in JSON.
- Human-editable configuration shall not be stored in SQLite.
- The same information shall never be duplicated across SQLite and JSON.

---

# Acceptance Criteria

- Operational data is stored only in SQLite.
- Editable configuration is stored only in JSON.
- Duplicate storage is prohibited.
------------------------------------------------------------------------

# Logging

Logging technology is implementation-defined.

The application shall support structured logging.

------------------------------------------------------------------------

# Forbidden Technologies

Version 1 shall not depend on:

-   Electron
-   Docker as a runtime dependency
-   Node.js as an application runtime
-   Python as an application runtime

------------------------------------------------------------------------

# Out of Scope

This document does not define:

-   Internal project structure
-   Coding standards
-   Library selection details

------------------------------------------------------------------------

# Acceptance Criteria

-   The implementation follows the approved technology stack.
-   Unsupported technologies are not introduced.
-   All external dependencies are justified.
