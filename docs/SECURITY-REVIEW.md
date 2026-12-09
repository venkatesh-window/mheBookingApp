# Security Review — Caterpillar Industrial MHE Booking & Tracking System

## 1. Security Architecture Summary

Because the platform operates on factory kiosks and mobile MHE tablets without conventional username/password login screens, security rests on **cryptographically signed provisioned factory contexts**, **backend zero-trust enforcement**, **role-based access control (RBAC)** for operations personnel, **salted HMAC-SHA256 OTP protection**, and **strict channel segregation**.

---

## 2. Authentication, Context Provisioning & Zero-Trust Boundaries

| Control | Implementation | Location | Verification |
| :--- | :--- | :--- | :--- |
| **Signed Context Tokens** | HMAC-SHA256 signed Base64Url tokens (`HmacContextTokenService`) encoding `FactoryId`, `ContextType`, `ProvisionedContextId`, `DriverId`, `DeviceOrStationCode`, `AdminRole`, `ExpiresAtUtc` | [ContextTokenService.cs](file:///c:/Users/gsven/mheBookingApp/backend/src/MHE.Infrastructure/Security/ContextTokenService.cs) | `ContextTokenServiceTests` + all integration tests |
| **Revocation & Expiry Lookup** | SHA-256 token hash stored in `provisioned_contexts` (`token_hash`); DB checked on every HTTP request and SignalR connect (`is_revoked = false`, `expires_at > now`) | [ApiMiddleware.cs](file:///c:/Users/gsven/mheBookingApp/backend/src/MHE.API/Middleware/ApiMiddleware.cs) | `ImportPipeline_And_FactoryIsolation_And_ContextRevocation_EnforcedEndToEnd` |
| **Bootstrap Super-Admin Key** | Constant-time `CryptographicOperations.FixedTimeEquals` check on `X-Admin-Bootstrap-Key`, allowed strictly on `/api/v1/admin/*` routes | [ApiMiddleware.cs](file:///c:/Users/gsven/mheBookingApp/backend/src/MHE.API/Middleware/ApiMiddleware.cs) | Integration test `CreateAdminClient()` + RBAC checks |
| **Cross-Factory Protection** | Any client-supplied `X-Factory-Id` header or `?factoryId=` query differing from token `FactoryId` is rejected with `403 CROSS_FACTORY_ACCESS_DENIED` and written to `audit_logs` | [ApiMiddleware.cs](file:///c:/Users/gsven/mheBookingApp/backend/src/MHE.API/Middleware/ApiMiddleware.cs) | `Phase2` + `Phase6` integration tests |
| **DB & ORM Factory Isolation** | EF Core global query filters (`HasQueryFilter`) plus PostgreSQL composite foreign keys `(factory_id, parent_id)` across factory-owned entities | [MheDbContext.cs](file:///c:/Users/gsven/mheBookingApp/backend/src/MHE.Infrastructure/Persistence/MheDbContext.cs) | `DatabaseConstraints_CrossFactoryBookingLocationLink_FailsAtPostgreSqlLevel` |

---

## 3. Admin Role-Based Access Control (RBAC)

Enforced on the backend by [`AdminAccessGuard`](file:///c:/Users/gsven/mheBookingApp/backend/src/MHE.Application/Modules/Admin/AdminAccessGuard.cs) (`403 INSUFFICIENT_ADMIN_ROLE` with `ADMIN_ROLE_DENIED` written to `audit_logs`):

| Admin Role | Allowed Operations | Explicitly Blocked |
| :--- | :--- | :--- |
| `SUPER_ADMIN` | All factory creation/updates, context provisioning, fleet, road network, dispatch config, alerts, analytics, audit logs | None |
| `FACTORY_ADMIN` | Factory-scoped CRUD, dispatch config, MHE/driver/road edits, alerts, analytics, audit logs, token provisioning | Creating/modifying other factories (`403`) |
| `DISPATCH_OPERATOR` | Live dashboard/map, alert Acknowledge/Assign/Resolve, road status & dispatch config, read analytics/audit | Factory CRUD, MHE/driver master creation (`403`) |
| `FLEET_MANAGER` | MHE types/assets, drivers/qualifications, factory locations, road nodes/edges, read dashboard/analytics | Factory creation, operator alert resolution where restricted, token revocation (`403`) |
| `READ_ONLY_AUDITOR` | Read-only dashboard, live map, alerts, road validation, analytics/CSV export, audit logs, health metrics | **All** state-mutating POST/PUT/PATCH/DELETE admin actions (`403`) |
| Non-Admin (`USER_PORTAL` / `DRIVER_PORTAL`) | Portal-specific endpoints only | Blocked at middleware on all `/api/v1/admin/*` endpoints (`403 ADMIN_CONTEXT_REQUIRED`) |

---

## 4. Pickup OTP Cryptography & Anti-Leakage Review

Implemented in [`OtpCryptoService`](file:///c:/Users/gsven/mheBookingApp/backend/src/MHE.Application/Modules/Verification/OtpCryptoService.cs), [`OtpDisplayVault`](file:///c:/Users/gsven/mheBookingApp/backend/src/MHE.Infrastructure/Security/OtpDisplayVault.cs), and [`PickupAndDeliveryService`](file:///c:/Users/gsven/mheBookingApp/backend/src/MHE.Application/Modules/Verification/PickupAndDeliveryService.cs):

- **CSPRNG Generation**: Uses `System.Security.Cryptography.RandomNumberGenerator.GetInt32(0, 1_000_000)` formatted as 6 zero-padded digits (`D6`).
- **One-Way Storage**: Each OTP generates a fresh 16-byte random salt (`otp_salt`) and keyed `HMAC-SHA256` hash (`otp_hash`) bound to `{bookingId:N}:{salt}:{otpCode}` with `Otp:Pepper`. Comparison uses `CryptographicOperations.FixedTimeEquals`.
- **Zero Plaintext Persistence & Zero Driver Leakage**:
  - `delivery_otps` stores only salt + HMAC hash (`otp_hash`), never plaintext.
  - `notifications.payload_json` stores `otpCode = "[REDACTED]"`.
  - `DriverHub` (`driver:{driverId}`) and `DriverController` responses never carry plaintext OTP.
  - Verified in PostgreSQL integration tests by scanning `delivery_otps`, `notifications`, and `audit_logs` tables for the generated plaintext code (`0` occurrences).
- **Protected Transient User Retrieval**: [`OtpDisplayVault`](file:///c:/Users/gsven/mheBookingApp/backend/src/MHE.Infrastructure/Security/OtpDisplayVault.cs) encrypts the short-lived plaintext OTP in memory using ephemeral **AES-256-GCM** (`AesGcm`), readable exclusively by the booking creator `ProvisionedContextId` (or `FactoryAdmin`) until expiry, supersession, lockout, or verification.
- **Abuse Controls**:
  - Per-driver/booking rate limit: `"otp-verify"` (`20 requests / 1 min`), `"otp-resend"` (`10 requests / 1 min`).
  - Resend cooldown (`otp_resend_cooldown_seconds`, default `30s`) supersedes previous active OTP immediately.
  - Attempt cap (`otp_max_attempts`, default `5`) triggers `locked_until` lockout (`423`) and raises a `Critical` `OTP_LOCKOUT` alert in `operational_alerts`.
  - Concurrency safety: `SELECT ... FOR UPDATE` on `bookings` + active `delivery_otps` prevents two simultaneous verification calls from both succeeding (`409 Conflict` / `404`).

---

## 5. SignalR Hub & Transport Authorization

Implemented in [`RealtimeHubsAndNotifier.cs`](file:///c:/Users/gsven/mheBookingApp/backend/src/MHE.API/Hubs/RealtimeHubsAndNotifier.cs):
- `/hubs/booking`: Restricted to `USER_PORTAL` (or `FACTORY_ADMIN`); `SubscribeBooking(bookingId)` verifies `booking.FactoryId == context.FactoryId` before joining `booking:{bookingId}`.
- `/hubs/driver`: Restricted to `DRIVER_PORTAL` with valid `DriverId`; auto-joins `driver:{context.DriverId}` ignoring any client-supplied driver IDs.
- `/hubs/tracking`: Rejects empty factory context on connect; `SubscribeTracking(bookingId)` enforces `booking.FactoryId == factoryId` and restricts `DRIVER_PORTAL` subscribers to bookings where `booking.AssignedDriverId == context.DriverId`. `FACTORY_ADMIN` connections join `factory-dispatchers:{factoryId}`.

---

## 6. Known Security Findings, Limitations & Remediation Backlog

1. **Transitive NuGet Advisory (`NU1903` — High Severity)**:
   - *Observed during build*: `Microsoft.OpenApi 2.4.1` (pulled transitively by `Swashbuckle.AspNetCore 10.1.5`) has advisory `GHSA-v5pm-xwqc-g5wc`.
   - *Current mitigation*: Swagger/OpenAPI UI is disabled by default outside Development ([`appsettings.json`](file:///c:/Users/gsven/mheBookingApp/backend/src/MHE.API/appsettings.json): `"Swagger": { "Enabled": false }`).
   - *Recommended action*: Keep Swagger disabled in production or behind internal firewall, and upgrade `Swashbuckle.AspNetCore` / pin a patched `Microsoft.OpenApi` version when released.
2. **Unattended Kiosk Browser Exposure**:
   - *Constraint*: Per requirements, User and Driver Portals do not prompt for individual user passwords. If an unattended kiosk browser is physically accessed or compromised, its provisioned factory token permits requests for that station until revoked.
   - *Recommended mitigation*: Isolate factory kiosk/tablet VLANs, use short-lived provisioned tokens, enforce HTTPS + strict CSP at reverse proxy, and revoke compromised devices immediately in Admin Portal (`/settings`).
3. **`OtpDisplayVault` Multi-Instance Locality**:
   - *Observation*: `OtpDisplayVault` encrypts transient plaintext OTPs inside process-local `IMemoryCache`. While OTP verification hashes live in PostgreSQL (and survive restarts / work across pods), HTTP fallback `GET /pickup-otp` across multiple pods without sticky sessions requires sticky routing or migrating `IOtpDisplayVault` to Redis encrypted with shared Data Protection keys.
4. **Driver Portal Offline Queue Confidentiality**:
   - *Observation*: Unsent GPS coordinates buffered in browser IndexedDB contain plant coordinates on the tablet; clear IndexedDB and revoke token on tablet decommissioning.

---

## 7. Phases 10–12 Enterprise Identity, Secret & Production Security Controls

- **OIDC / OAuth2 Token Validation & Claim Enforcement (`OidcExternalIdentityService`, `FactoryContextAuthorizationMiddleware`)**:
  - Validates external JWT signatures (JWKS discovery / public keyset), issuer, audience, and lifetime when `EnterpriseAuth:Enabled == true`.
  - Resolves internal `FactoryId`, `ContextType`, `AdminRole`, and `DriverId` strictly from backend `RoleMappings`, `FactoryCodeMappings`, and PostgreSQL `factories`/`drivers`/`driver_factory_assignments` — never trusting client-supplied `factoryId`, query parameters, or unmapped role claims (`403 UNMAPPED_ENTERPRISE_ROLE` / `403 UNMAPPED_FACTORY_CODE`).
  - Supports session revocation (`POST /api/v1/auth/enterprise/logout`) and automatic context revocation when employee directory sync deactivates an external identity.
- **Production Startup Fail-Fast Guards (`ProductionSafetyValidatorHostedService`)**:
  - Rejects boot in `Production` environment if: `ContextAuth:SigningKey` < 32 chars, `Otp:Pepper` < 16 chars, `ContextAuth:AdminBootstrapKey` < 16 chars, `Cors:AllowedOrigins` contains `*`, `EnterpriseAuth:AllowHs256TestKey == true`, or any integration adapter uses `SandboxMock`.
- **Container & Proxy Hardening (`infrastructure/`)**:
  - [`Dockerfile.backend`](file:///c:/Users/gsven/mheBookingApp/infrastructure/Dockerfile.backend) runs as non-root `USER $APP_UID`.
  - [`docker-compose.yml`](file:///c:/Users/gsven/mheBookingApp/infrastructure/docker-compose.yml) disables Swagger by default (`MHE_SWAGGER_ENABLED:-false`) and binds database/cache ports to localhost when deployed on a single host.
  - [`nginx.prod.conf`](file:///c:/Users/gsven/mheBookingApp/infrastructure/nginx/nginx.prod.conf) enforces TLS 1.2/1.3, HSTS, `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, and WebSocket upgrade headers for `/hubs/`.
