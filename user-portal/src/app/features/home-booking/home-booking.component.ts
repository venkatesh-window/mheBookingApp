import { Component, OnInit, computed, effect, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router } from '@angular/router';
import { UserPortalApiService } from '../../core/api/user-portal-api.service';
import { FactoryContextStore } from '../../core/auth/factory-context.store';
import {
  BookingLocationInput,
  BookingType,
  FactoryLocation,
  MheTypeSummary
} from '../../core/models/user-portal.models';
import { FactoryMapComponent } from '../../shared/components/factory-map.component';
import { IndustrialIconComponent } from '../../shared/components/industrial-icon.component';
import { LocationComboboxComponent } from '../../shared/components/location-combobox.component';

@Component({
  selector: 'app-home-booking',
  standalone: true,
  imports: [
    ReactiveFormsModule,
    IndustrialIconComponent,
    LocationComboboxComponent,
    FactoryMapComponent
  ],
  template: `
    <div class="booking-workspace">
      <section class="map-and-catalog">
        <div class="cat-card panel-pad">
          <div class="panel-head">
            <div>
              <h1 class="page-title">Request Material Handling Equipment</h1>
              <p class="page-sub">
                Select verified pickup and drop stations within {{ store.factory()?.factoryName || 'authorized factory' }}.
              </p>
            </div>
            <div class="map-mode-group" role="group" aria-label="Map click mode">
              <button
                type="button"
                class="mode-btn"
                [class.is-active]="mapMode() === 'pick-pickup'"
                (click)="toggleMapMode('pick-pickup')">
                Pick Pickup on Map
              </button>
              <button
                type="button"
                class="mode-btn"
                [class.is-active]="mapMode() === 'pick-drop'"
                (click)="toggleMapMode('pick-drop')">
                Pick Drop on Map
              </button>
            </div>
          </div>

          <div class="map-container">
            <app-factory-map
              [centerLat]="store.factory()?.centerLatitude ?? 0"
              [centerLon]="store.factory()?.centerLongitude ?? 0"
              [geofenceRadiusMeters]="store.factory()?.geofenceRadiusMeters ?? 1500"
              [locations]="locations()"
              [pickup]="selectedPickup()"
              [drop]="selectedDrop()"
              [interactiveMode]="mapMode()"
              (stationClicked)="onMapStationClick($event)"
              (coordinateClicked)="onMapCoordinateClick($event)" />
          </div>
        </div>

        <div class="cat-card panel-pad">
          <div class="section-header">
            <h2>Select Equipment Category</h2>
            <span class="meta-count">{{ mheTypes().length }} factory categories</span>
          </div>

          @if (loadingCatalog()) {
            <div class="state-box">Loading factory equipment catalog...</div>
          } @else if (mheTypes().length === 0) {
            <div class="state-box">
              No MHE categories have been imported for this factory yet. Import MHE inventory via Admin API first.
            </div>
          } @else {
            <div class="mhe-grid" role="radiogroup" aria-label="MHE Category Selection">
              @for (item of mheTypes(); track item.id) {
                <button
                  type="button"
                  role="radio"
                  class="mhe-card"
                  [class.is-selected]="selectedMheId() === item.id"
                  [attr.aria-checked]="selectedMheId() === item.id"
                  (click)="selectMhe(item)">
                  <div class="mhe-card-top">
                    <span class="mhe-icon-box">
                      <app-icon [name]="item.iconKey || 'forklift'" [size]="24" />
                    </span>
                    <span class="avail-chip" [class.none]="item.currentlyAvailableUnits === 0">
                      {{ item.currentlyAvailableUnits }} / {{ item.totalOperationalUnits }} ready
                    </span>
                  </div>
                  <div class="mhe-name">{{ item.name }}</div>
                  <div class="mhe-desc">{{ item.description }}</div>
                  <div class="mhe-specs">
                    <span>{{ item.minCapacityKg }}-{{ item.maxCapacityKg }} kg</span>
                    <span>{{ item.defaultSpeedMps.toFixed(1) }} m/s</span>
                  </div>
                </button>
              }
            </div>
          }
        </div>
      </section>

      <aside class="booking-rail">
        <form class="cat-card panel-pad rail-form" [formGroup]="form" (ngSubmit)="submitBooking()">
          <h2 class="rail-title">Dispatch Details</h2>

          <div class="gps-row">
            <button
              type="button"
              class="mode-btn"
              [disabled]="gpsStatus() === 'REQUESTING'"
              (click)="requestBrowserLocation()">
              {{ gpsStatus() === 'REQUESTING' ? 'Locating GPS...' : 'Allow / Use My GPS' }}
            </button>
            <span class="gps-badge" [class.ok]="gpsStatus() === 'ALLOWED'" [class.warn]="gpsStatus() === 'DENIED' || gpsStatus() === 'UNAVAILABLE'">
              Location: {{ gpsStatus() }}
            </span>
          </div>
          @if (gpsMessage()) {
            <div class="policy-note">
              <span>{{ gpsMessage() }}</span>
              @if (nearestSuggestedPickup(); as np) {
                <button type="button" class="snap-btn" (click)="setPickupFromLocation(np)">
                  Select {{ np.name }}
                </button>
              }
            </div>
          }

          <app-location-combobox
            label="Pickup Location"
            placeholder="Choose pickup bay or click map..."
            [locations]="pickupLocations()"
            [selectedId]="selectedPickup()?.factoryLocationId ?? null"
            [invalid]="submitted() && !selectedPickup()"
            (locationSelected)="setPickupFromLocation($event)" />

          @if (selectedPickup() && !selectedPickup()!.factoryLocationId) {
            <div class="coord-chip">
              Map Point: {{ selectedPickup()!.latitude.toFixed(5) }}, {{ selectedPickup()!.longitude.toFixed(5) }}
            </div>
          }

          <div class="gps-row">
            <button
              type="button"
              class="mode-btn"
              [disabled]="gpsStatus() === 'REQUESTING'"
              (click)="requestBrowserLocation()">
              {{ gpsStatus() === 'REQUESTING' ? 'Locating GPS...' : 'Allow / Use My GPS' }}
            </button>
            <span class="gps-badge" [class.ok]="gpsStatus() === 'ALLOWED'" [class.warn]="gpsStatus() === 'DENIED' || gpsStatus() === 'UNAVAILABLE'">
              Location: {{ gpsStatus() }}
            </span>
          </div>
          @if (gpsMessage()) {
            <div class="policy-note">
              <span>{{ gpsMessage() }}</span>
              @if (nearestSuggestedPickup(); as np) {
                <button type="button" class="snap-btn" (click)="setPickupFromLocation(np)">
                  Select {{ np.name }}
                </button>
              }
            </div>
          }

          <app-location-combobox
            label="Drop Destination"
            placeholder="Choose destination bay or click map..."
            [locations]="dropLocations()"
            [selectedId]="selectedDrop()?.factoryLocationId ?? null"
            [invalid]="submitted() && !selectedDrop()"
            (locationSelected)="setDropFromLocation($event)" />

          @if (selectedDrop() && !selectedDrop()!.factoryLocationId) {
            <div class="coord-chip">
              Map Point: {{ selectedDrop()!.latitude.toFixed(5) }}, {{ selectedDrop()!.longitude.toFixed(5) }}
            </div>
          }

          @if (sameLocationError()) {
            <div class="alert-box danger" role="alert">
              <app-icon name="alert" [size]="16" />
              <span>Pickup and drop locations must be different.</span>
            </div>
          }

          <div class="field-group">
            <span class="field-label">Booking Type</span>
            <div class="segmented" role="radiogroup" aria-label="Booking Type">
              <button
                type="button"
                class="seg-btn"
                [class.is-active]="bookingType() === 'IMMEDIATE'"
                (click)="setBookingType('IMMEDIATE')">
                Book Immediately
              </button>
              <button
                type="button"
                class="seg-btn"
                [class.is-active]="bookingType() === 'SCHEDULED'"
                (click)="setBookingType('SCHEDULED')">
                Schedule Later
              </button>
            </div>
          </div>

          @if (bookingType() === 'SCHEDULED') {
            <div class="scheduled-fields">
              <div class="field-group">
                <label class="field-label" for="scheduledStart">Scheduled Start Time</label>
                <input
                  id="scheduledStart"
                  type="datetime-local"
                  class="text-input"
                  formControlName="scheduledStartLocal" />
              </div>
              <div class="field-group">
                <label class="field-label" for="durationMin">Estimated Duration (Minutes)</label>
                <input
                  id="durationMin"
                  type="number"
                  min="5"
                  max="480"
                  class="text-input"
                  formControlName="estimatedDurationMinutes" />
              </div>
            </div>
          }

          <div class="field-row">
            <div class="field-group">
              <label class="field-label" for="capKg">Required Load (kg, optional)</label>
              <input
                id="capKg"
                type="number"
                min="1"
                class="text-input"
                formControlName="requiredCapacityKg"
                placeholder="e.g. 2000" />
            </div>
            <div class="field-group">
              <label class="field-label" for="stationLbl">Requesting Station</label>
              <input
                id="stationLbl"
                type="text"
                class="text-input"
                formControlName="requestedStationLabel"
                placeholder="Console / Bay" />
            </div>
          </div>

          <div class="field-group">
            <label class="field-label" for="notes">Handling Instructions (Optional)</label>
            <textarea
              id="notes"
              rows="2"
              class="text-input"
              formControlName="notes"
              placeholder="Pallet dimensions, dock door, or safety note"></textarea>
          </div>

          @if (submitError()) {
            <div class="alert-box danger" role="alert">
              <app-icon name="alert" [size]="16" />
              <span>{{ submitError() }}</span>
            </div>
          }

          <div class="policy-note">
            Actual MHE asset registration number is allocated atomically when an eligible factory operator accepts.
          </div>

          <button
            type="submit"
            class="btn btn-primary submit-btn"
            [disabled]="submitting() || !store.isProvisioned()">
            @if (submitting()) {
              <span>Submitting Request...</span>
            } @else if (bookingType() === 'SCHEDULED') {
              <span>Schedule MHE Booking</span>
            } @else {
              <span>Book MHE Now</span>
            }
          </button>
        </form>
      </aside>
    </div>
  `,
  styles: [`
    .booking-workspace {
      display: grid;
      grid-template-columns: 1fr;
      gap: 18px;
    }

    @media (min-width: 1024px) {
      .booking-workspace {
        grid-template-columns: 7fr 5fr;
        align-items: start;
      }
    }

    .map-and-catalog {
      display: flex;
      flex-direction: column;
      gap: 18px;
    }

    .panel-pad {
      padding: 18px;
    }

    .panel-head {
      display: flex;
      flex-direction: column;
      gap: 12px;
      margin-bottom: 14px;
    }

    @media (min-width: 680px) {
      .panel-head {
        flex-direction: row;
        justify-content: space-between;
        align-items: flex-start;
      }
    }

    .page-title {
      margin: 0;
      font-size: 22px;
      line-height: 1.2;
      font-weight: 700;
    }

    .page-sub {
      margin: 4px 0 0;
      color: var(--ink-secondary);
      font-size: 14px;
    }

    .map-mode-group {
      display: flex;
      gap: 8px;
      flex-wrap: wrap;
    }

    .mode-btn {
      min-height: 36px;
      padding: 0 12px;
      border-radius: 6px;
      border: 1px solid var(--border-strong);
      background: var(--bg-surface);
      font-size: 13px;
      font-weight: 600;
      cursor: pointer;

      &.is-active {
        background: var(--ink-primary);
        color: #ffffff;
        border-color: var(--ink-primary);
      }
    }

    .map-container {
      height: 340px;
    }

    .section-header {
      display: flex;
      justify-content: space-between;
      align-items: center;
      margin-bottom: 14px;

      h2 {
        margin: 0;
        font-size: 17px;
      }
    }

    .meta-count {
      font-size: 13px;
      color: var(--ink-muted);
      font-family: var(--font-mono);
    }

    .mhe-grid {
      display: grid;
      grid-template-columns: 1fr;
      gap: 12px;
    }

    @media (min-width: 600px) {
      .mhe-grid {
        grid-template-columns: repeat(2, minmax(0, 1fr));
      }
    }

    .mhe-card {
      text-align: left;
      padding: 14px;
      border-radius: var(--radius-md);
      border: 1px solid var(--border-hairline);
      background: var(--bg-surface);
      cursor: pointer;
      display: flex;
      flex-direction: column;
      gap: 6px;
      transition: border-color 150ms ease, background-color 150ms ease;

      &:hover {
        border-color: var(--ink-primary);
      }

      &.is-selected {
        border: 2px solid var(--accent-primary);
        background: var(--accent-primary-soft);
      }
    }

    .mhe-card-top {
      display: flex;
      justify-content: space-between;
      align-items: center;
    }

    .mhe-icon-box {
      width: 40px;
      height: 40px;
      border-radius: 8px;
      background: var(--bg-muted);
      border: 1px solid var(--border-hairline);
      display: inline-flex;
      align-items: center;
      justify-content: center;
    }

    .avail-chip {
      font-size: 12px;
      font-weight: 700;
      padding: 3px 8px;
      border-radius: 999px;
      background: var(--status-ok-bg);
      color: var(--status-ok);
      border: 1px solid #b7dec4;

      &.none {
        background: var(--status-warn-bg);
        color: var(--status-warn);
        border-color: #f4d39d;
      }
    }

    .mhe-name {
      font-weight: 700;
      font-size: 15px;
    }

    .mhe-desc {
      font-size: 13px;
      color: var(--ink-secondary);
    }

    .mhe-specs {
      display: flex;
      justify-content: space-between;
      font-family: var(--font-mono);
      font-size: 12px;
      color: var(--ink-muted);
      margin-top: 4px;
    }

    .rail-form {
      display: flex;
      flex-direction: column;
      gap: 14px;
    }

    .rail-title {
      margin: 0;
      font-size: 18px;
    }

    .coord-chip {
      font-family: var(--font-mono);
      font-size: 12px;
      color: var(--ink-secondary);
      padding: 4px 8px;
      background: var(--bg-muted);
      border: 1px solid var(--border-hairline);
      border-radius: 4px;
    }

    .field-group {
      display: flex;
      flex-direction: column;
      gap: 6px;
    }

    .field-row {
      display: grid;
      grid-template-columns: 1fr;
      gap: 12px;
    }

    @media (min-width: 520px) {
      .field-row {
        grid-template-columns: 1fr 1fr;
      }
    }

    .field-label {
      font-size: 12px;
      font-weight: 700;
      text-transform: uppercase;
      letter-spacing: 0.04em;
      color: var(--ink-primary);
    }

    .text-input {
      width: 100%;
      min-height: 42px;
      padding: 8px 10px;
      border-radius: var(--radius-sm);
      border: 1px solid var(--border-strong);
      font-size: 14px;
      color: var(--ink-primary);
      background: var(--bg-surface);
    }

    .segmented {
      display: grid;
      grid-template-columns: 1fr 1fr;
      gap: 8px;
    }

    .seg-btn {
      min-height: 42px;
      border-radius: var(--radius-sm);
      border: 1px solid var(--border-strong);
      background: var(--bg-surface);
      font-weight: 600;
      font-size: 13px;
      cursor: pointer;

      &.is-active {
        background: var(--ink-primary);
        color: #ffffff;
        border-color: var(--ink-primary);
      }
    }

    .scheduled-fields {
      display: flex;
      flex-direction: column;
      gap: 12px;
      padding: 12px;
      border: 1px solid var(--border-hairline);
      border-radius: var(--radius-sm);
      background: var(--bg-muted);
    }

    .alert-box {
      display: flex;
      align-items: center;
      gap: 8px;
      padding: 10px 12px;
      border-radius: var(--radius-sm);
      font-size: 13px;
      font-weight: 600;
      border: 1px solid var(--border-hairline);

      &.danger {
        background: var(--status-danger-bg);
        color: var(--status-danger);
        border-color: #f3c1bd;
      }
    }

    .policy-note {
      font-size: 12px;
      color: var(--ink-muted);
      padding: 8px 10px;
      background: var(--bg-muted);
      border: 1px solid var(--border-hairline);
      border-radius: var(--radius-sm);
      display: grid;
      gap: 6px;
    }

    .gps-row {
      display: flex;
      justify-content: space-between;
      align-items: center;
      gap: 8px;
      flex-wrap: wrap;
    }

    .gps-badge {
      font-size: 11px;
      font-weight: 700;
      padding: 3px 8px;
      border-radius: 999px;
      background: var(--bg-muted);
      color: var(--ink-secondary);
      &.ok { background: var(--status-ok-bg); color: var(--status-ok); }
      &.warn { background: var(--status-danger-bg); color: var(--status-danger); }
    }

    .snap-btn {
      justify-self: start;
      padding: 4px 8px;
      border-radius: 4px;
      border: 1px solid var(--border-strong);
      background: var(--bg-surface);
      font-size: 12px;
      font-weight: 600;
      cursor: pointer;
    }

    .state-box {
      padding: 20px;
      text-align: center;
      color: var(--ink-secondary);
      border: 1px dashed var(--border-strong);
      border-radius: var(--radius-sm);
      font-size: 14px;
    }

    .submit-btn {
      width: 100%;
      font-size: 15px;
    }
  `]
})
export class HomeBookingComponent implements OnInit {
  private readonly fb = inject(FormBuilder);
  private readonly api = inject(UserPortalApiService);
  private readonly router = inject(Router);
  readonly store = inject(FactoryContextStore);

