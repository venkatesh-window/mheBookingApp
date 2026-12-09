# Render (Backend + PostgreSQL) & Vercel (3 Angular Portals) Hosting Guide

## Hosting Topology

| Component | Host | Path / Root | Runtime |
|---|---|---|---|
| **PostgreSQL 17/18** | Render Managed PostgreSQL | `render.yaml` (`mhe-postgres`) | Render PostgreSQL |
| **.NET 10 Backend + SignalR Hubs** | Render Docker Web Service | Context `./backend`, Dockerfile `./infrastructure/Dockerfile.backend` | .NET 10 Web API (`0.0.0.0:$PORT`) |
| **User Portal** | Vercel Project #1 | Root Directory: `user-portal` | Angular 19 static (`dist/user-portal/browser`) |
| **Driver Portal** | Vercel Project #2 | Root Directory: `driver-portal` | Angular 19 static (`dist/driver-portal/browser`) |
| **Admin Portal** | Vercel Project #3 | Root Directory: `admin-portal` | Angular 19 static (`dist/admin-portal/browser`) |

---

## Step 1 — Push Repository to GitHub
The local repository includes a clean `.gitignore` excluding `node_modules/`, `bin/`, `obj/`, `dist/`, and local secrets:
```powershell
git add .
git commit -m "Prepare Render backend + Vercel 3-portal deployment"
git push -u origin main
```

---

## Step 2 — Deploy Backend + PostgreSQL on Render
1. In the **Render Dashboard**, choose **New -> Blueprint** and connect `venkatesh-window/mheBookingApp` (Render detects [`render.yaml`](file:///c:/Users/gsven/mheBookingApp/render.yaml) automatically).
2. Confirm both services:
   - `mhe-postgres` (PostgreSQL database `mhe_booking`)
   - `mhe-api` (Docker Web Service)
3. When prompted for `Cors__AllowedOriginsCsv`, set a temporary URL (you will replace it after deploying the 3 Vercel portals cleanly in Step 3), then click **Apply**.
4. Note your live Render backend URL, e.g.:
   `https://mhe-api.onrender.com`
5. Verify Render startup health:
   - Open `https://mhe-api.onrender.com/health/ready` -> should return `200 Healthy` (EF Core migrations run automatically on startup via `Database__AutoMigrateOnStartup=true`, and `PostgresConnectionHelper` parses Render `postgresql://` URIs natively).

> [!NOTE]
> On Render's Free Web Service plan, the container spins down after ~15 minutes of inactivity (~30–50s cold wake latency) and free PostgreSQL instances expire after 30 days. For continuous industrial floor dispatch + 13s background sweep reliability, use a **Render Starter ($7/mo+)** web service so `DynamicDispatchWorker` never sleeps mid-shift.

---

## Step 3 — Deploy User, Driver & Admin Portals on Vercel (3 Projects)
Import the **same GitHub repository** (`venkatesh-window/mheBookingApp`) into **three separate Vercel projects**:

1. **Project 1: `mhe-user-portal`**
   - **Root Directory**: `user-portal`
   - **Framework Preset**: Angular (or Other; [`user-portal/vercel.json`](file:///c:/Users/gsven/mheBookingApp/user-portal/vercel.json) configures `buildCommand: "npm run build"`, `outputDirectory: "dist/user-portal/browser"`, and SPA rewrites)
   - **Environment Variable**:
     `MHE_API_URL` = `https://mhe-api.onrender.com` *(no trailing slash)*
2. **Project 2: `mhe-driver-portal`**
   - **Root Directory**: `driver-portal`
   - **Environment Variable**:
     `MHE_API_URL` = `https://mhe-api.onrender.com`
3. **Project 3: `mhe-admin-portal`**
   - **Root Directory**: `admin-portal`
   - **Environment Variable**:
     `MHE_API_URL` = `https://mhe-api.onrender.com`

How `MHE_API_URL` works: Before `ng build`, each app's `prebuild` script (`scripts/write-runtime-config.mjs`) generates `public/runtime-config.js` so both REST (`/api/v1`) **and native SignalR WebSockets (`wss://.../hubs/...`)** connect directly to Render instead of hitting Vercel serverless proxy limits.

---

## Step 4 — Lock Down CORS on Render
Once Vercel finishes building the 3 portals, collect their exact `https://` URLs:
- `https://mhe-user-portal.vercel.app`
- `https://mhe-driver-portal.vercel.app`
- `https://mhe-admin-portal.vercel.app`

In Render Dashboard -> `mhe-api` -> **Environment**, update:
```text
Cors__AllowedOriginsCsv = https://mhe-user-portal.vercel.app,https://mhe-driver-portal.vercel.app,https://mhe-admin-portal.vercel.app
```
Render restarts `mhe-api` automatically (note wildcard `*` is rejected at startup in `Production` by `ProductionSafetyValidatorHostedService`).

---

## Step 5 — Open Portals Directly (No Login / Open Access Mode)
Authentication and context-token walls are **disabled by default** (`ContextAuth__RequireAuthentication = "false"` in `render.yaml` and `appsettings.Production.json`, and `authRequired: false` in each Angular portal):
1. Open **Admin Portal** (`https://mhe-booking-app.vercel.app`) directly — no login or bootstrap key screen is shown.
2. Go to **Fleet & Roads -> Factories** to create your first factory (or upload CSVs via API/Fleet tools), then open:
   - **User Portal** (`https://mhe-user-portal.vercel.app`) directly — automatically binds to the active factory.
   - **Driver Portal** (`https://mhe-driver-portal.vercel.app`) directly — automatically binds to the active driver (with a top-bar driver switcher if multiple drivers exist).

### Re-Enabling Authentication Later
When ready to enforce provisioned device context tokens & Admin RBAC again:
1. On **Render -> `mhe-api` -> Environment**, set `ContextAuth__RequireAuthentication` = `true`.
2. On **Vercel** (each of the 3 projects -> **Environment Variables**), set `MHE_AUTH_REQUIRED` = `true` and redeploy.
3. Use `ContextAuth__AdminBootstrapKey` on `/access` in the Admin Portal to mint signed `?contextToken=...` URLs for User and Driver portals.
