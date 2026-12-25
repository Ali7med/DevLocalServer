# 17 - Package Declaration Specification

Version: 1.2
Status: DRAFT — AWAITING APPROVAL (closes `14` CR-1 and CR-17)

Revision 1.2 adds the seventh step kind (`placeArtifact`) and the fourth proof shape
(§4.5) — the first tool the closed set could not already express. See §3.5.

---

# Preamble

This document defines what a **Package Declaration** contains. It is the answer to
`14-SOLUTION_ARCHITECTURE.md` **CR-1**, and it exists because `03-PACKAGE_SYSTEM.md`
excludes package implementation from its scope while `10-TECHNOLOGY_STACK.md` names
"Package Templates" without defining them.

It is load-bearing. `14` §2.2 states the test of the whole architecture — *adding
support for a new development tool must be a data addition, not a code change* — and
records that the claim was **unproven**. Section 4 of this document is that proof, or
its refutation.

Binding constraints, from `14`:

- **C3, Rule 3** — no name of a development tool may appear in `DevServer.Core`.
- **C47** — a declaration never carries a command line, script or executable content
  for the application to run. Declarations are *interpreted into generic steps*.
- **§5.6** — no branch keyed on a tool's identity. A branch on a declared *kind* is
  permitted if this document resolves to the closed-set outcome of §2.2.
- **C44, C45** — artifacts arrive over an authenticated transport and are verified
  against a reference that does not travel with them.
- **CR-13** — the application runs as a standard user. Nothing declared here may
  require elevation.

---

# 1. The Answer to CR-1

**The format generalizes, and it does so through a closed, enumerated set of step
kinds.** This is the second of the two admissible outcomes in `14` §2.2, so that
section's slogan is too strong as written and is corrected here and in `14`.

**Corrected claim:**

> Adding support for a new development tool is a **data addition** whenever its
> operations compose from the declared step kinds. A tool that needs a step kind that
> does not exist requires adding that kind — which is a **code change**, reviewed as
> an architecture change under Rule 15.

Both halves matter. Without the first, the architecture has no answer to Rule 4 and
every tool becomes a code path. Without the second, the claim is a slogan that the
first genuinely novel tool falsifies quietly, by way of a branch someone adds under
deadline.

**Why a closed set rather than a single uniform vocabulary.** The three shapes in
Section 4 do not differ in their *parameters*; they differ in what must physically
happen. An archive is expanded. An installer is executed. A data directory is
initialized by the tool itself before the tool will start at all. No arrangement of
key-value pairs makes those the same operation, and pretending otherwise produces the
thing C47 forbids — a declaration carrying a command for the interpreter to run,
which is a scripting engine with a JSON syntax.

**What the closed set buys.** The interpreter branches on `kind`, never on identity.
The distinction is mechanical and testable: no tool name appears in `DevServer.Core`
or `DevServer.Packages`, and slice 1.5 already fails the build if one does.

**The answer to "may a user supply their own declarations?" is: not in Version 1.**
A declaration selects executables to run and paths to write. Accepting one from an
arbitrary location makes the trust chain of §12.5 decorative, because the file that
says what to verify would itself be unverified. Version 1 ships its declarations as
product content. Nothing in the format prevents a signed third-party catalog later;
that is a Version 2 question with its own trust decision.

---

# 2. The Answer to CR-17

**Detection is two-stage, and the stages have different risk.**

**Stage 1 — locate. Read-only, executes nothing.** A declaration lists candidate
locations in three forms, all of them declared and none of them free-form:

| Source | Scope | Rationale |
|---|---|---|
| `wellKnown` | A standard folder plus a relative path | Covers the ordinary install location without a machine scan |
| `path` | The user's `PATH`, matched on the declared executable name | Covers tools the user installed deliberately |
| `registry` | `HKEY_CURRENT_USER` only, a declared key and value | Covers installers that record their own location |

`HKEY_LOCAL_MACHINE` is **not** a source. CR-13 confines the application to the
user's own scope, and a machine-wide key describes an installation this application
must not assume it may manage.

**Stage 2 — confirm. Executes exactly one thing: the located executable itself.**
The candidate is invoked with the declared version argument, its output matched
against the declared pattern. This is bounded (a timeout), captured (no window, no
shell), and passed as separate arguments — never a composed command string.

Executing a binary the user already installed, that already sits on their `PATH`, is
not new exposure; refusing to would make version identification impossible, and `03`
requires it. What is refused: executing anything found through a path the declaration
supplies outside the three sources above.

**A detection that cannot confirm reports "found, version unknown"** rather than
guessing. `14` §13.1 rule 3 — a detector that asserts what it cannot support is worse
than one that reports uncertainty.

---

# 3. The Format

A declaration is one JSON document per package. It has four parts: **identity**,
**versions**, **discovery**, and **operations**.

## 3.1 Identity

```
id            stable, lowercase, never displayed
name          display name
type          Runtime | WebServer | DatabaseServer | DevelopmentTool | CommandLineTool
description   one line, translated at the presentation boundary
placement     Managed | Shared          (optional; Managed when absent)
```

`type` is the set from `03-PACKAGE_SYSTEM.md`, unchanged.

### `placement` — CR-30

Where an installation goes, and how many versions of it may exist at once. **Two
values, closed**, and the answer is declared here rather than inferred anywhere:

| | `Managed` | `Shared` |
|---|---|---|
| Location | the versioned root under this application's data | one user-scope program directory, outside this application's data |
| Versions at once | many, isolated (`03` unchanged) | **one** |
| On update | the new root is installed beside the old, which stays | the new version is installed, **then** the previous one is removed |
| On the user's `PATH` | no | yes |

**Why it is declared and not derived.** The obvious shortcut is to read it off `type` —
a `CommandLineTool` is shared, a `DatabaseServer` is managed. That is a per-tool rule
living in generic code, which is what Rule 3 forbids and what the conformance suite
scans this project for. The declaration states it; the Core reads the field and branches
on nothing else.

**Why `Shared` keeps only one version.** `03`'s isolation requirement is that installing
one version must not disturb another. For a tool the developer invokes from a shell,
having no other version *is the requirement* — two of them resolving on one `PATH` is the
defect, not the feature. Isolation continues to hold, unchanged and checked, for every
`Managed` Package.

**Ordering on update is not a preference.** The previous version is removed only after
the new one is in place and verified. The reverse leaves a developer with no working tool
when the second half fails, and Rule 13 requires the environment preserved on failure.

**⛔ What `Shared` does not do.** It never modifies an installation this application did
not create. A tool already present under a machine-wide location — where a vendor
installer run by an administrator puts it — is **reported with its path and version, and
left alone**; writing there needs elevation, which CR-13 refused. It is not silently
duplicated either, because a second copy on the same `PATH` is the two-versions defect
arriving by another route.

`PATH` is written under `HKEY_CURRENT_USER` only. CR-13's boundary names that hive as
within scope; the machine `PATH` is outside it.

## 3.2 Versions

Each entry declares one installable version: its `version`, its `source`, the
integrity `reference`, and optionally its `alternatives`.

**`source` is an absolute `https://` URL at the vendor's own distribution point**
(`14` CR-6). Not a file name, not a path relative to some base this application would
have to hold. A bare name would mean the application composes the location, and the
application composing a download location is the application deciding where code comes
from — a decision the declaration is supposed to make in the open, where it can be read.
An `http://` location is **refused, not upgraded**: silently repairing a declaration
hides that the declaration said something it should not have.

**`alternatives` is an optional ordered list of other addresses for the same file.** Each
one is an absolute `https://` URL, operated by the vendor or linked from the vendor's own
site, and may not repeat another address of the same version.

```
"source": "https://nginx.org/download/nginx-1.30.4.zip",
"alternatives": ["https://github.com/nginx/nginx/releases/download/release-1.30.4/nginx-1.30.4.zip"],
"reference": "nginx/1.30.4"
```

- They are tried in order when an address does not give the file: an HTTP error, an
  unreachable host, an interrupted transfer, a web page, or a wrong size or digest.
- The digest is the one `reference` names, whichever address answered. An alternative
  adds a place to download from, never a second source of trust.
- Cancelling stops the retrieval, and so does a failure of this machine, such as a full
  disk. Neither moves on to the next address.
- A version with no qualifying second address declares none.

`installer/check-links.ps1` checks every declared address and runs weekly in
`.github/workflows/check-links.yml`.

The integrity reference **names the entry in the shipped index** that holds the
expected hash — it does not carry the hash itself. `14` C45: a declaration that
supplies both the download location and its own expected hash verifies nothing.

**⚠️ Three of the five shipped declarations do not satisfy this yet.** `php`, `mariadb`
and `git` carry bare file names as their `source`, and their integrity entries are still
placeholders — so those Packages cannot be retrieved at all, and both halves **fail
closed**. That is the correct state for artifacts nobody has published hashes for, and it
is recorded here rather than worked around, because the alternative is an installation
path that appears to work and verifies nothing.

