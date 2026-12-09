# ENTERPRISE INTEGRATIONS & IDENTITY CONFIGURATION GUIDE

## Configuration Keys (`appsettings.json` / Environment Variables)

### 1. Enterprise OIDC / OAuth2 (`EnterpriseAuth`)
- `EnterpriseAuth:Enabled`: `false` by default (set `true` alongside production OIDC tenant metadata).
- `EnterpriseAuth:PreserveNoLoginPortals`: keeps provisioned kiosk/driver tablet tokens operational alongside OIDC.
- `EnterpriseAuth:Authority` / `EnterpriseAuth:JwksUri`: corporate OIDC discovery base URL or JWKS endpoint.
- `EnterpriseAuth:Issuer` & `EnterpriseAuth:Audience`: expected token issuer and API audience.
- `EnterpriseAuth:AllowHs256TestKey`: **must remain `false` in Production** (enforced at startup).
- `EnterpriseAuth:RoleMappings`: maps IdP role strings -> `SUPER_ADMIN`, `FACTORY_ADMIN`, `DISPATCH_OPERATOR`, `FLEET_MANAGER`, `READ_ONLY_AUDITOR`, `DRIVER_PORTAL`, `USER_PORTAL`.
- `EnterpriseAuth:FactoryCodeMappings`: maps external plant identifiers to canonical `Factory.Code`.

### 2. Integration Providers (`EnterpriseIntegrations`)
Each domain (`EmployeeDirectory`, `DriverRoster`, `MheInventory`, `Maintenance`, `Notifications`) supports:
- `Mode`: `Disabled` (default), `HttpRest` (requires valid `BaseUrl`), or `SandboxMock` (blocked in `Production`).
- Resilience controls: `TimeoutSeconds`, `MaxRetries`, `InitialBackoffMs`, `CircuitFailureThreshold`, `CircuitOpenSeconds`.

## Admin Integration Endpoints (`/api/v1/admin/integrations`)
- `GET /overview`: OIDC status + per-domain mode, circuit breaker state, watermark timestamps, dead-letter counts.
- `POST /{domain}/sync`: trigger `FULL`, `INCREMENTAL`, or `EVENT_DRIVEN` sync with optional `IdempotencyKey`.
- `GET /runs`: inspect historical sync runs and conflict counters.
- `GET /dead-letters` & `POST /dead-letters/{id}/retry`: inspect and manually replay failed integration calls.
- `GET /notifications` & `GET /identity-mappings`: inspect outbound notification delivery logs and mapped identities.
- `POST /identity/preview-mapping`: test role and factory claim resolution before deploying OIDC changes.
