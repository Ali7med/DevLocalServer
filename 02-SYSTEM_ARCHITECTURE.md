# 02 - System Architecture

Version: 1.0
Status: LOCKED

---

# Purpose

Define the high-level architecture of the application.

This document describes the main system modules and the relationships between them.

Implementation details are intentionally excluded.

---

# Architecture Overview

The system consists of independent modules.

Each module has a single responsibility.

Communication between modules must occur through public interfaces only.

---

# Core Modules

## 1. Project Manager

Responsible for managing local development projects.

---

## 2. Package Manager

Responsible for installing, updating, repairing and removing Packages.

---

## 3. Service Manager

Responsible for controlling local services.

Examples include:

- Apache
- Nginx
- MySQL
- MariaDB
- Redis

---

## 4. Version Manager

Responsible for managing multiple versions of Packages.

---

## 5. Configuration Manager

Responsible for loading, validating and saving configuration.

---

## 6. Repository Manager

Responsible for downloading and storing Packages.

---

## 7. Health Manager

Responsible for environment diagnostics.

---

## 8. Repair Manager

Responsible for repairing common environment problems.

---

## 9. Logging Manager

Responsible for recording application events and operations.

---

# Module Relationships

Project Manager

↓

uses

↓

Package Manager

↓

uses

↓

Repository Manager

----------------------------------

Project Manager

↓

uses

↓

Service Manager

----------------------------------

Package Manager

↓

uses

↓

Version Manager

----------------------------------

Package Manager

↓

uses

↓

Configuration Manager

----------------------------------

Health Manager

↓

uses

↓

Configuration Manager

↓

Service Manager

↓

Package Manager

----------------------------------

Repair Manager

↓

uses

↓

Health Manager

↓

Package Manager

↓

Service Manager

----------------------------------

Logging Manager

Receives events from all modules.

---

# Architectural Principles

- Modules must remain independent.
- Modules communicate only through interfaces.
- Circular dependencies are prohibited.
- Technology-specific logic belongs to Packages.
- The Core remains technology independent.

---

# Out of Scope

This document does not define:

- Package implementation
- Configuration format
- User Interface
- Workflow implementation
- Repository structure
- Package metadata

Those subjects are defined in dedicated documents.

---

# Acceptance Criteria

- Every responsibility belongs to exactly one module.
- No circular dependencies exist.
- No module performs unrelated responsibilities.
- The Core remains independent of specific technologies.