`node` and `composer` do satisfy it: absolute `https://` locations at the vendor's own
distribution point, and digests read from the vendor's own published checksum document
(`SHASUMS256.txt` and `composer.phar.sha256sum`) rather than from anything that travelled
with the artifact. They are the first Packages this application can actually retrieve and
verify, and they are what makes the requirement above a described state of the catalog
rather than a description of nothing.

**The two halves are separately load-bearing and are checked as a pair.** An entry
published against a bare file name would verify a file no retrieval can reach — the one
combination that looks finished and is not — so the planning suite asserts that every
version whose index entry is published also carries an `https://` location.

## 3.3 Dependencies and Compatibility

`03-PACKAGE_SYSTEM.md` requires the Package Manager to verify dependencies and check
compatibility before installing. Revision 1.0 of this document defined neither, which
made both requirements unimplementable — a gap found while building T-210 and
corrected here before the code was written (Rule 15).

**Dependencies** name other Packages that must be present, with an optional version
range:

```
dependsOn: [ { "id": "<package id>", "minimum": "<version>", "maximum": "<version>" } ]
```

**Compatibility** names combinations known not to work:

```
incompatibleWith: [ { "id": "<package id>", "reason": "<stable code>" } ]
```

Three rules, each with a consequence:

1. **A dependency names a Package, never a tool.** The identifier is one this catalog
   declares. A dependency on something the catalog does not know is a validation
   error, not a runtime surprise after the user has committed to an install.
2. **A missing dependency is a reported outcome, not a failure.** `03` asks for
   verification, not automatic resolution: installing something the user did not
   choose is a decision the application does not get to make (Rule 10). The user is
   told what is missing and installs it themselves.
3. **`reason` is a stable code, never a sentence.** The presentation layer chooses the
   wording (§17.3 rule 5), which is what lets the same incompatibility be explained in
   Arabic or English.

**Version ranges are inclusive at both ends and both bounds are optional.** An absent
bound means unbounded in that direction; a dependency with neither is "any version",
which is the common case and stays uncluttered.

## 3.4 Discovery

The `wellKnown` / `path` / `registry` sources of Section 2, plus `versionProbe`
(executable, argument, pattern).

## 3.5 Operations

An operation is an ordered list of **steps**. Every step has a `kind` from the closed
set below and the parameters that kind defines. There is no `command`, no `script`,
no `shell`.

### The closed set of step kinds

| Kind | Does | Parameters |
|---|---|---|
| `extractArchive` | Expands the retrieved artifact into the versioned root | `strip` (leading path components to drop), `skip` (folders to leave in the archive) |
| `placeArtifact` | Copies the retrieved artifact into the versioned root under a declared name. **Never runs it** | `target` (relative to the root) |
| `runInstaller` | Executes the retrieved artifact, after verification, with declared silent-install arguments | `arguments`, `targetArgument`, `timeout` |
| `ensureDirectory` | Creates a directory inside a boundary the workflow supplies | `path` |
| `renderTemplate` | Writes a text file from a declared template, substituting resolved values | `template`, `target`, `values` |
| `invoke` | Runs an executable **this package provides**, with declared arguments, `unless` that file or folder exists | `executable`, `arguments`, `timeout`, `unless` |
| `defineService` | Declares a controllable service: how to start it, how Windows should treat it, and how to know it is ready | `executable`, `arguments`, `environment`, `readiness`, `displayName`, `startType`, `account` |

Seven kinds. Section 4 shows them covering four deliberately dissimilar tools.

**The seventh was added, and this is the record of it.** Section 1 says a tool needing a
kind that does not exist requires adding one, as a **code change reviewed as an
architecture change** — and §4.4's closing paragraphs said the same in the abstract, twice,
about a seventh kind nobody had yet needed. `placeArtifact` is the first time that
sentence was cashed. The shape it covers is a tool distributed as **one already-runnable
file**: `extractArchive` needs a container, `runInstaller` *executes* what it was handed,
and executing a file that **is** the tool is precisely what must not happen. §4.5 is the
tool, and the review is visible in three places that had to be edited by hand to let it
through — the kind count in the vocabulary conformance test, the enum count in the
shipped-catalog suite, and this table.

### `defineService` — the registration fields, and the two that are deliberately absent

**CR-3 and CR-34, answered 2026-08-01.** A controllable service is a **registered Windows
service**, not a child process. It is registered through the elevated helper and nowhere
else, and every service in this catalog is registered as **one generic host image plus
arguments** — there is exactly one registration mechanism.

```
executable    relative to the installed root, as before
arguments     a list, as before
environment   optional; a map of NAME to VALUE the service process is started with
workingDirectory   optional; the folder it is started in, inside {root} or {dataDir}   ({root} when absent, `14` CR-81)
readiness     as before
displayName   optional; what the Services applet shows
startType     optional; manual | automatic | disabled        (manual when absent)
account       optional; localSystem | localService | networkService   (localSystem when absent)
```

**`environment` is a map, and it is CR-42 answered as data rather than as a code path.** Some
tools are configured by an environment variable that neither an argument nor a rendered
`.ini` directive substitutes for — `php-cgi`'s `PHP_FCGI_MAX_REQUESTS`, the count of requests
one process serves before it exits, is the case that raised this: left at its built-in value
the listener recycles itself out of existence on a working day, the host follows its child
out, and the service is reported `Stopped`. The map is read by L2, resolved with the same
fixed substitution set the arguments obey (so a value may name `{port}` and nothing else),
carried through the step contract, and applied by the generic host to the child it launches —
**no tool name enters the Core or the Package Definition layer to make it work**, exactly as
for `arguments`. It reaches the running process through **one channel only**: the elevated
registration writes each variable into the service image path as a closed `--environment`
host option, and the host sets it on the child before start. The host consults no ambient
environment of its own, so nothing an unelevated caller sets on the service account's
environment can inject one — the variables are the declaration's and only the declaration's.
Empty when the declaration states none, which is every service in the shipped catalog but
PHP's. Reviewed as a format change on the seventh-step-kind terms: the field on the step
record, the resolver-and-executor parameter spelling, and this section were each edited by
hand, and `ServiceRegistrationConformanceTests` — which pins this step's members by name so a
`kind` cannot slip in — was edited to name it, which is the deliberate act that admission is
meant to require.

**`displayName` is optional because a Package declaring one service already carries the
answer.** Its identity-level `name` is used when the step states none, so the common case
states nothing and there is one place for the display name to be wrong instead of two. It
earns its place the moment a Package declares two services, where one name appearing twice in
the operating system's own list would identify neither.

**`startType` defaults to `manual`, and that is CR-16 rather than a preference.** Nothing
starts because a Project was opened, selected or registered, so a declaration that says
nothing about when its service should start gets the value under which nothing happens until
somebody asks. `automatic` is expressible because CR-3 says a service *may* start at boot if
the user wants it to — the declaration **proposes** it, and what is on the machine afterwards
is the user's (CR-4 revision 2, and the reason a running service is left alone at exit).
Windows' boot-time and system-time start values are not expressible: both are for kernel
drivers loaded before the Service Control Manager exists.

**`account` is one of Windows' three built-in service accounts and nothing else.** A named
user account is not expressible, because registering under one requires that user's password
and nothing in this application asks for, holds or passes one (`11`, Security). The default is
`localSystem`, and it is **the only one that works today rather than the one that is safest**:
a Package's data directory lives under the user's own profile (CR-5), which `localService` and
`networkService` cannot read — so a database server registered under either would install
cleanly and fail to start, with the reason visible only in the tool's own log. The question
that raises is **CR-36**, raised with this work and deliberately not answered inside it.

**An unrecognised `startType` or `account` is reported, not defaulted.** That is asymmetric
with `readiness.kind`, which falls back to the weakest observation, and the asymmetry is the
point: a weaker readiness check costs a little certainty, while a silently substituted start
type registers a service under a policy the declaration did not ask for — which its author
discovers at the next boot of a machine that is not theirs.

**Two things this step deliberately cannot say.**

1. **There is no `kind`.** CR-34 considered "registration fields plus a kind" — *registers
   itself* against *needs a wrapper* — and rejected it because it does not solve the problem:
   Apache and MySQL can register themselves, nginx and `php-cgi` never will, so a declared
   kind ends with *both* mechanisms in the solution and the difference between two tools
   living in a code path. That is Rule 3 erosion by exactly the route the conformance scan
   exists to catch. **The absence is the benefit**, and it is protected rather than trusted:
   `ServiceRegistrationConformanceTests` pins this step's members by name, so reintroducing a
   kind means editing a test that says why there is not one.
2. **There is no service name.** It is **derived by the application** from the Package
   identifier and the installed version (CR-34 consequence 2), which buys two properties a
   declared name could not: two declarations cannot collide on one, and an entry stranded by a
   failed removal is identifiable as ours by inspection — every one of them begins
   `DevServer_`, which is what a user reads in the Services applet and what the elevated
   helper checks before it touches anything.

### Rules the kinds obey

1. **`invoke` and `defineService` may only name an executable inside this package's
   own installed root.** An absolute path, or one escaping the root, is a declaration
   validation error — not a runtime check that might be reached late.