  readonly locations = signal<FactoryLocation[]>([]);
  readonly mheTypes = signal<MheTypeSummary[]>([]);
  readonly loadingCatalog = signal<boolean>(true);
  readonly mapMode = signal<'view' | 'pick-pickup' | 'pick-drop'>('view');
  readonly gpsStatus = signal<'IDLE' | 'REQUESTING' | 'ALLOWED' | 'DENIED' | 'UNAVAILABLE'>('IDLE');
  readonly gpsMessage = signal<string | null>(null);
  readonly nearestSuggestedPickup = signal<FactoryLocation | null>(null);

  readonly selectedPickup = signal<BookingLocationInput | null>(null);
  readonly selectedDrop = signal<BookingLocationInput | null>(null);
  readonly selectedMheId = signal<string | null>(null);
  readonly bookingType = signal<BookingType>('IMMEDIATE');

  readonly submitted = signal<boolean>(false);
  readonly submitting = signal<boolean>(false);
  readonly submitError = signal<string | null>(null);

  readonly pickupLocations = computed(() => this.locations().filter((l) => l.isPickupAllowed));
  readonly dropLocations = computed(() => this.locations().filter((l) => l.isDropAllowed));

  readonly sameLocationError = computed(() => {
    const p = this.selectedPickup();
    const d = this.selectedDrop();
    if (!p || !d) return false;
    if (p.factoryLocationId && d.factoryLocationId) {
      return p.factoryLocationId === d.factoryLocationId;
    }
    return Math.abs(p.latitude - d.latitude) < 0.00001 && Math.abs(p.longitude - d.longitude) < 0.00001;
  });

