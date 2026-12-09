# USER PORTAL GUIDE — REQUESTOR STATION OPERATIONS

**Application**: `user-portal/` (Default Port `4200`)  
**Access Model**: Pre-provisioned station/kiosk context token (no individual username/password login prompt) or optional enterprise OIDC SSO token exchange when enabled.

## Creating an MHE Request
1. Verify your authorized station banner displays your plant name and station code (`Station Context`).
2. Choose **Immediate Request** (dispatched right away) or **Scheduled Request** (choose target future date/time + duration in minutes).
3. Select the required **MHE Category** (using category selector buttons) and load weight if applicable.
4. Pick your **Pickup Location** and **Drop Location** from plant bays/docks (or tap custom valid coordinates inside your factory geofence).
5. Submit the request:
   - Immediate bookings immediately enter **13-second expanding-radius dispatch search**.
   - Scheduled bookings queue in `CREATED` and release automatically before the scheduled start lead time.

## Live Dispatch Search & Driver Tracking
- Watch the live dispatch search card show current radius expansion (e.g., `100m -> 200m`), drivers notified, and countdown to next expansion.
- If no driver accepts by maximum radius (`NO_DRIVER_FOUND`), click **Retry Dispatch** or **Cancel Booking**.
- Once accepted, the map switches to live driver tracking showing assigned **MHE Asset #**, driver name, road-network route, and live **ETA**.

## Pickup OTP Verification & Delivery Confirmation
- When the driver arrives at pickup, a **6-digit single-use Pickup OTP** appears strictly on your User Portal screen (and never in Driver Portal).
- Share the 6-digit OTP verbally/visually with the driver at cargo handover; click **Resend OTP** if expired or locked out after cooldown.
- After delivery at destination:
  - If your factory enables `RequireEmployeeDeliveryConfirmation`, click **Confirm Delivery Completed** on the booking card to close the trip and release the MHE unit.
- Use the **History** tab to view prior trips or submit **Pilot / Floor Feedback** (`Booking Failure`, `Location Incorrect`, `GPS Accuracy`, `Other`).