2. **Arguments are a list, never a string.** Each element becomes exactly one
   argument. There is no shell, so there is nothing to escape and nothing to inject.

   **`placeArtifact` has no arguments and no timeout, because it starts nothing.** Its
   `target` is relative and confined exactly as an executable's path is — refused at
   validation for being rooted or for climbing out with `..`, and confirmed again at
   execution against the resolved path. Without that, a step that merely *copies* could
   still drop a verified-but-arbitrary file anywhere the user can write, a startup folder
   included; the copy is safe because of where it may land, not because copying is
   harmless.
3. **Substitutions are resolved by the interpreter, from a fixed set** —
   `{root}`, `{dataDir}`, `{version}`, `{line}`, `{port}`, `{documentRoot}`, `{runtimeAddress}`.
   `{line}` is the leading numbers of `{version}`, as many as `updates.line` says (`14` CR-56).
   A declaration cannot introduce a new substitution name, because a declaration that
   can name arbitrary values is a language.

   **The last two were added 2026-08-01, and this is the record of it.** Revision 1.2
   wrote this rule as "the four, and configuration values the Configuration Manager
   supplies" — a clause with nothing behind it, because the validator pinned exactly four
   and refused everything else. So the format could not say the two things CR-35's binding
   needs: **which directory a server publishes**, and **where the runtime it hands dynamic
   requests to is listening**. §4.7 is the pair of declarations that needed them.

   It is the same kind of change as `placeArtifact` and is reviewed on the same terms — a
   **code change reviewed as an architecture change**, visible in three places somebody had
   to edit by hand: the validator's list, a conformance test that now pins the six names,
   and this rule. The vague clause is gone with it; a set that ends in "and whatever else
   is supplied" is not a closed set, and Section 1's claim rests on the closure being real.

   **Both new names are supplied values, and neither names a tool.** They are facts about
   one machine's installation rather than constants, so they arrive through CR-29(b)'s
   channel — an operation nobody answered is refused before it is approved, instead of run
   against a literal that is right on the machine it was typed on and silently wrong on
   every other. And they describe *roles* — what publishes files, what answers a dynamic
   request — because this vocabulary lives in `DevServer.Packages`, which is scanned for
   tool names and fails the build on one occurrence.

   **What they still cannot do, stated rather than glossed.** `{runtimeAddress}` is
   *supplied*, not *offered*: nothing in this application can resolve another Package's
   installed location and propose it, so a developer types the address themselves. CR-35's
   open half asked for the Configuration screen to be able to offer it, and that half is
   still open.
4. **Every path is resolved and confirmed to remain under its intended root** before
   anything is written (C37, and the zip-slip case specifically).
5. **No step may require elevation.** A declaration whose installer needs it is rejected
   at validation with that stated reason, rather than failing at the point where the user
   has already committed.

   **Revised 2026-08-01, and revised rather than deleted.** As written this rule cited
   CR-13, which refused elevation outright — and under that decision it was exactly right.
   CR-13 revision 2 withdrew the refusal and CR-3 then made registering a Windows service
   an elevated act, so a rule that still read "nothing here ever needs privilege" would now
   be false. What survives is the half that was load-bearing, and it is narrower and
   stronger than the original sentence:

   - **A step still never runs elevated.** Every one of the seven kinds executes in the
     unelevated application, and a `runInstaller` whose artifact demands privilege is
     refused at validation exactly as before.
   - **Registration is not a step.** It is an act of the *operation* — the installation, the
     repair, the removal — performed through two closed verbs on the elevated helper (CR-3).
     Keeping it out of the step list is not bookkeeping: a step that raised a consent prompt
     would interrupt an operation the user has already approved, with a restore point held
     open behind it.
   - **It has its own approval, and it stays refusable.** The operation names the
     registration in its effect list before the user consents (CR-13 revision 2 consequence
     2), and Windows raises a second prompt of its own. Declining leaves the Package
     installed, working, and without a service the user can control — reported as that,
     never as a failed installation (consequence 4).

   This is recorded beside the rule rather than in place of it for the reason `14` §21
   records CR-4 revision 2 beside CR-4: the original was correct under the decision it was
   written for, and a reader who meets only the replacement cannot tell whether the
   constraint was reconsidered or forgotten.
6. **Steps are ordered and each reports its outcome.** The Rule 6 pipeline stops at
   the first failure, restores the captured state, and reports what completed.
7. **An operation a Package does not need is absent, never empty.** An empty step
   list runs nothing and reports success, which the user reads as *it was repaired*.
   Absence is reported as an unsupported operation instead. Both halves are enforced
   rather than trusted: the validator rejects an empty list, and the pipeline rejects
   a request that carries no steps.
8. **`remove` does not declare the deletion, and is therefore optional.** Removal
   deletes exactly one versioned root — the path the Version Manager derives from
   identity and version — and it is driven by the **installation record**, never by
   this file (`14` CR-14 and §10.4). Declarations are shipped content that a later
   application update replaces; a removal read from today's declaration would undo
   yesterday's installation, deleting paths that were never created and leaving the
   ones that were.

   What a declared `remove` carries is only the work the record cannot express: a
   step that must run *before* the root goes, because the Package ships its own
   uninstaller. **A Package that declares no `remove` is still removable** — its
   removal simply never needed this file. That is the one place rule 7's reading of
   absence does not apply, and it is stated here because the alternative is a
   declaration author adding a `remove` "for completeness" that duplicates the
   derived deletion and then fails against paths that are already gone.

   Two consequences follow, and both are asserted over the shipped catalog rather
   than left to review: a `remove` step may only be `invoke`, because every other
   kind writes something during a teardown; and no `remove` step may name
   `{dataDir}`, which resolves outside the root by construction and holds user work
   the Package merely hosted (`14` CR-14 rule 2).
9. **Update, repair and remove run behind a restore point; install does not**
   (`14` CR-23). Captured: the installation record, the rendered configuration under
   the root, and the declared service definition. Not captured: the artifact payload,
   which is re-retrieved and re-verified rather than un-deleted. A step these three
   operations carry must therefore be one that is **safe to repeat**, because the
   protection covers what the application wrote and not what a tool wrote about
   itself — §4.2 shows the step that fails this test and is consequently declared
   only for `install`.

## 3.6 Sites

Optional, for a web server that can serve one site per Project (`14` CR-53):

```json
"sites": {
  "template": "nginx-site.conf.template",
  "file": "{root}/conf/sites.conf",
  "includedBy": "{root}/conf/nginx.conf",
  "publicFolders": ["public"],
  "secureTemplate": "nginx-site-secure.conf.template"
}
```

`template` describes one site and is given `root`, `port`, `host`, `documentRoot` and
`runtimeAddress`. Every site is written to `file`, which the settings in `includedBy` must read.
Both start with `{root}/`. `publicFolders` are published instead of the Project's folder when only
they hold a first page. The port is the one the service's `readiness` names.

`secureTemplate` describes the same site over HTTPS and is written after `template` once the user
turned HTTPS on (CR-55). It is also given `securePort`, `certificate` and `certificateKey`.
`secureServerTemplate`, when present, is written once before every site, for a server that needs
something said once.

`unknownTemplate` refuses every name that is no site's. It is written after every site, at each start and
also when there are none, and is given `root`, `port`, `securePort`, `certificate` and `certificateKey`.
`secureUnknownTemplate` is the same over HTTPS and has to be there when `secureTemplate` is. A web server
without them can serve projects and is never used to share one.

`folderTemplate` describes one page (§3.8) as a folder of the web server's own address, and is given
`path` as well. Those are written to `foldersFile`, which `includedBy` must read. Both or neither.

## 3.7 Updates

Where the Package's provider lists its versions (`14` CR-54):

```json
"updates": {
  "lists": ["https://nodejs.org/dist/index.json"],
  "pattern": "\"version\":\"v(?<version>\\d+\\.\\d+\\.\\d+)\"[^{}]*\"lts\":\"",
  "line": 1,
  "source": "https://nodejs.org/dist/v{version}/node-v{version}-win-x64.zip",
  "alternatives": [],
  "checksum": {
    "location": "https://nodejs.org/dist/v{version}/SHASUMS256.txt",
    "pattern": "(?<sha256>[0-9a-f]{64})  node-v{version}-win-x64\\.zip"
  }
}
```

`pattern` names `version`, and any other part an address needs. `line` is how many leading numbers
make one release line; the newest version of each is offered. `staysInLine` keeps an update in the
line it started from, for a database whose next line cannot read this one's files. The digest is `sha256` in `pattern`, or
in the `checksum` document. A provider that publishes neither gives `signature` instead: `location`,
the `key` shipped with the application, and its `fingerprint`. Every address is HTTPS with the
server written out.

## 3.8 Tools

Optional, for a Package that is a page and not a program (`14` CR-56):

```json
"tool": {
  "host": "adminer",
  "connections": {
    "file": "{root}/.connections.json",
    "to": [
      { "id": "postgresql", "user": "postgres", "open": "pgsql=127.0.0.1:{port}&username=postgres" }
    ]
  }
}
```