  readonly form = this.fb.group({
    scheduledStartLocal: [''],
    estimatedDurationMinutes: [30, [Validators.min(5), Validators.max(480)]],
    requiredCapacityKg: [null as number | null],
    requestedStationLabel: [''],
    notes: ['']
  });

  private lastFactorySelection = '';
  private initialized = false;

  constructor() {
    effect(() => {
      const fid = this.store.selectedFactoryId();
      if (this.initialized && fid && fid !== this.lastFactorySelection) {
        this.lastFactorySelection = fid;
        this.selectedPickup.set(null);
        this.selectedDrop.set(null);
        this.selectedMheId.set(null);
        this.gpsMessage.set(null);
        this.nearestSuggestedPickup.set(null);
        this.loadFactoryData();
      }
    });
  }

  ngOnInit(): void {
    if (!this.store.isProvisioned()) {
      this.loadingCatalog.set(false);
      return;
    }
    this.lastFactorySelection = this.store.selectedFactoryId();
    this.initialized = true;
    this.loadFactoryData();
  }

  loadFactoryData(): void {
    this.loadingCatalog.set(true);
    this.api.getFactoryContext().subscribe({
      next: (ctx) => {
        this.lastFactorySelection = ctx.factoryId;
        this.store.setFactoryContext(ctx);
        if (!this.form.value.requestedStationLabel && ctx.deviceOrStationCode) {
          this.form.patchValue({ requestedStationLabel: ctx.deviceOrStationCode });
        }
      },
      error: (err) => this.submitError.set(err?.error?.detail || 'Failed to load factory context.')
    });

    this.api.getFactoryLocations().subscribe({
      next: (locs) => this.locations.set(locs),
      error: (err) => this.submitError.set(err?.error?.detail || 'Failed to load factory locations.')
    });

    this.api.getMheTypes().subscribe({
      next: (types) => {
        this.mheTypes.set(types);
        if (types.length > 0 && !this.selectedMheId()) {
          this.selectedMheId.set(types[0].id);
        }
        this.loadingCatalog.set(false);
      },
      error: (err) => {
        this.loadingCatalog.set(false);
        this.submitError.set(err?.error?.detail || 'Failed to load MHE catalog.');
      }
    });
  }

