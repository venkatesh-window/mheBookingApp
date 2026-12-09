# PHASE 10 — ENTERPRISE SYSTEM INTEGRATION & IDENTITY MANAGEMENT

## Status
**Completed & Verified** (`MHE.UnitTests` 50/50, `Phase10EnterpriseIntegrationTests` 2/2 against PostgreSQL 18.6, `admin-portal` build + 4/4 ChromeHeadless Karma specs).

Note: No internal Caterpillar corporate APIs, OIDC tenants, credentials, or CMMS hosts exist in this local workspace. All external adapters are **Disabled by default**, implemented cleanly behind interface boundaries (`HttpRest` configurable client + clearly isolated `SandboxMock` adapters blocked in `Production`).

## Implemented Architecture

1. **Dual-Path Enterprise Identity (`OidcExternalIdentityService`, `EnterpriseAuthController`, `FactoryContextAuthorizationMiddleware`)**:
   - Preserves zero-login kiosk and tablet `ProvisionedContext` tokens (`PreserveNoLoginPortals = true`).
   - Adds standards-compliant OIDC / OAuth2 JWT verification (`Microsoft.IdentityModel.JsonWebTokens`) supporting OIDC JWKS discovery + key caching, explicit issuer/audience/lifetime validation, and non-production HMAC test signing (`AllowHs256TestKey`, explicitly blocked in `Production`).
   - Enforces strict server-side claim mapping (`RoleMappings` + canonical uppercase `FactoryCodeMappings` against PostgreSQL `factories` and `drivers`): never trusts client-supplied `factoryId`, query overrides, or unmapped roles (`403 UNMAPPED_ENTERPRISE_ROLE` / `403 UNMAPPED_FACTORY_CODE`).
   - Supports token exchange (`POST /api/v1/auth/enterprise/exchange`), direct `Authorization: Bearer <oidc_jwt>` authorization, session logout revocation (`POST /api/v1/auth/enterprise/logout`), and admin claim-mapping dry-run preview (`POST /api/v1/admin/integrations/identity/preview-mapping`).

2. **Pluggable External Adapters & Conflict-Safe Synchronization (`EnterpriseSyncOrchestrator`, `EnterpriseIntegrationRepository`, `EnterpriseSyncApplier`)**:
   - **Contracts**: `IEmployeeDirectoryAdapter`, `IDriverRosterAdapter`, `IMheInventoryAdapter`, `IMaintenanceSystemAdapter`, `INotificationDeliveryChannel`.
   - **Persistence (`20261208084732_Phase10EnterpriseIntegrations`)**: `external_identity_mappings`, `integration_sync_runs`, `integration_dead_letters`, `integration_checkpoints`, `notification_delivery_logs`.
   - **Sync Modes & Idempotency**: Supports `FULL`, `INCREMENTAL` (persisted watermarks), and `EVENT_DRIVEN` with idempotency-key deduplication.
   - **Conflict Resolution Rules**:
     - Active booking locks (`CurrentBookingId != null`) protect drivers and MHE assets from inventory overwrite (`RecordsSkippedConflict`).
     - Unresolved `MAINTENANCE_BLOCK` alerts prevent MHE inventory sync from prematurely flipping an unsafe asset back to `Operational`.
     - Employee directory deactivation revokes active OIDC provisioned sessions cleanly.
     - Maintenance sync (`BlocksDispatch = true`) transitions asset to `Maintenance`/`OutOfService` (`Unavailable`), raises a deduplicated `MaintenanceBlock` operational alert, and immediately excludes the MHE from dispatch until maintenance clearance.

3. **Resilience, Circuit Breakers, Dead-Letter Replay & Multi-Channel Notifications**:
   - `IntegrationResilienceExecutor` + `InMemoryCircuitBreakerRegistry`: per-domain timeout enforcement, bounded retries with exponential backoff, automatic `CLOSED` -> `OPEN` -> `HALF_OPEN` circuit breaker transitions, and PostgreSQL dead-letter queuing with admin manual replay (`POST /api/v1/admin/integrations/dead-letters/{id}/retry`).
   - `NotificationDispatchService`: non-blocking multi-channel templated notifications (`Email`, `Sms`, `EnterpriseWebhook`) wired into booking creation, driver assignment, pickup verification, delivery completion, and issue reports with idempotency deduplication and zero OTP leakage.

4. **Production Safety Guard & Admin Portal UI**:
   - `ProductionSafetyValidatorHostedService` and `SandboxEnvironmentGuard` throw `InvalidOperationException` at startup if `SandboxMock` providers or `AllowHs256TestKey` are configured in `Production`.
   - `admin-portal` Settings (`DispatchConfigComponent`) adds an **Enterprise OIDC & Integrations** tab displaying auth status, per-domain adapter modes, circuit states, claim-mapping tester, sync triggers, dead-letter queue replay, and notification delivery logs.