It is served at `host`.localhost, and at localhost/`host`, by whichever web server is installed, on the newest installed
runtime its `dependsOn` accepts. Before any service starts, `file` is rewritten with every installed
database named in `to`. `open` is what follows `?` to open the page on one of them, and `openDatabase`, optional, the same
for one database on it, whose name is `{database}`. The file's name
starts with a dot because the web servers give out no such file.

`page`, on its own and beside no `tool`, is for a Package whose own service serves a page (`14`
CR-64), such as `"page": "/"`. It is the path on the port the service's `readiness` names. Opening it
starts that service and needs no web server.

## 3.9 Logs

`logs` lists what the Package writes (`14` CR-63), each with a `kind`, `errors` or `requests`, and a
`file` that begins with `{root}/` or `{dataDir}/`. The file name may hold a `*`, for a program that names
its log after the computer; the newest match is read. The log of the service itself is never declared.

## 3.10 Modules

`modules` describes the parts of a Package that its settings file turns on one by one (`14` CR-62):

| Field | What it says |
|---|---|
| `value` | The configuration value that holds the names that are on, separated by commas; `none` when all are off |
| `lines` | The template value that becomes one line for each of them |
| `folder`, `prefix`, `suffix` | Where the files are, and what surrounds the name in a file name |
| `setting` | What turns one on: `setting=name` |
| `core`, `coreSetting` | The ones that need another setting for it |
| `hidden` | The ones never offered |

## 3.11 A Package that is part of another

`partOf` names the Package this is one module of (`14` CR-62). It has versions, `updates` and one step,
`placeArtifact`, whose target is where the module goes. It appears in no list. Its version begins with the
release line of its owner, so `8.5.3.5.3` is version 3.5.3 for 8.5, and `updates.line` says how many
numbers that is. `updates.version` composes such a version from the parts the pattern names, for a
provider that writes them in another order. Where one archive holds the
files for several lines, `entry` names the line with `{lineDigits}`, as in `85` for 8.5, and `updates` is left out.

`"personal": true` beside it says that the module is the developer's own choice, as a debugger is, and not
something a Project needs (`14` CR-71).

`placeArtifact` may name an `entry` when the artifact is an archive: the one file wanted, by name, with
`*` for the part a vendor changes. Two files that match are refused.

`{programs}` is the folder with the tools there is one of (`placement: Shared`). A digest in `updates` is
called `sha256` or `sha512`, whichever the provider publishes.

`dumps` names two files inside the installation (`14` CR-72): `script`, which the Package reads before every page and
which is there once it can send what `dump()` shows, and `watch`, where it looks whether anybody listens.

`tunnel` describes a program that gives a local site a public address (`14` CR-73): its `executable` and
`arguments`, where `{address}` is the site and `{control}` a place on this computer to ask it, then `namePath`
with `namePattern` for the public name, and `readyPath`, which answers with success once visitors get through.
The pattern is what keeps anything but a name out of a web server's settings.

## 3.12 Databases

`databases` says how to work with what is inside a database server (`14` CR-65). `user` is the account of a
fresh installation, `own` the databases the server keeps for itself, and `environment` what the programs
need set. `list`, `create`, `remove`, `save` and `load` each name an `executable` inside the installation
and its `arguments`, where `{host}` and `{port}` say where the server is, `{user}` who signs in and `{database}` the name. Every one but `list`
has to use `{database}`. `list` writes one name on each line, `save` writes the database as text, and
`load` reads that text.

A dump holds the tables' own character set and sort order, and not the database's. Two optional fields keep that,
and a declaration has both or neither:

- `describe` is a program like the others. It writes what the database was made with as `name=value` lines, where a name is
  small English letters. The backup keeps them in its first line, which is a comment and is not given to `load`.
- `createAs` is a list of programs that make a database with those values, where `{name}` stands for one. The first
  whose values are all known is run. Every name in it has to appear as `name=` in `describe`.

```
"describe": { "executable": "bin/client.exe", "arguments": ["--execute=SELECT CONCAT('charset=', …) … WHERE … = '{database}'"] },
"createAs": [
  { "executable": "bin/client.exe", "arguments": ["--execute=CREATE DATABASE `{database}` CHARACTER SET '{charset}'"] }
]
```

A value may have been changed in the file, so only English letters, digits, spaces and `_ - . @ = , ( ) & +` are let
through; put it between single quotes in a statement. `create` is used for a backup without this line, and when the
server refuses `createAs`, which is told to the user.

`connect`, optional, says how the same programs sign in with an account the user gave, and to a server somewhere else (`14` CR-109):

```json
"connect": { "port": 3306, "password": "CLIENT_PASSWORD", "change": { "--skip-tls": ["--tls", "--no-verify"] } }
```

`port` is where such a server usually is. `password` is the setting of the environment the programs read the password from; it is never an argument.
`change` puts other arguments in the place of one, or none, whenever such an account is used. With `connect` every program has to use `{host}`, `{port}` and
`{user}`. `ready` and `rescue` are never run on a server somewhere else.

`encrypted` in `connect` is like `change`, for when the user says that the way there is encrypted. Without it nobody is asked. `change` may be what brings `{user}` in, for a server that asks nobody
who they are at first; `user` is empty then.

A program whose place begins with `{programs}/` comes with the Package that `programs` names (`14` CR-110). `"makesItself": true` says that a database is there once something is written into it: `create` is then only run to find out whether an
account may do that. `format` names the `extension` of the files `save` writes, and how one `begins`, when they are not text. `@mongodb` as `executable` is DevServer itself, with `--host`, `--port`, `--database`,
`--command` as JSON and `--answer`, a path into the answer. `"password": "@secret"` gives the password in a file instead of the environment: `{secret}` stands for its path, and it holds one line, `password: "…"`.

In `OutsideServers.json` `connect` also has `address`, how `{host}` and `{port}` are written for its program, without which none can be added; `account`, which is let into the folder for the files
when such a server is on this computer; `programs`, what the user has to install; and `elsewhere`, which is `change` for an added server whoever signs in.

`content`, optional, is a program that writes one line for each table, view, routine and event in `{database}`, and nothing
for an empty one. Without it every database counts as one that holds something, and importing into it asks first.

`ready`, optional, is a program that runs before `load` and before a file is imported. It is for a server that gives out more
than it takes in by itself, such as a value larger than its limit for one statement: without it such a database could be saved
and deleted, and never restored. When it fails the file is read all the same.

`import`, optional, says how a file that was made elsewhere is read into `{database}`. It names an `executable` and `arguments`
like the others, and what has to be known of the server's language:

```json
"import": {
  "executable": "bin/client.exe",
  "arguments": ["--port={port}", "--binary-mode", "{database}"],
  "syntax": ["backslash", "delimiter"],
  "leaveOut": ["^USE\\s+(?<database>\\S+)$"],
  "accounts": ["^GRANT\\s"],
  "lines": ["^USE\\s+(?<database>\\w+)$"],
  "naming": ["^INSERT\\s+INTO\\s+(?<database>\\w+)\\.\\w"],
  "dataAfter": ["^COPY\\s+\\w+\\s+FROM\\s+stdin\\b"],
  "cut": ["^CREATE\\s+(?<cut>DEFINER\\s*=\\s*\\S+)"],
  "refuse": ["\\bINTO\\s+OUTFILE\\b"],
  "refuseStart": ["^SHUTDOWN\\b"],
  "before": ["\\restrict {random}"],
  "after": ["\\unrestrict {random}"],
  "otherFormats": ["PGDMP"]
}
```

| Field | What it says |
|---|---|
| `syntax` | How to see where a statement ends. `backslash`: in quoted text a backslash takes the next character along. `escapeText`: only in text that begins with `E'`. `hash`: `#` begins a comment, `--` only before a space, and only a line feed ends one. `conditional`: what is between `/*!` and `*/` is a statement. `delimiter`: a line `DELIMITER x` changes what ends a statement. `dollar`: text can stand between `$$` or `$name$`. `nested`: comments hold comments. Any other word is refused |
| `leaveOut` | Statements that are not for one database: they make one or go to one. They are not given to the program. The group `database` is the name they use, and the user is told when it is not the database that was chosen. More than one name refuses the file |
| `accounts` | Statements about accounts, owners, rights and the server as a whole. They are left out like the others, and the user is told that something was |
| `lines` | Statements of `leaveOut` that end with their line, whatever else ends one. Without it what follows on the next lines would be left out with them |
| `naming` | Statements that write into the database they name, whatever was chosen. Each needs the group `database`. A file with another name than the chosen one is refused |
| `dataAfter` | Statements after which lines of data follow, up to a line with `\.` alone. The pattern has to fit those and no others: the filter reads what follows as data, and if the program does not, the file can hide a command there |
| `cut` | Statements of which one part, the group `cut`, is left out: the account that made a view or a routine. When it is not known on this server the view cannot be read, and the database cannot even be backed up. Tried on the statement as it is in the file, comments included |
| `refuse` | Words that may stand nowhere in a statement, because they reach out of the database. Tried on all of a statement, without what is in quotes, and the only list whose patterns need no `^` |
| `refuseStart` | Statements that are refused: those that carry out a text nobody has looked at, and those after which quotes mean something else |
| `before`, `after` | Lines the program is given before and after the file. `{random}` is one word that is another one each time. For a program that can be told to take no commands from what it reads |
| `otherFormats` | How files begin that are the server's own format and not text |

