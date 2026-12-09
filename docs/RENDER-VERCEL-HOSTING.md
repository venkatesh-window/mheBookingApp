# Render (Backend + PostgreSQL) & Vercel (2 Angular Portals) Hosting Guide

## Hosting Topology

| Component | Host | Path / Root | Runtime |
|---|---|---|---|
| **PostgreSQL 17/18** | Render Managed PostgreSQL | `render.yaml` (`mhe-postgres`) | Render PostgreSQL |
| **.NET 10 Backend + SignalR Hubs** | Render Docker Web Service | Context `./backend`, Dockerfile `./infrastructure/Dockerfile.backend` | .NET 10 Web API (`0.0.0.0:$PORT`) |
| **User Portal** | Vercel Project #1 | Root Directory: `user-portal` | Angular 19 static (`dist/user-portal/browser`) |
| **Driver Portal** | Vercel Project #2 | Root Directory: `driver-portal` | Angular 19 static (`dist/driver-portal/browser`) |

---

## Step 1 — Push Repository to GitHub
```powershell
git add .
git commit -m "Use 2 portals (user-portal and driver-portal) in open-access mode"
git push -u origin main
```

---

## Step 2 — Backend + PostgreSQL on Render
1. In **Render Dashboard**, `mhe-postgres` and `mhe-api` deploy from [`render.yaml`](file:///c:/Users/gsven/mheBookingApp/render.yaml).
2. Verify health: `https://mhe-api.onrender.com/health/ready` returns `200 Healthy`.
3. `Cors__AllowedOriginsCsv` includes:
   ```text
   https://mhe-user-portal.vercel.app,https://mhe-driver-portal.vercel.app
   ```

---

## Step 3 — Deploy User & Driver Portals on Vercel (2 Projects)
Import `venkatesh-window/mheBookingApp` into **two separate Vercel projects**:

1. **Project 1: `mhe-user-portal`**
   - **Root Directory**: `user-portal`
   - **Environment Variable**: `MHE_API_URL` = `https://mhe-api.onrender.com`
2. **Project 2: `mhe-driver-portal`**
   - **Root Directory**: `driver-portal`
   - **Environment Variable**: `MHE_API_URL` = `https://mhe-api.onrender.com`

---

## Step 4 — Import Factory & MHE Ownership Data (Open Access Mode)
Authentication and token prompts are disabled by default (`ContextAuth__RequireAuthentication = "false"` and `authRequired: false`).

When you are ready to load your factory, locations, road network, MHE fleet, and driver records into PostgreSQL:
- Call `/api/v1/admin/import/{datasetType}` (`factories`, `locations`, `road-nodes`, `road-edges`, `mhe-types`, `mhe-assets`, `drivers`, `driver-factory-assignments`, `driver-qualifications`) using CSV or JSON, or `POST /api/v1/admin/factories`.
- Once loaded, both `https://mhe-user-portal.vercel.app` and `https://mhe-driver-portal.vercel.app` automatically connect and load the factory data.

### Re-Enabling Authentication Later
1. On **Render -> `mhe-api` -> Environment**, set `ContextAuth__RequireAuthentication` = `true`.
2. On **Vercel** (`user-portal` & `driver-portal` -> **Environment Variables**), set `MHE_AUTH_REQUIRED` = `true` and redeploy.
