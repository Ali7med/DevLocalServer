# End-to-end run

Installs the newest MariaDB, PHP and nginx from the shipped catalogue, runs them, and removes
them. The unit tests replace downloading, service registration and starting programs with
stand-ins, so they can all pass while the product cannot do any of those. This program uses the
real ones.

## Run it

From the repository root:

```
dotnet run --project tests/DevServer.EndToEnd -- --cache D:\devserver-cache
```

| Option | Meaning |
|---|---|
| `--cache <dir>` | Keep downloads here and reuse them. The application still verifies each one. Never deleted. |
| `--root <dir>` | Where to install. It must not exist yet, or be left over from an earlier run, in which case it is replaced. Default: a new folder under `%TEMP%`. |
| `--sites` | The run for project addresses instead: PHP twice, nginx and Apache. See below. |
| `--new <db>` | The run for new projects instead: Laravel and WordPress from nothing, on `mysql`, `mariadb` or `postgresql`. Needs the internet, and takes 5 to 10 minutes. |
| `--databases` | The run for backups instead: a database on each of the three servers is saved, damaged, restored and scheduled. About 3 minutes. |
| `--import <dir>` | The run for importing instead, from an unpacked portable XAMPP. It is copied first. The preparation takes a few minutes. |
| `--blueprint` | The run for `devserver.json` instead: a Laravel project is described, everything is removed, and a copy as a repository would hold it is set up from the file. Needs the internet, about 5 minutes. |
| `--data` | The run for the other data servers instead: a page keeps things in Garnet and MongoDB, which are stopped, killed and started again. MongoDB is a download of about 1 GB. |
| `--storage` | The run for search and files instead: a page searches in Meilisearch and keeps a file in RustFS, which are stopped, killed and started again. Then WordPress is made with `wp` alone. The downloads are about 600 MB. |
| `--dumps` | The run for the Dumps page instead: pages call `dump()` and `dd()` with and without the library, one is too large, and strangers talk to the port. Needs the internet. About a minute. |
| `--share` | The run for sharing instead: a site is opened to others through nginx and Apache, closed, and lost. A second process starts the project meanwhile, and unknown names and the database pages are tried from outside. A small program stands in for Cloudflare, so nothing goes on the internet. Under a minute. |
| `--mcp` | The run for AI tools instead: the program they start is started and asked for everything it offers. Under a minute. |
| `--php <line>` | Use this PHP, such as `7.4`, where the run does not name one itself. With the usual run and with `--dumps`. |
| `--update` | The run for updates instead: PHP, nginx and MariaDB are updated under a running site, once with a PHP that cannot start. Needs the internet. About a minute. |
| `--rust <db>` | A new Laravel for Rust project instead, with its database in `mysql`, `mariadb`, `postgresql`, or in a file with `none`. About ten minutes each: everything is compiled. |
| `--apps` | The run for what is not PHP instead: Node.js in two versions, and each project on its own. Under a minute once cached. |
| `--fixes` | The run for the button beside a failure instead: a taken port, a missing file, a stopped PHP and nothing installed at all. About a minute. |
| `--making` | The run for projects that are still being made instead: they are looked at, started too early and stopped, while a PHP script stands in for a compiler. About half a minute. |
| `--keep` | Keep the root folder: logs, database files, settings. The packages are still removed. |

It takes 15 to 25 seconds once the archives are in the cache. The first run also downloads about
135 MB. It is not part of `dotnet test`, does not ask for administrator rights, and does not
change PATH. Ctrl+C stops it and cleans up.

Exit codes: `0` every check passed or was skipped, `1` a check failed, `2` bad arguments,
`130` interrupted.

## What it proves

- The three packages download or come from the cache, install, and register as services.
- They start, and a PHP page served by nginx writes a row to MariaDB.
- PHP runs as the current user, not `SYSTEM`.
- PHP opens a trusted HTTPS site, and refuses a self-signed certificate. The first is `SKIP`
  when this machine cannot reach the site either.
- They stop, start again, and the row is still there.
- PHP with two files deleted is repaired, and the page works again.
- Removing each package leaves no install folder, no registration and no process.

With `--sites` it proves this instead, in about 25 seconds once cached:

- Three projects answer at their own `.localhost` addresses at once, two of them on different PHP
  versions behind one nginx, one behind Apache.
- A folder with Laravel's files is recognised and given its environment without being told.
- A `public` folder, an Arabic name, page addresses through `.htaccess`, and large uploads work.
- Files such as `.env` and `.git/config` are not given out.
- Changing one project's PHP version changes only that project.
- With HTTPS on, the sites answer to a client that trusts the run's own authority, and to no other.
  Windows' trusted certificates are not touched. Ports 80 and 443 are used when they are free.
- Typing `php` and `composer` in a project runs that project's PHP version.
- A page answers while three slow ones run, and PHP restarts five times under load.

Everything is composed as the application composes it, except the approval prompt, which always
answers yes, and the two PATH registries, which do nothing.

## What it does not cover

- The application's screens. Nothing here opens a window or clicks a button.
- The installer, and a clean machine. This one has the .NET SDK, and may have the Visual C++
  runtime that PHP and MariaDB need.
- Updating a package, and the other packages.
- PATH changes.

If the program is killed outright, Windows ends everything it started, but the folder stays.
Delete it, or give the same `--root` again.