Every other pattern begins with `^` and is tried on the start of a statement: comments are taken out of it, and the marks of a
conditional one. Where servers differ in whether they carry out what is conditional, it is tried on both readings. Capital letters do not matter. It must work without looking ahead or back
(`RegexOptions.NonBacktracking`), so that no file can make it slow. A command for the program itself, which begins with a
backslash outside of any text, is only accepted when `leaveOut` fits it, and refuses the file otherwise: such a command can
start any program. This check keeps out what a dump never holds. It is no wall against somebody who writes a file to do harm: a
routine or an event can put a statement together when it runs, and the program uses an account with every right. The arguments have to switch off what else the program does by itself, and make it end at the first error.

`rescue` says how the databases are brought back when the files of the server are damaged (`14` CR-108):

| Field | Meaning |
|---|---|
| `signs`, `otherReasons` | Patterns for what the server says. It is offered when one of the first fits a line and none of the second fits any |
| `arguments` | What the server is started with besides its usual arguments. `{data}` is the copy, and `{port}` a port of its own |
| `make` | The program that makes new and empty files in `{data}` |
| `own` | Folders among the files that are no databases |
| `tables`, `without` | What writes the names of the tables of `{database}`, and the argument that leaves `{table}` out when it is saved |
| `attempts` | What is tried, the gentlest first. `arguments` are added; `remove` are files that go; `take` are files that come from a new set. With `bring` the server runs on new files, gets those of each table, which end with `tableFile`, and is told to take them in. `losesExtras` says that procedures are not there in it |

An attempt is worth nothing before a real server was damaged and came back with it. `tests/DevServer.EndToEnd --rescue` does that.

**`OutsideServers.json`** describes servers that have an installer of their own (`14` CR-107). `service` is a pattern for the name Windows has for them, with the group `instance`, and `address`
what a program connects to then; `usualService` and `usualAddress` are the same for the one without a name. `account` is who the server runs as. `program` lists where its command line program
can be, under Program Files, the newest first. In `databases`, `arguments` come before each of the statements, and `{file}` in `save` and `load` is a file the server writes and reads itself, of the
kind `format` names.

In `ProjectTypes.json`, a database server of another tool (`tools`, `databases`) may have `describe`, the same question as
one SQL text, and `events`, a list of questions for the names of a database's scheduled events. The first one the server
answers counts. An import does not bring the events along. It names them.

`editors` in the same file lists the programs a project can be opened in: `id`, by which the user's choice is kept, `name`,
`program`, the file that is started, and `places`, the folders it is installed in. A place begins with a variable of Windows,
and `*` stands for any part of one folder's name. Of several the newest is used.

## 3.13 A version that has ended (CR-76)

`"ended": true` on a version says that its makers no longer mend it. It can be installed, and the list says that it
is for old projects only.

## 3.14 Versions a project asks for (CR-77)

- `"versionFiles": [".nvmrc", ".node-version"]` names the files in which a project says which version it wants. The first
  that is there is read, and only its first line.
- `"onPath": true` makes the first version installed the one a terminal finds.

## 3.15 Sites that pass on (CR-79)

`"appTemplate"` and `"secureAppTemplate"` in `sites` write the site of a project that a program of its own answers for.
They know `{appHost}` and `{appPort}` beside the rest. Without them the project is not served, and that is said.

## 3.16 Versions in parts, and programs for some projects only (CR-80)

- `parts` on a version lists further archives that are unpacked over the first with the same step: a `name`, a `source` and a
  `reference` into the trust list. In `updates` the same list says where each part of a new version is, and `reference` is
  the address of its digest, read with `checksum.pattern`. A version whose parts cannot all be checked is not offered.
- `extractArchive` reads `.zip` and `.tar.gz`. Links and devices in either are refused.
- `"onlyWhereUsed": true` keeps a package's programs out of the terminals of projects that do not use it.

In `ProjectTypes.json`, a step of `create` may also say `makes`, the folder the program makes itself, whose content becomes the
project's; `with`, the database packages it is for, or `[]` for a project without a server; and `minutes`, how long it may
be silent. `{folder}` in `arguments` and `makes` is the project's folder as a plain name. `settings.without` is written when
there is no database server. `requires` also reads the dependencies in a `.toml` file.

What a copy from a repository still needs is `restore`, on the kind itself or inside its `create`: `files` before the settings
and the database are made, `finish` after, and `runs`, the programs it always runs with (`program`, and `by`, the package that
brings it). Its steps know more than those of `create`:

- `gives` names files or folders of which one is there once the step was done. Name what appears last, or work that was cut
  short looks done. A step whose `gives` is there is not run, and one whose is not is what the project lacks. Of several steps
  that give the same folder the first that can be used is run, as with the three package managers of Node.js.
- `where` says which projects it is for: `any`, files of which one is there, and `file` with `lists`, a JSON file that has
  something in one of these lists, or `named` in it.
- `by` is the package that brings the program. `anywhere` also takes the user's own copy, from the search path and from
  `places`. `hint` is the command that brings a program no package has; such a step is passed over while it is not there.
- `when` is `noKey`, only while the settings have no key, or `newDatabase`, only for a database without its tables.
- `instead` names one of the kind's `processes` that makes the step needless while it runs, as Vite does for what is built. A
  step with it is run with the rest, unless that command is on. Alone it does not make a project "not ready", because the
  developer may run that command by hand.
- In `files` a step without a program only says what has to be there.

In `settings`, `key` names the value `noKey` asks for, `fileDatabases` the databases that are a file in the project, and in
`with` `same` is another value for the same server and `usualPort` the port that is meant when the settings name none.

`logs` on a kind lists what its own code writes: `file`, in which only the name may hold a `*`; `needs`, the switches in a
settings file of the format `defines` that have to be on first; and `off`, those turned off with them where the file says
nothing about them.

## 3.16.1 Why a first page fails (`PageProblems.json`)

`Content/PageProblems.json` holds what is known of the reasons why the first page of a project fails. "Check the site" asks
for the page once and compares the answer, the lines that were written to the logs meanwhile, and the page itself with them.
A reason that is added there needs two texts and no code.

`causes` are tried in their order, and the first that fits is said. Every condition that is given has to hold:

- `id` names the text: `no-first-page` is `SiteCheck_Cause_NoFirstPage` in both languages, with `{0}` for what it is about and
  `{1}` for where that is set. `…_Unnamed` and `…_Plain` are used where the one or the other is not known.
- `status`: the answers it can be behind, where 0 is no answer. Without it a reason counts only for what is certainly a
  failure: 500 and above, and an error printed into the page (`failures`). A 401, 403, 404 or a redirect can be right, so a
  reason for one of them has to name it and say what else is so.
- `says`: patterns of which one fits a line of a log or of the page. The group `name` is what the reason is about. `names` is
  the same for lines that do not say it: the name, and the patterns that mean it, as with the extensions of PHP.
- `leadsTo`: where a redirect goes. `page`: what the page holds. `ends`: only where the page ended itself with `dd()`.
- `without`: first pages of which none is there. `state`: what does not run: `databaseStopped`, `serverStopped`,
  `programStopped`; `hasProgram` is any project whose own program answers.
- `remedy`: `prepare`, `makeTables`, `startServer`, `turnOnModule` and `useVersion` (both with `package`), `checkLogin`,
  `checkPlace`, `openFolder`, `showProgramLog`, or nothing. The set is closed, and none of them deletes or overwrites anything.
  Each is offered only where it is possible, and a reason that turns out not to be so is passed over.

`messages` find what went wrong in a line, the best first, with the group `message`; `places` its file and line. A place counts
only in the project's own code: not in `libraries`, and for a file every page goes through (`entrances`) only where the
message itself names it. Lines that name another project are left out, because projects share their servers' logs.

A pattern gets 200 ms for a line. A file with a mistake in it is refused as a whole, and only the plain result is said then.

## 3.17 Secrets (CR-84)

`"secrets": ["key"]` names values that are suggested as random text, another for every installation, instead of a text in
`defaults` that everybody would know. A secret is a setting like the others: `{key}` in a step stands for it, it is kept
through an update, and a project's settings may name it. It cannot be in `defaults` too.

## 3.18 What kind of setting a value is

`values` says what each of the values is that somebody decides, so that no screen has to know it by name:

```json
"values": {
  "port": { "kind": "port" },
  "mailPort": { "kind": "port", "place": "mail" }
}
```

| `kind` | What it means |
|---|---|
| `text` | Anything. Nothing is checked |
| `port` | A port on this computer. It is checked, no two installations are given the same one, and the field says who has it |
| `folder` | A folder. It has to be there, and has buttons to choose and open it. A web server installed without the form gets an empty one |
| `address` | A host and a port. The installed runtimes the Package accepts are offered |
| `modules` | The list `modules.value` names (§3.10), changed with switches. For that value and no other |