  toggleMapMode(mode: 'pick-pickup' | 'pick-drop'): void {
    this.mapMode.set(this.mapMode() === mode ? 'view' : mode);
  }

  setPickupFromLocation(loc: FactoryLocation): void {
    this.selectedPickup.set({
      factoryLocationId: loc.id,
      label: loc.name,
      latitude: loc.latitude,
      longitude: loc.longitude
    });
  }

  setDropFromLocation(loc: FactoryLocation): void {
    this.selectedDrop.set({
      factoryLocationId: loc.id,
      label: loc.name,
      latitude: loc.latitude,
      longitude: loc.longitude
    });
  }

  onMapStationClick(loc: FactoryLocation): void {
    if (this.mapMode() === 'pick-drop') {
      if (loc.isDropAllowed) this.setDropFromLocation(loc);
      this.mapMode.set('view');
    } else {
      if (loc.isPickupAllowed) this.setPickupFromLocation(loc);
      if (this.mapMode() === 'pick-pickup') this.mapMode.set('view');
    }
  }

  onMapCoordinateClick(coords: { latitude: number; longitude: number }): void {
    if (this.mapMode() === 'pick-pickup') {
      this.selectedPickup.set({
        factoryLocationId: null,
        label: `Custom Pickup (${coords.latitude.toFixed(4)}, ${coords.longitude.toFixed(4)})`,
        latitude: coords.latitude,
        longitude: coords.longitude
      });
      this.mapMode.set('view');
    } else if (this.mapMode() === 'pick-drop') {
      this.selectedDrop.set({
        factoryLocationId: null,
        label: `Custom Drop (${coords.latitude.toFixed(4)}, ${coords.longitude.toFixed(4)})`,
        latitude: coords.latitude,
        longitude: coords.longitude
      });
      this.mapMode.set('view');
    }
  }

