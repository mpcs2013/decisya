# Development database: recreate it empty

- Owner: devops · Written: 2026-12-12 (#402); first run and corrections 2026-12-12 (#410). The commands without a mark ran on 2026-12-12 on the route described below. A command or Visual Studio 2026 path marked **(unverified)** did not run; the next real use clears its mark.
- When to use: the Migrator refuses `KeyMembershipsByPersonId` (`tenancy.memberships is not empty`) or `KeyAuditActorByPersonId` (`audit.audit_records is not empty`) on your development database, **and every row in it is synthetic**. Both refusal messages point to this file, section "Recreate the development database empty".
- Design: ADR-0028 (decision 13), `docs/architecture/402-person-id-member-key.md` ("Development database"), threat model `docs/security/threat-models/402-person-id-member-key.md` (F402-01, T402-14, R-DEVDB).
- Column 1 is Visual Studio 2026. Column 2 is the CLI (*View → Terminal* in VS 2026, or the PowerShell terminal in VS Code). Commands are the same in PowerShell and a POSIX shell unless a row says otherwise.

## Scope and stop conditions

- **Scope: the development database only**, the AppHost's `decisya` database in the container `decisya-postgres`. **Recreating a stack database is out of scope for this runbook and stops for its own issue.** The dev form below is wrong for a stack: it drops the hardening the stack's first init applies (see "Stack form, for that future issue only").
- **If any row belongs to a real person, stop.** Do not recreate anything. A migration plan needs its own ADR first (ADR-0028 decision 13). The guard exists for exactly that case.
- The Docker engine is shared with other projects. Act only on the container named `decisya-postgres`, found in step 1. Never touch another container, image or volume.
- **No password value on any host command line, in a file or in history.** Aspire initialises this volume with password authentication for local connections, so a plain `docker exec decisya-postgres psql -U postgres ...` stops at `fe_sendauth: no password supplied`. Every `psql` and `pg_dump` call therefore runs as `docker exec decisya-postgres sh -c 'PGPASSWORD="$POSTGRES_PASSWORD" psql -U postgres ...'`. `$POSTGRES_PASSWORD` is the container's own variable, set by Aspire and expanded by the shell inside the container; the value never appears on the host. Never type a password value yourself.
- **PowerShell quoting:** the whole `sh -c` argument is single-quoted, so SQL string literals inside it double their single quotes (`''tenancy''`, as in Verify 1). Double quotes around the SQL stay as written.

> **WARNING: never run any of these. They destroy more than the `decisya` database.**
>
> - `docker volume rm` on the Postgres data volume (`decisya-postgres-data` by default).
> - `docker compose down -v` or `docker compose down --volumes`.
> - Removing the volume, or the container together with its volumes, in the VS 2026 *Containers* window (the *Volumes* tab, or *Remove* with the volumes box ticked).
>
> The data volume also holds **Keycloak's database, `keycloak`** (`src/Decisya.AppHost/AppHost.cs:149-150`). Removing it deletes the realm's users and sessions with it. The only protection is this text and the single-database `DROP DATABASE` in step 5.

## Prerequisites

| Visual Studio 2026 | CLI |
| --- | --- |
| Docker Desktop running. The *Containers* window: *View → Other Windows → Containers* **(unverified)** | `docker --version` **(unverified)** |
| Nothing else uses the `decisya` database (the AppHost may run; step 2 explains the route) | — (same) |
| A folder **outside the repository** for the optional dump (any folder that is not under the repository root) | — (same) |

## Names (read from the repository)

| What | Value | Source |
| --- | --- | --- |
| Postgres resource and container | resource `postgres`, container name `decisya-postgres`, `ContainerLifetime.Persistent` | `src/Decisya.AppHost/AppHost.cs:113`, `:123` |
| Database | `decisya` (`postgres.AddDatabase("decisya")`) | `src/Decisya.AppHost/AppHost.cs:132` |
| Data volume | `decisya-postgres-data` by default (`Postgres:DataVolumeName` overrides it) | `src/Decisya.AppHost/AppHost.cs:74-75`, `:117` |
| Superuser | `postgres` (the image's default; the password is Aspire-generated, lives in the container's `POSTGRES_PASSWORD` and is never typed here) | `src/Decisya.AppHost/AppHost.cs:113` |
| Migrator project | `decisya-migrator` (waits for the database, applies every migration) | `src/Decisya.AppHost/AppHost.cs:134-140` |

When the AppHost runs with `AppHost:UseEphemeralContainers=true` (the AppHost tests), the container has no fixed name and uses a generated volume. This runbook does not apply to it.

## Recreate the development database empty

| # | Step | Visual Studio 2026 | CLI |
| --- | --- | --- | --- |
| 1 | Find the AppHost's Postgres container by its name. Check that the image is a Postgres image and that it is the one you expect. Do not continue with any other container. | *Containers* window, *Containers* tab: find `decisya-postgres` **(unverified)** | `docker ps -a --filter "name=decisya-postgres" --format "{{.Names}} {{.Image}} {{.Status}}"`. Expect exactly one line. `-a` finds a stopped container too. The container is persistent: it may show `Up` or `Exited` |
| 2 | Get a running `decisya-postgres` and confirm the container has its password variable. **If it shows `Up`, go to the check below.** If it shows `Exited`, **optional first try: start the container alone.** A stopped persistent container may not start when the Docker network of the earlier AppHost session is gone: `docker start` then fails with `failed to set up container networking: network … not found`. **That error means: use the AppHost route.** Start the AppHost (it recreates the network and reattaches the persistent container). The Migrator then refuses with the #402 guard message and the Api does not start; that is expected and nothing has changed. Leave the AppHost running; step 5 drops the database while it runs, and step 6 restarts it. **Then check the variable** (prints only `set` or `missing`). **If it prints `missing`, stop.** | First try: *Containers* window, select `decisya-postgres`, *Start* **(unverified)**. AppHost route: set `Decisya.AppHost` as the startup project, *Debug → Start Debugging* (F5) **(unverified)**. Check: *Containers* window → `decisya-postgres` → *Terminal* tab, run the CLI check **(unverified)** | First try: `docker start decisya-postgres`, then check `$LASTEXITCODE`; only if it is 0, wait (bounded) for the server: `docker start decisya-postgres; if ($LASTEXITCODE -eq 0) { for ($i = 0; $i -lt 30; $i++) { docker exec decisya-postgres pg_isready -U postgres; if ($LASTEXITCODE -eq 0) { break }; Start-Sleep -Seconds 2 } }` (the `docker start` ran on 2026-12-12 and failed with the network error; the wait loop did not run, **unverified**). AppHost route: `dotnet run --project src/Decisya.AppHost`. Check: `docker exec decisya-postgres sh -c 'test -n "$POSTGRES_PASSWORD" && echo set \|\| echo missing'` (the `\|\|` is the table's escape for the two plain pipe characters `||`) |
| 3 | **Optional: export evidence first**, only if some of the synthetic data is evidence somewhere. `pg_dump` runs inside the container as `postgres` with the container's own password variable and writes to `/tmp` there. | *Containers* window → `decisya-postgres` → *Terminal* tab, then run the command in the CLI column **(unverified)** | `docker exec decisya-postgres sh -c 'PGPASSWORD="$POSTGRES_PASSWORD" pg_dump -U postgres -Fc -f /tmp/decisya-dev.dump decisya'` **(unverified, did not run)** |
| 4 | **Only if you ran step 3:** copy the dump out to a folder outside the repository, then **delete it inside the container**. The container is persistent and would otherwise keep a copy. The dump holds the table contents, so keep it out of the repository, out of the scratchpad and out of any synced folder you do not trust. | *Containers* window → `decisya-postgres` → *Files* tab → `/tmp/decisya-dev.dump` → copy to host **(unverified, the menu wording is not checked)**; then in the *Terminal* tab run the delete command from the CLI column | `docker cp decisya-postgres:/tmp/decisya-dev.dump <folder outside the repository>` **(unverified)**, then `docker exec decisya-postgres rm -f /tmp/decisya-dev.dump` **(unverified)** |
| 5 | Drop and recreate **only** the `decisya` database, **with the AppHost still running** from step 2 (its Migrator has refused and ended, and the Api never started, so no connection is open). The connection is to the `postgres` maintenance database as `postgres`, with the container's own password variable. `WITH (FORCE)` ends any connection that is still open. This is the dev form: the new database is owned by the superuser, the same as the AppHost's own `AddDatabase` makes it (C-06 allows this for development). Roles are cluster-wide and survive; the Migrator re-applies their passwords and grants. | *Containers* window → `decisya-postgres` → *Terminal* tab. Run the two commands of the CLI column in that terminal, without the `docker exec decisya-postgres` prefix **(unverified)** | `docker exec decisya-postgres sh -c 'PGPASSWORD="$POSTGRES_PASSWORD" psql -U postgres -c "DROP DATABASE decisya WITH (FORCE);"'` then `docker exec decisya-postgres sh -c 'PGPASSWORD="$POSTGRES_PASSWORD" psql -U postgres -c "CREATE DATABASE decisya;"'`. Each prints `DROP DATABASE` and `CREATE DATABASE`. If `DROP` fails, stop and read the error; never switch to a volume command |
| 6 | Stop the AppHost and start it again. The Migrator applies every migration to the empty database and re-applies the module roles' grants, then finishes. Expect a first-request link and membership for each development user at their next sign-in. | *Debug → Stop Debugging* (Shift+F5), then set `Decisya.AppHost` as the startup project and *Debug → Start Debugging* (F5) **(unverified)** | Ctrl+C in the AppHost terminal, then `dotnet run --project src/Decisya.AppHost` |

The dump file name `decisya-dev.dump` in steps 3 and 4 is an example. Use the same name in both steps.

## Verify

Run these after step 6, once the Migrator has finished (the Dashboard shows `decisya-migrator` as finished) and **before anyone signs in**, so the tables are still empty. None of them prints a row value: they print column names and counts only.

| # | Check | Visual Studio 2026 | CLI |
| --- | --- | --- | --- |
| 1 | The two new columns exist and the two old ones are gone. Expect these rows and nothing else: `audit audit_records actor_person_id` and `tenancy memberships person_id`. | *Containers* window → `decisya-postgres` → *Terminal* tab, then the CLI command **(unverified)** | `docker exec decisya-postgres sh -c 'PGPASSWORD="$POSTGRES_PASSWORD" psql -U postgres -d decisya -c "SELECT table_schema, table_name, column_name FROM information_schema.columns WHERE (table_schema = ''tenancy'' AND table_name = ''memberships'' AND column_name IN (''person_id'', ''user_id'')) OR (table_schema = ''audit'' AND table_name = ''audit_records'' AND column_name IN (''actor_person_id'', ''actor_user_id'')) ORDER BY 1, 2, 3;"'` |
| 2 | The two tables are empty. Expect `0` for both. After the first sign-in the counts rise; that is normal. | same terminal | `docker exec decisya-postgres sh -c 'PGPASSWORD="$POSTGRES_PASSWORD" psql -U postgres -d decisya -c "SELECT (SELECT count(*) FROM tenancy.memberships) AS memberships, (SELECT count(*) FROM audit.audit_records) AS audit_records;"'` |
| 3 | The new unique index exists. Expect one row: `ux_memberships_tenant_person`. | same terminal | `docker exec decisya-postgres sh -c 'PGPASSWORD="$POSTGRES_PASSWORD" psql -U postgres -d decisya -c "SELECT indexname FROM pg_indexes WHERE schemaname = ''tenancy'' AND tablename = ''memberships'' AND indexname = ''ux_memberships_tenant_person'';"'` **(unverified, did not run)** |
| 4 | Keycloak's database is still there (the volume was not touched). Expect `decisya` and `keycloak` among the names. | same terminal | `docker exec decisya-postgres sh -c 'PGPASSWORD="$POSTGRES_PASSWORD" psql -U postgres -c "SELECT datname FROM pg_database WHERE NOT datistemplate ORDER BY 1;"'`. If `keycloak` is missing, stop and report it |
| 5 | The dump is gone from the container (only if step 3 ran). Expect no output and exit code 1 from `ls`. | same terminal | `docker exec decisya-postgres ls /tmp/decisya-dev.dump` **(unverified, did not run)** |

## Rollback

- Before step 5: nothing has changed (the refusing Migrator and the Api that did not start change nothing). The Migrator refuses on every start until step 5 is done, which is the guard working.
- After step 5 the old `decisya` database is gone and cannot be undone. The only way back is the step 3 dump, restored by `docker cp` into the container and `docker exec decisya-postgres sh -c 'PGPASSWORD="$POSTGRES_PASSWORD" pg_restore -U postgres -d decisya /tmp/<file>'` **(unverified, did not run)** into an empty `decisya` database, and then the refusal returns on the next Migrator run. Delete the copy in the container afterwards. Restoring is not a way to keep real data: this runbook is allowed only while every user is synthetic (ADR-0028 decision 13).
- If the `keycloak` database was lost (a volume command was run by mistake): stop, report it to Marco, and do not re-run anything. The realm is recreated from its import by the AppHost, and the users are not recoverable.

## Stack form, for that future issue only

No Decisya stack is deployed today (issue #402, D-008). **Do not run this block.** It is recorded so the issue that recreates a stack database starts from the right form: the stack's first init (`deploy/postgres/init/20-decisya-db.sh:54-58`) creates the database owned by `decisya_migrator` and removes the default access of `PUBLIC`. A database recreated with the dev form above would lose that.

```sql
CREATE DATABASE decisya OWNER decisya_migrator;
REVOKE ALL ON DATABASE decisya FROM PUBLIC;
-- then, connected to decisya:
REVOKE ALL ON SCHEMA public FROM PUBLIC;
```

If a deployed stack database exists at the next deploy that carries #402, it must be recreated empty with that stack form **before** the Migrator runs there. Otherwise the guard refuses and that stack's Api does not start (safe, but an outage). That recreation is its own issue: it needs the stack's owner connection, its own backup decision and Marco's approval. Do not use this runbook for it.