`place` is for a port the user needs besides the one the Package answers on. Its address, `127.0.0.1` and the port, is then
among the addresses of the Package. The word chooses the text: `Packages_Place_Mail` and `Packages_Place_Mail_Hint` in the
application's texts, where the hint may hold the port as `{0}`. A word without a text is shown under the name of the setting.

Only a value that a step may name (§3.5, rule 3) and that somebody decides can be described, and that set stays closed: a new
name is still a reviewed change of the validator, and nothing else is. A value without a `kind` is told by its name as before:
one that ends in `port` is a port, `documentRoot` a folder, `runtimeAddress` an address, `extensions` modules and any other a
text. Every shipped declaration says it. Saying it changes nothing in an installation, so `revision` stays.

---

# 4. The Proof

Four tools, chosen because they fail a naive uniform format in four different ways.
If the kinds express all of them without a branch on identity, the claim in
Section 1 holds. If they do not, this document is the refutation and `14` §2.2, §5.6
and §18.3 are corrected accordingly.

**Revision 1.2 added the fourth (§4.5) and it is the interesting one**, because it is the
first tool the existing kinds could *not* express. Section 1's claim survives it — but
only in its corrected form: the first half held for three tools and the second half was
what the fourth needed. A document that had shipped the slogan rather than the correction
would have met this tool with a branch on identity.

**Revision 1.1 of this section.** Revision 1.0 printed `install` and `repair` only,
while §4.4 beneath it already claimed `update` and `remove` for all three tools. The
verdict table was asserting coverage the declarations beside it did not carry, which
is the precise failure Section 1 says a proof exists to prevent — a slogan surviving
because nothing checked it. The blocks below are now the shipped declarations
verbatim, so the claim and the artifact cannot drift apart again without the
shipped-catalog suite failing. The correction changed nothing in the format; what it
changed in this document is §3.5 rules 7 to 9, which had to state the removal and
restore-point rules the new operations depend on before the operations could be
written (Rule 15).

## 4.1 Shape one — an archive (PHP)

The easy case, included as the baseline. Retrieve, expand, write one configuration
file — **and, since `14` CR-40 was answered on 2026-08-02, declare one service.**

**Why a runtime declares a service at all, recorded here because it reads as odd.** A
web server hands a dynamic request over a local port to a gateway process that lives inside
*this* Package's installed root. §3.5 rule 1 confines `defineService` to the declaring
Package's own root, so the server cannot declare it and this declaration is the only place
it can be declared. Before CR-40 was answered nothing started that process: both servers
installed, registered, started, and answered the tool's own gateway error on the first
dynamic page. The alternatives are recorded in `14` §21 and were rejected there — the
shorter one is that a service declared by nginx **inside PHP's folder** survives PHP's
removal, which is the defect CR-3(a) exists to prevent.

So this shape is now the baseline **and** the second Package in the catalog that runs. The
step is the same one §4.2 uses; nothing about the format was stretched to hold it.

```json
{
  "id": "php",
  "name": "PHP",
  "type": "Runtime",
  "descriptionCode": "PackageDescription_Php",
  "revision": "1",

  "versions": [
    {
      "version": "8.3.14",
      "source": "php-8.3.14-nts-Win32-vs16-x64.zip",
      "reference": "php/8.3.14"
    },
    {
      "version": "8.2.26",
      "source": "php-8.2.26-nts-Win32-vs16-x64.zip",
      "reference": "php/8.2.26"
    }
  ],

  "discovery": {
    "wellKnown": [
      { "folder": "LocalApplicationData", "relative": "Programs/php/php.exe" }
    ],
    "path": ["php.exe"],
    "versionProbe": {
      "executable": "php.exe",
      "argument": "-v",
      "pattern": "PHP (\\d+\\.\\d+\\.\\d+)"
    }
  },

  "defaults": {
    "port": "9000"
  },

  "operations": {
    "install": [
      { "kind": "extractArchive", "strip": 0 },
      {
        "kind": "renderTemplate",
        "template": "php.ini.template",
        "target": "{root}/php.ini",
        "values": { "extensionDir": "{root}/ext" }
      },
      {
        "kind": "defineService",
        "executable": "php-cgi.exe",
        "arguments": ["-b", "127.0.0.1:{port}"],
        "displayName": "PHP FastCGI (DevServer)",
        "startType": "manual",
        "account": "localSystem",
        "readiness": { "kind": "port", "port": "{port}", "timeout": "00:00:30" }
      }
    ],

    "update": [
      { "kind": "extractArchive", "strip": 0 },
      {
        "kind": "renderTemplate",
        "template": "php.ini.template",
        "target": "{root}/php.ini",
        "values": { "extensionDir": "{root}/ext" }
      },
      {
        "kind": "defineService",
        "executable": "php-cgi.exe",
        "arguments": ["-b", "127.0.0.1:{port}"],
        "displayName": "PHP FastCGI (DevServer)",
        "startType": "manual",
        "account": "localSystem",
        "readiness": { "kind": "port", "port": "{port}", "timeout": "00:00:30" }
      }
    ],

    "repair": [
      { "kind": "extractArchive", "strip": 0 },
      {
        "kind": "renderTemplate",
        "template": "php.ini.template",
        "target": "{root}/php.ini",
        "values": { "extensionDir": "{root}/ext" }
      },
      {
        "kind": "defineService",
        "executable": "php-cgi.exe",
        "arguments": ["-b", "127.0.0.1:{port}"],
        "displayName": "PHP FastCGI (DevServer)",
        "startType": "manual",
        "account": "localSystem",
        "readiness": { "kind": "port", "port": "{port}", "timeout": "00:00:30" }
      }
    ]
  }
}
```

`update` is `install` again, and that is a property of the root rather than a
shortcut: the versioned root is derived from identity **and** version, so extracting a
different version writes to a different path and the working installation is still
there if the update fails.

`repair` repeats both steps rather than only the template. Re-extracting from the
re-verified artifact is what makes a deleted extension DLL repairable; a repair that
rewrote `php.ini` alone would complete, report success, and fix nothing — which
`14` §13.3 rule 1 treats as worse than reporting that it could not.

There is no `remove`. Deleting the versioned root is derived from the installation
record (§3.5 rule 8), and this shape needs nothing to happen first. An empty `remove`,
or one that repeated the derived deletion, is exactly what rules 7 and 8 exist to
forbid. **It still deregisters the service**, because deregistration is keyed on the
derived name and driven by what the machine holds rather than by this file (CR-3(a),
`14` CR-40 consequence 4) — which is why the service could be added here without adding
a `remove` beside it.

**Four things about the service step, each a decision rather than a formality.**

1. **The bind switch is the tool's own, and it was read rather than recalled.** PHP's
   manual documents the gateway binary being started as `php -b <address>` against a
   `host:port` or a socket, and the loopback address is written into the arguments on
   purpose: the listener answers this machine's web servers and nothing on the network.
   It is not a port literal — §3.5 rule 3's `{port}` is substituted into it, which is
   what keeps the shipped-catalog rule against hard-coded ports true.
2. **The port is suggested, not required to be typed.** `defaults` carries it, so a
   developer who accepts what they are offered gets a runtime and a web server that agree
   (`14` CR-40 consequence 2). That agreement is shipped content and is asserted over the
   catalog, because CR-39 is still open: nothing in this application can resolve another
   Package's installed location and *offer* it, so two suggestions matching is the only
   thing that makes a fresh install work with no typing.
3. **Readiness is the same port**, so a start reports Running when something is actually
   accepting connections there rather than when the Service Control Manager accepted the
   request.
4. **One listener serves every web server, and therefore one version serves every site.**
   Switching the default version changes all of them at once. That is a real limitation of
   this shape and is stated in `14` CR-40 consequence 3 rather than discovered.

**One property of the tool, recorded so it is never "fixed" in the wrong place.** Windows
has no process manager for this runtime; the gateway binary serves **one request at a time
per process**, so a slow page blocks the next. The usual answer is several instances on
different ports. If that is ever wanted it is wanted in a declaration — a worker pool is not
something the Core may learn (`14` CR-40).

**And one thing this format cannot say, raised rather than worked around.** The gateway
binary reads an **environment variable** to decide how many requests a process serves before
it exits, and PHP's own IIS instructions set it explicitly rather than relying on whatever
the built-in value is. `defineService` carries an executable, arguments, a readiness probe
and the four registration fields — **it cannot carry an environment variable**, and there is
no `.ini` directive that substitutes for this one. So a listener that reaches that count
exits, the generic host follows its child out, and the service stops with nothing on screen
but "stopped". Recorded as **`14` CR-42** rather than solved here, because the answer is
either a field on this step or a decision that the built-in value is acceptable, and both are
above this document.

## 4.2 Shape two — a tool that will not start until it initializes itself (MariaDB)

The case that breaks a format designed around "unpack it". The data directory must
exist, a configuration file must be written **before** first start, and the server
must initialize its own system tables by being run once in a special mode. Three
things must happen in order, and none of them is unpacking.