  selectMhe(item: MheTypeSummary): void {
    this.selectedMheId.set(item.id);
  }

  requestBrowserLocation(): void {
    if (typeof navigator === 'undefined' || !navigator.geolocation) {
      this.gpsStatus.set('UNAVAILABLE');
      this.gpsMessage.set('Browser geolocation API is unavailable. Select a pickup bay or click on the factory map.');
      return;
    }

    this.gpsStatus.set('REQUESTING');
    this.gpsMessage.set(null);
    this.nearestSuggestedPickup.set(null);

    navigator.geolocation.getCurrentPosition(
      (pos) => {
        const lat = pos.coords.latitude;
        const lon = pos.coords.longitude;
        const acc = Math.round(pos.coords.accuracy ?? 0);
        this.gpsStatus.set('ALLOWED');

        const fac = this.store.factory();
        if (!fac) {
          this.gpsMessage.set(`Location allowed (${lat.toFixed(5)}, ${lon.toFixed(5)}, ±${acc}m).`);
          return;
        }

        const distMeters = this.haversineMeters(lat, lon, fac.centerLatitude, fac.centerLongitude);
        const nearest = this.findNearestPickup(lat, lon);
        this.nearestSuggestedPickup.set(nearest);

        if (distMeters <= fac.geofenceRadiusMeters) {
          this.selectedPickup.set({
            factoryLocationId: null,
            label: `My GPS (${lat.toFixed(4)}, ${lon.toFixed(4)})`,
            latitude: lat,
            longitude: lon
          });
          this.gpsMessage.set(`Location allowed inside ${fac.factoryName} (${Math.round(distMeters)}m from center, ±${acc}m). Pickup updated.`);
        } else {
          this.gpsMessage.set(
            `Location allowed (${lat.toFixed(4)}, ${lon.toFixed(4)}, ±${acc}m), which is ${(distMeters / 1000).toFixed(1)} km outside ${fac.factoryName} geofence. Pick a factory dock below.`
          );
        }
      },
      (err) => {
        if (err.code === 1) {
          this.gpsStatus.set('DENIED');
          this.gpsMessage.set('Location permission denied in browser. Allow location access in browser site settings or pick a bay below.');
        } else {
          this.gpsStatus.set('UNAVAILABLE');
          this.gpsMessage.set(`Unable to acquire browser GPS: ${err.message}`);
        }
      },
      { enableHighAccuracy: true, timeout: 10000, maximumAge: 5000 }
    );
  }

