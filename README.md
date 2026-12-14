# CampusCare – Campus Grievance, Maintenance \& IT Service Management

ASP.NET Core 8 Web API + MySQL (Pomelo EF Core). Modular monolith in four layers:

|Project|Responsibility|
|-|-|
|`CampusCare.Domain`|Entities, enums, ticket state machine (`TicketWorkflow`)|
|`CampusCare.Application`|Use cases: tickets, auto-assignment, SLA, escalation, notifications, analytics, network quality, work orders, duplicate detection|
|`CampusCare.Infrastructure`|EF Core `AppDbContext` (MySQL), ASP.NET Core Identity + JWT, background SLA monitor, file storage, email, demo-data seeder|
|`CampusCare.API`|Controllers, JWT auth, rate limiting, Swagger, error-handling middleware|
|`CampusCare.Tests`|xUnit tests for the workflow, SLA calendar maths, similarity and network scoring|

## Run it

**Option A – Docker (MySQL + API)**

```bash
docker compose up --build
# API + Swagger: http://localhost:8080/swagger
```

**Option B – local .NET 8 SDK + your own MySQL**

```bash
# 1. edit src/CampusCare.API/appsettings.json -> ConnectionStrings:Default (and set Jwt:Key to a long random string)
# 2. run
dotnet run --project src/CampusCare.API
# Swagger: http://localhost:5080/swagger
dotnet test
```

On first start the app creates the `campuscare` schema and loads demo data (`Database:SeedDemoData`, set `false` to skip).
To reset: drop the database and start again.

## Demo accounts (password for all: `Campus@123`)

|Role|Email|
|-|-|
|Super Admin|superadmin@campuscare.edu|
|Admin|admin@campuscare.edu|
|Department heads|head.it@ · head.elec@ · head.civil@ · head.hk@ · head.hostel@ · head.sec@ `campuscare.edu`|
|Staff|it.staff1@campuscare.edu, elec.staff1@ … (see `users` endpoint)|
|Students|student01@campuscare.edu … student30@campuscare.edu|

## Mock data that gets loaded

6 departments, 13 categories, \~75 locations (each with a QR token), \~50 users, **180 tickets over the last 60 days** in every
status (with history, comments, assignments, SLA breaches, escalations, feedback, duplicates, work orders, notifications) and
\~800 Wi-Fi measurements with deliberately weak zones (Central Library floor 2, Boys Hostel 1 floors 2–3, Academic Block B floor 3 …).
The generator is seeded, so the data has the same shape on every run.

## Things to try in Swagger

1. `POST /api/auth/login` as `student01@campuscare.edu` → paste the token into **Authorize**.
2. `POST /api/tickets/duplicate-check`, then `POST /api/tickets` ("Wi-Fi not working" in a library location) → auto-classified to *Network \& Wi-Fi*, routed to IT, least-loaded available staff, SLA clock started.
3. Log in as that staff member → `POST /api/tickets/{id}/status` `{ "newStatus": "InProgress" }` → `/resolve`.
4. Student → `/feedback`, or `/reopen`.
5. Admin → `GET /api/analytics/dashboard`, `GET /api/analytics/export/tickets.csv`, `GET /api/network/weak-zones`, `POST /api/sla/run` (runs escalation pass now).
6. Try an illegal jump (Submitted → Closed) → 400; a student opening someone else's ticket → 404/403; two staff calling `/claim` at once → one gets 409.

## Design decisions worth explaining in an interview

* **State machine + role matrix** (`TicketWorkflow`) – no arbitrary status changes; every transition also checks the actor's role.
* **Resource-level authorization in the backend** (`ApplyScope`): students see only their tickets, staff their assigned/department tickets, heads their department, admins all.
* **Optimistic concurrency** – `Ticket.ConcurrencyStamp` is a concurrency token; simultaneous claims/updates → `DbUpdateConcurrencyException` → HTTP 409.
* **Auto-assignment** – category → department → available staff with the lowest priority-weighted workload; falls back to the department head.
* **SLA** – per-priority response/resolution targets (editable by admins), optional business-hours/holiday calendar, pause while *OnHold*.
* **Escalation** – `BackgroundService` runs every minute (not in a controller): 75 % reminder → breach flag → escalate to department head → admins; everything is recorded.
* **Email outbox** – notifications are stored first, a background job sends pending emails.
* **Duplicate detection** – Jaccard text similarity + same location/category on open tickets.
* **Network quality (M8)** – score = throughput 50 % + latency 30 % + packet loss 20 %, rolled up per location for heat-maps.
* Ticket numbers `CC-2026-00001`, uploads stored on disk (random names, 5 MB limit), audit log, rate-limited auth, health check at `/health`.

## Migrations (optional)

The app uses `EnsureCreated` until a migration exists. To switch to migrations:

```bash
dotnet tool install --global dotnet-ef
dotnet ef migrations add Initial -p src/CampusCare.Infrastructure -s src/CampusCare.API
```

## Not built yet (good next steps)

React/Angular front-end, Redis caching, Hangfire (for multi-instance deployments), PDF export, GitHub Actions CI.