```json
{
  "id": "mariadb",
  "name": "MariaDB",
  "type": "DatabaseServer",
  "descriptionCode": "PackageDescription_MariaDb",
  "revision": "1",

  "versions": [
    {
      "version": "11.4.4",
      "source": "mariadb-11.4.4-winx64.zip",
      "reference": "mariadb/11.4.4"
    }
  ],

  "discovery": {
    "wellKnown": [
      { "folder": "LocalApplicationData", "relative": "Programs/mariadb/bin/mariadbd.exe" }
    ],
    "path": ["mariadbd.exe"],
    "versionProbe": {
      "executable": "bin/mariadbd.exe",
      "argument": "--version",
      "pattern": "Ver (\\d+\\.\\d+\\.\\d+)"
    }
  },

  "operations": {
    "install": [
      { "kind": "extractArchive", "strip": 1 },
      { "kind": "ensureDirectory", "path": "{dataDir}" },
      {
        "kind": "renderTemplate",
        "template": "mariadb.ini.template",
        "target": "{root}/my.ini",
        "values": { "dataDir": "{dataDir}", "port": "{port}" }
      },
      {
        "kind": "invoke",
        "executable": "bin/mariadb-install-db.exe",
        "arguments": ["--datadir={dataDir}", "--port={port}"],
        "timeout": "00:05:00"
      },
      {
        "kind": "defineService",
        "executable": "bin/mariadbd.exe",
        "arguments": ["--defaults-file={root}/my.ini"],
        "displayName": "MariaDB (DevServer)",
        "startType": "manual",
        "account": "localSystem",
        "readiness": { "kind": "port", "port": "{port}", "timeout": "00:00:30" }
      }
    ],

    "update": [
      { "kind": "extractArchive", "strip": 1 },
      {
        "kind": "renderTemplate",
        "template": "mariadb.ini.template",
        "target": "{root}/my.ini",
        "values": { "dataDir": "{dataDir}", "port": "{port}" }
      },
      {
        "kind": "defineService",
        "executable": "bin/mariadbd.exe",
        "arguments": ["--defaults-file={root}/my.ini"],
        "displayName": "MariaDB (DevServer)",
        "startType": "manual",
        "account": "localSystem",
        "readiness": { "kind": "port", "port": "{port}", "timeout": "00:00:30" }
      }
    ],

    "repair": [
      { "kind": "extractArchive", "strip": 1 },
      {
        "kind": "renderTemplate",
        "template": "mariadb.ini.template",
        "target": "{root}/my.ini",
        "values": { "dataDir": "{dataDir}", "port": "{port}" }
      },
      {
        "kind": "defineService",
        "executable": "bin/mariadbd.exe",
        "arguments": ["--defaults-file={root}/my.ini"],
        "displayName": "MariaDB (DevServer)",
        "startType": "manual",
        "account": "localSystem",
        "readiness": { "kind": "port", "port": "{port}", "timeout": "00:00:30" }
      }
    ]
  }
}
```

This shape is the one where the difference between the operations is a decision rather
than a formality, and each omission has its own reason:

1. **`ensureDirectory` on `{dataDir}` appears only in `install`.** By the time an
   update or repair runs, the directory exists. Recreating it when it does *not* is
   worse than leaving it absent: an empty data directory produces a server that starts
   and then fails on its own system tables, whereas a missing one is a condition the
   health check can name and report.
2. **The initializer appears only in `install`.** Run a second time over a populated
   data directory, `mariadb-install-db` either refuses — turning a repair into a
   failure the user cannot act on — or succeeds and overwrites the system tables,
   which is data loss caused by the operation the user chose in order to fix things.
   This is the step §3.5 rule 9 points at: a restore point can put back the
   configuration this application rendered, and cannot put back what the tool wrote
   about itself.
3. **`extractArchive` and `defineService` are repeated**, because both are safe to
   repeat and each repairs something real — a damaged binary, and a service definition
   that was lost or is pointing at the previous version. A repair limited to `my.ini`
   could fix neither.

There is no `remove`, and here the omission is load-bearing rather than tidy.
`{dataDir}` is declared outside the versioned root, so the derived deletion of §3.5
rule 8 retains it by construction and reports it as retained (`14` CR-14 rule 2). Any
`remove` this file could declare would be a way to reach it — which is why the
shipped-catalog suite asserts that no removal anywhere in the catalog so much as
*mentions* `{dataDir}`, rather than asserting something about intent that a
declaration cannot express.

Stopping the server before its root is deleted is not a declared step, and there is no
step kind that stops anything. It does not need one: the process is known to the
application because `defineService` declared it, its lifecycle belongs to the Service
Manager, and the service definition is part of what a removal's restore point captures
(`14` CR-23). A `stopService` kind would be a seventh kind bought for a question the
architecture already answers elsewhere.

**Since CR-3 that sentence has a mechanism behind it rather than an expectation.** The
service name is derived from identity and version, so a removal can ask Windows directly
whether there is an entry, stop it, and deregister it — before a single file is deleted, and
without reading this file at all. Two consequences follow and both are asserted rather than
described: a removal of a Package that declares no service asks the operating system for
nothing and raises no consent prompt, and a removal that **cannot** deregister deletes
nothing, because deleting anyway would produce the stranded entry CR-3(a) exists to prevent
rather than avoid it.

The default port is 3307, not 3306, and that is a consequence of CR-13 rather than a
preference: a developer commonly already has something on 3306, and this application
has no privilege to displace it.

## 4.3 Shape three — a vendor installer (Git)

The case that breaks a format designed around "we place the files". The artifact is
an executable that installs itself; the application's job is to run it with the
arguments that make it silent and user-scoped, then confirm the result.

```json
{
  "id": "git",
  "name": "Git",
  "type": "DevelopmentTool",
  "descriptionCode": "PackageDescription_Git",
  "revision": "1",

  "versions": [
    {
      "version": "2.47.1",
      "source": "Git-2.47.1-64-bit.exe",
      "reference": "git/2.47.1"
    }
  ],

  "discovery": {
    "wellKnown": [
      { "folder": "LocalApplicationData", "relative": "Programs/Git/cmd/git.exe" }
    ],
    "path": ["git.exe"],
    "registry": [
      { "key": "Software/GitForWindows", "value": "InstallPath", "relative": "cmd/git.exe" }
    ],
    "versionProbe": {
      "executable": "cmd/git.exe",
      "argument": "--version",
      "pattern": "git version (\\d+\\.\\d+\\.\\d+)"
    }
  },

  "operations": {
    "install": [
      {
        "kind": "runInstaller",
        "arguments": ["/VERYSILENT", "/NORESTART", "/NOCANCEL", "/SP-", "/CURRENTUSER"],
        "targetArgument": "/DIR={root}"
      }
    ],

    "update": [
      {
        "kind": "runInstaller",
        "arguments": ["/VERYSILENT", "/NORESTART", "/NOCANCEL", "/SP-", "/CURRENTUSER"],
        "targetArgument": "/DIR={root}"
      }
    ],

    "repair": [
      {
        "kind": "runInstaller",
        "arguments": ["/VERYSILENT", "/NORESTART", "/NOCANCEL", "/SP-", "/CURRENTUSER"],
        "targetArgument": "/DIR={root}"
      }
    ],

    "remove": [
      {
        "kind": "invoke",
        "executable": "unins000.exe",
        "arguments": ["/VERYSILENT", "/NORESTART", "/SUPPRESSMSGBOXES"],
        "timeout": "00:10:00"
      }
    ]
  }
}
```

`/CURRENTUSER` is not decoration: it is what keeps this installation inside the
CR-13 boundary. A declaration whose installer cannot install per-user is rejected at
validation, because the alternative is a UAC prompt this application has decided not
to raise.

`update` directs the new version's installer at the new versioned root rather than
upgrading in place, so an update that fails leaves the working installation where it
was — the same property §4.1 gets from extracting into a derived path.

`remove` is the only declared removal in the catalog, and it exists because this is
the only shape whose teardown the installation record cannot describe. A vendor
installer registers its own uninstall entry; deleting the versioned root underneath it
would leave an entry on the machine pointing at nothing, removable through neither
this application nor Windows. So the uninstaller the package itself provides runs
first, and the derived deletion then removes whatever it left behind.

That step is `invoke` and not `runInstaller`: `runInstaller` executes the *retrieved
artifact*, and a removal retrieves nothing. `unins000.exe` is an executable this
package provides, inside its own root — which is what §3.5 rule 1 requires and what
the validator checks, rather than a path the declaration was trusted to have chosen
well.

## 4.5 Shape four — a tool that is one file (Composer)

The case that broke the six. Composer for Windows is distributed as a single
already-runnable `composer.phar`: there is no archive to expand, and the file must **not**
be executed — it is the tool, and running it is the developer's business, not the
installer's. `extractArchive` needs a container it does not have. `runInstaller` does the
one thing that must not happen. So this shape needed the seventh kind, and §3.5 records
that as the reviewed change it is.