  private findNearestPickup(lat: number, lon: number): FactoryLocation | null {
    const candidates = this.pickupLocations();
    if (candidates.length === 0) return null;
    let best = candidates[0];
    let bestDist = this.haversineMeters(lat, lon, best.latitude, best.longitude);
    for (let i = 1; i < candidates.length; i++) {
      const d = this.haversineMeters(lat, lon, candidates[i].latitude, candidates[i].longitude);
      if (d < bestDist) {
        best = candidates[i];
        bestDist = d;
      }
    }
    return best;
  }

  private haversineMeters(lat1: number, lon1: number, lat2: number, lon2: number): number {
    const r = 6371000;
    const dLat = ((lat2 - lat1) * Math.PI) / 180;
    const dLon = ((lon2 - lon1) * Math.PI) / 180;
    const a =
      Math.sin(dLat / 2) * Math.sin(dLat / 2) +
      Math.cos((lat1 * Math.PI) / 180) * Math.cos((lat2 * Math.PI) / 180) *
      Math.sin(dLon / 2) * Math.sin(dLon / 2);
    return r * 2 * Math.atan2(Math.sqrt(a), Math.sqrt(1 - a));
  }

  setBookingType(type: BookingType): void {
    this.bookingType.set(type);
  }

  submitBooking(): void {
    this.submitted.set(true);
    this.submitError.set(null);

    const pickup = this.selectedPickup();
    const drop = this.selectedDrop();
    const mheTypeId = this.selectedMheId();

    if (!pickup || !drop) {
      this.submitError.set('Select both a pickup location and a drop destination.');
      return;
    }
    if (this.sameLocationError()) {
      this.submitError.set('Pickup and drop locations must be distinct.');
      return;
    }
    if (!mheTypeId) {
      this.submitError.set('Select an MHE equipment category.');
      return;
    }

    let scheduledIso: string | null = null;
    if (this.bookingType() === 'SCHEDULED') {
      const localVal = this.form.value.scheduledStartLocal;
      if (!localVal) {
        this.submitError.set('Select a future date and time for a scheduled booking.');
        return;
      }
      const parsed = new Date(localVal);
      if (Number.isNaN(parsed.getTime()) || parsed.getTime() <= Date.now() + 60_000) {
        this.submitError.set('Scheduled start time must be at least 1 minute in the future.');
        return;
      }
      scheduledIso = parsed.toISOString();
    }

    this.submitting.set(true);
    this.api.createBooking({
      mheTypeId,
      requiredCapacityKg: this.form.value.requiredCapacityKg || null,
      bookingType: this.bookingType(),
      scheduledStartAt: scheduledIso,
      estimatedDurationMinutes: Number(this.form.value.estimatedDurationMinutes || 30),
      requestedStationLabel: this.form.value.requestedStationLabel || 'USER_PORTAL',
      pickup,
      drop,
      notes: this.form.value.notes || null
    }).subscribe({
      next: (created) => {
        this.submitting.set(false);
        if (created.status === 'ACCEPTED' || created.status === 'EN_ROUTE_TO_PICKUP') {
          void this.router.navigate(['/bookings', created.bookingId, 'track']);
        } else {
          void this.router.navigate(['/bookings', created.bookingId, 'dispatch']);
        }
      },
      error: (err) => {
        this.submitting.set(false);
        this.submitError.set(err?.error?.detail || 'Failed to submit booking request.');
      }
    });
  }
}
