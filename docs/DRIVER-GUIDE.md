# DRIVER PORTAL GUIDE — MHE OPERATOR TABLET OPERATIONS

**Application**: `driver-portal/` (Default Port `4201`)  
**Access Model**: Pre-provisioned driver device context token pinned to your plant and driver profile (no login screen required).

## Starting a Shift & Availability
1. Open the Driver Portal on your mounted tablet.
2. Check your profile, qualified MHE certifications, and currently assigned MHE equipment.
3. Toggle status to **ONLINE / AVAILABLE** to begin receiving dispatch offers (heartbeat runs automatically).

## Receiving & Accepting Booking Offers
- Incoming requests in your factory & current dispatch radius appear automatically via SignalR with pickup/drop locations, cargo weight, and distance.
- Tap **Accept Job** to lock the MHE unit and booking atomically, or **Reject** with a brief reason.
- Once accepted, the active trip view plots your A* road-network route (`LEG_TO_PICKUP`) on the plant map.

## Navigation, Live GPS & Offline Buffering
- Your tablet transmits GPS updates continuously (Kalman + HMM/Viterbi smoothed on backend).
- If Wi-Fi drops in blind aisles or tunnels, telemetry samples buffer automatically in browser **IndexedDB** with unique `PointId` UUIDs and flush in chronological order once connectivity resumes.
- If a corridor is blocked physically, tap **Report Issue / Delay** so dispatchers see the alert immediately.

## Pickup OTP & Delivery Workflow
1. Drive inside the configured **Pickup Geofence** and tap **Arrived at Pickup**.
2. Ask the station requestor for their **6-digit Pickup OTP** and enter it on the Driver Portal keypad (`POST /verify-otp`). *(OTP verification is strictly backend-checked and rate-limited against brute-force attempts.)*
3. Upon OTP success, follow the newly computed A* **Destination Route** (`LEG_TO_DESTINATION`) to the drop dock.
4. Enter the destination geofence, tap **Arrived at Destination**, then tap **Submit / Complete Delivery** (if requestor confirmation is enabled, final completion transitions when the requestor confirms).
5. Use the **Yard Feedback** drawer anytime to flag GPS dead zones, blocked aisles, or workflow friction.