```json
{
  "id": "composer",
  "name": "Composer",
  "type": "CommandLineTool",
  "descriptionCode": "PackageDescription_Composer",
  "revision": "1",

  "versions": [
    {
      "version": "2.10.2",
      "source": "https://getcomposer.org/download/2.10.2/composer.phar",
      "reference": "composer/2.10.2"
    },
    {
      "version": "2.2.29",
      "source": "https://getcomposer.org/download/2.2.29/composer.phar",
      "reference": "composer/2.2.29"
    }
  ],

  "dependsOn": [
    { "id": "php", "minimum": "7.2.5" }
  ],

  "discovery": {
    "path": ["composer.bat"]
  },

  "operations": {
    "install": [
      { "kind": "placeArtifact", "target": "composer.phar" }
    ],

    "update": [
      { "kind": "placeArtifact", "target": "composer.phar" }
    ],

    "repair": [
      { "kind": "placeArtifact", "target": "composer.phar" }
    ]
  }
}
```

Three things about it are decisions rather than omissions:

1. **It declares a dependency on `php`, and that dependency is real rather than
   decorative.** A `.phar` is a PHP archive; without PHP it is an inert file. §3.3 rule 2
   makes the missing dependency a reported outcome and not an automatic install, so a user
   who has no PHP is told what is missing rather than having it chosen for them.
2. **It declares no `versionProbe`,** which §2 provides for explicitly: *found, version
   unknown* rather than guessed. Confirming Composer's version means running the phar,
   which means running PHP, which means this application deciding which PHP — a decision
   `14` §13.1 rule 3 says to decline rather than get wrong. Discovery therefore locates a
   `composer.bat` on the user's `PATH` and stops there.
3. **`update` and `repair` are the same single step, and both overwrite.** A repair exists
   for an installation whose file is damaged or gone, so a copy that refused an existing
   destination would fail on exactly the installations that need repairing. There is
   nothing to re-render and nothing to re-initialize; the file is the whole package.

It is also, with `node`, one of the two Packages this catalog can actually retrieve — see
§3.2. That is not a property of the shape; it is a property of somebody having published a
digest.

## 4.6 Verdict

| Requirement | PHP | MariaDB | Git | Composer |
|---|---|---|---|---|
| install | ✅ | ✅ | ✅ | ✅ one file placed, never run |
| update | ✅ new versioned root, configuration re-rendered | ✅ same; data directory untouched, never re-initialized | ✅ new installer at the new root | ✅ new root, new file |
| repair | ✅ re-extract and re-render | ✅ re-extract, re-render, re-declare the service — never the initializer | ✅ installer re-run | ✅ file replaced |
| remove | ✅ derived, nothing declared | ✅ derived; `{dataDir}` retained and reported | ✅ vendor uninstaller, then derived | ✅ derived, nothing declared |
| discovery | ✅ | ✅ | ✅ registry included | ⚠️ located; version deliberately not confirmed |
| diagnostics | ✅ presence + version | ✅ + port readiness | ✅ | ⚠️ presence only |

`node` is not a column: it is §4.1's shape again — an archive with a wrapper directory to
strip — and adding a column for it would suggest the format had been stretched when it had
not. It ships because it is a runtime users need, not because it proves anything.

Composer's two ⚠️ marks are the honest cost of decision 2 above, and they are marked
rather than argued away: this application can tell the user that Composer is on their
machine and cannot tell them which version of it.

The `remove` row is read differently from the rows above it. A ✅ there for PHP and
MariaDB means *the derived deletion is sufficient and the file declares nothing* — not
that a `remove` operation is present. Symmetry in this table would have been the wrong
result, and getting it by declaring a `remove` for all three would have meant a
database server carrying a removal step it does not need, next to the one directory on
the machine that cannot be downloaded again.

**No step names a tool.** Every `kind` is named for what it does. The three
declarations differ only in data — which is the claim, demonstrated rather than
asserted.

**One honest limit.** Update for MariaDB preserves the data directory because the
data directory is declared separately from the versioned root, not because the format
understands databases. A tool that stores state *inside* its program directory would
need a step kind that relocates it. That kind does not exist, and inventing it now
without a tool that needs it would be Rule 8's complexity without measurable value.
The point of the closed set is that adding it later is a visible, reviewed change
rather than a branch someone slips into shared code.

**A second limit, found while closing the update / repair / remove gap.** The format
cannot express "stop this, then delete it", because no step kind stops anything and
removal is not driven by this file at all. For the one shipped Package that defines a
service this costs nothing — §4.2 — because the thing to be stopped was declared by
`defineService` and is therefore already the Service Manager's. A tool needing
something stopped or unregistered that *this file never declared* would have nothing
to say here. Recorded rather than solved, on the same terms as the limit above: an
eighth kind is a reviewed change, not a quiet one.

**Both paragraphs above were written about "the seventh kind" before there was one.** The
seventh has since been added — `placeArtifact`, for §4.5's shape — so the sentence they
were making has now been tested rather than asserted, and what it cost is on record: a
declaration, an executor branch, two hand-edited counts in the conformance suites, and
this document. That is the price the closed set was designed to charge. Neither limit
above was solved by it; both still stand, and the numbering in them has been corrected so
they go on describing the next change rather than the one that already happened.

## 4.7 Not a fifth shape — two Packages bound to a third (Apache and nginx)

Added 2026-08-01, and **deliberately given no column in §4.6**. Both are §4.2's shape with the
initializer removed: an archive, a rendered configuration file, a declared service. The format
was not stretched by them, and giving them a column would report that it had been.

What they *are* is the first test of something §4's four tools never exercised: **a rendered
configuration file that binds one Package to another.** That is `14` CR-35, answered by the
owner on 2026-08-01 — *PHP is bound to a web server by a configuration file, the way XAMPP does
it* — and four things follow that are decisions rather than formalities.

1. **The binding belongs to the web server's declaration.** The server owns the file; the
   runtime is what it points at. Two Packages are involved and exactly one declares the
   template, which is what keeps the binding from becoming a dependency this format cannot
   express.
2. **The two servers differ only in data.** One writes `SetHandler proxy:fcgi://…` in its own
   syntax; the other writes `fastcgi_pass …` in its own. That difference lives entirely in two
   files under `Content/Templates` and in the `values` maps beside them. No workflow learns that
   a web server exists, which is CR-35 consequence 1 and precisely what the conformance scan
   would otherwise have something to find.
3. **The module route is not available, and that is a fact about the catalog rather than a
   preference.** The configuration a web server would need to load a runtime *in process* names
   a library that exists only in a thread-safe build, and §4.1's declaration ships the
   non-thread-safe archives and nothing else — so such a line would name a file that is never on
   the machine. Both servers therefore bind over the same gateway protocol, which is also the
   only mechanism one of them has. One shape, two files, no special case.
4. **Neither declares the process it hands work to, and neither can — so the runtime declares
   it itself.** §3.5 rule 1 confines `defineService` to an executable inside the Package's
   **own** installed root, so a web server cannot declare a service for a runtime it does not
   contain. Raised as `14` CR-40 rather than worked around, and **answered by the owner on
   2026-08-02: the runtime's declaration defines its own gateway service** (§4.1). No rule
   moved — the service sits in the runtime's root and is declared by the runtime — and the
   rejected alternative is worth keeping visible, because a service declared by a web server
   *inside the runtime's folder* would survive the runtime's removal and be retried by Windows
   at every boot, which is CR-3(a)'s defect exactly.

   **What follows for these two declarations.** `{runtimeAddress}`'s suggestion and the
   runtime's suggested `port` must name the same port, or a machine that accepted every default
   has a server pointing where nothing listens. That is shipped content on both sides, so it is
   asserted over the catalog rather than left to a user to discover — and it is only a
   *suggestion* matching a suggestion because CR-39 is still open. **And two services now have
   to be started, not one**: a server running while the runtime's service is not is reported on
   the pages about services and under the projects, because 502 is the tool's answer and a developer
   shown only that has been told nothing (CR-40 consequence 1).

**A fifth thing, and the two halves of it came out differently.** One of the two **refuses to
install**: no vendor publishes a Windows binary of it at all, so the location declared is a
third party's, and whether that third party is an acceptable trust root is a question for the
owner in CR-31's and CR-33's class — the integrity entry stays a placeholder and says why. The
other **installs and verifies**, and only because its own vendor publishes the identical archive
somewhere a digest can be read from a *different origin than the download*, which is what §12.6
and C45 require and what a locally computed hash can never be. Neither outcome is a property of
this format; both are properties of who publishes what, which §3.2 already names as the separate
question.

---

# 5. What This Document Does Not Do

- It does not define the JSON schema mechanically — that is slice 2.1's model and
  validator, which this specification governs.
- It does not define the shipped catalog's contents beyond the declarations above —
  that is slice 2.2. The catalog also ships `node`, which is §4.1's shape and proves
  nothing new about the format.
- It does not define the Official Repository or the integrity index that `reference`
  points into. That is **CR-6**, still open, and the format is deliberately written
  so the answer plugs in without changing any declaration.
