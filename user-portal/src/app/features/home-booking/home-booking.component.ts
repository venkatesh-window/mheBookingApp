import { Component, OnInit, computed, effect, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router } from '@angular/router';
import { UserPortalApiService } from '../../core/api/user-portal-api.service';
import { FactoryContextStore } from '../../core/auth/factory-context.store';
import {
  BookingLocationInput,
  BookingType,
  FactoryLocation,
  MheTypeSummary,
  ScheduledAvailabilityResponse
} from '../../core/models/user-portal.models';
import { IndustrialIconComponent } from '../../shared/components/industrial-icon.component';

const CATEGORY_ORDER: readonly string[] = [
  'FORKLIFT',
  'TUGGER',
  'TOW_TRUCK',
  'STACKER',
  'HIGH_REACH',
  'OTHERS'
];

@Component({
  selector: 'app-home-booking',
  standalone: true,
  imports: [ReactiveFormsModule, IndustrialIconComponent],
  template: `
    <div class="booking-shell">
      <form class="cat-card booking-panel" [formGroup]="form" (ngSubmit)="submitBooking()">
        <div class="panel-head">
          <div>
            <h1 class="page-title">Request Material Handling Equipment</h1>
            <p class="page-sub">
              Pickup and drop places apply across the entire plant; selected factory filters which fleet vehicles are searched.
            </p>
          </div>
        </div>

        <section class="form-section" aria-label="Dispatch Details">
          <h2 class="section-title">Dispatch Details</h2>

          @if (!store.authRequired() && store.availableFactories().length > 1) {
            <div class="field-group">
              <label class="field-label" for="vehicleSearchFactory">Search Vehicles in Factory</label>
              <select
                id="vehicleSearchFactory"
                class="text-input select-input"
                [value]="store.selectedFactoryId()"
                (change)="onFactorySelect($any($event.target).value)">
                @for (fac of store.availableFactories(); track fac.id) {
                  <option [value]="fac.id">{{ fac.name }}</option>
                }
              </select>
            </div>
          }

          <div class="field-group">
            <label class="field-label" for="mheCategory">Select Equipment Category</label>
            @if (loadingCatalog()) {
              <div class="state-box">Loading equipment categories...</div>
            } @else if (orderedMheTypes().length === 0) {
              <div class="state-box">
                No equipment categories found for this factory.
              </div>
            } @else {
              <select
                id="mheCategory"
                class="text-input select-input"
                [value]="selectedMheId() ?? ''"
                [class.is-invalid]="submitted() && !selectedMheId()"
                (change)="onMheSelect($any($event.target).value)">
                <option value="" disabled>Select equipment category...</option>
                @for (item of orderedMheTypes(); track item.id) {
                  <option [value]="item.id">{{ item.name }}</option>
                }
              </select>
            }
          </div>

          <div class="field-row">
            <div class="field-group">
              <label class="field-label" for="pickupLocation">Pickup Location</label>
              <select
                id="pickupLocation"
                class="text-input select-input"
                [value]="selectedPickup()?.factoryLocationId ?? ''"
                [class.is-invalid]="submitted() && !selectedPickup()"
                (change)="onPickupSelect($any($event.target).value)">
                <option value="">Select pickup location...</option>
                @for (loc of pickupLocations(); track loc.id) {
                  <option [value]="loc.id">{{ loc.name }}</option>
                }
              </select>
            </div>

            <div class="field-group">
              <label class="field-label" for="dropLocation">Drop Destination</label>
              <select
                id="dropLocation"
                class="text-input select-input"
                [value]="selectedDrop()?.factoryLocationId ?? ''"
                [class.is-invalid]="submitted() && !selectedDrop()"
                (change)="onDropSelect($any($event.target).value)">
                <option value="">Select drop destination...</option>
                @for (loc of dropLocations(); track loc.id) {
                  <option [value]="loc.id">{{ loc.name }}</option>
                }
              </select>
            </div>
          </div>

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
                Book Now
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
              <div class="field-row">
                <div class="field-group">
                  <label class="field-label" for="scheduledStart">Scheduled Start Time</label>
                  <input
                    id="scheduledStart"
                    type="datetime-local"
                    class="text-input"
                    formControlName="scheduledStartLocal"
                    (change)="onScheduleParameterChange()" />
                </div>
                <div class="field-group">
                  <label class="field-label" for="durationMin">Estimated Duration (Minutes)</label>
                  <input
                    id="durationMin"
                    type="number"
                    min="5"
                    max="480"
                    class="text-input"
                    formControlName="estimatedDurationMinutes"
                    (change)="onScheduleParameterChange()" />
                </div>
              </div>

              <div class="schedule-search-bar">
                <button
                  type="button"
                  class="btn btn-secondary search-avail-btn"
                  [disabled]="searchingSchedule()"
                  (click)="searchScheduledVehicles(true)">
                  {{ searchingSchedule() ? 'Searching Available Vehicles...' : 'Search Available Vehicles' }}
                </button>
                <span class="search-hint">
                  Finds vehicles with no overlapping bookings during the selected scheduled window.
                </span>
              </div>

              @if (scheduleSearchError()) {
                <div class="alert-box danger" role="alert">
                  <app-icon name="alert" [size]="16" />
                  <span>{{ scheduleSearchError() }}</span>
                </div>
              } @else {
                @if (scheduledAvailability(); as avail) {
                  <div class="avail-box" [class.ok]="avail.canSchedule" [class.none]="!avail.canSchedule">
                    <div class="avail-head">
                      <strong>
                        {{ avail.canSchedule ? 'Available Vehicles for Scheduled Time' : 'No Vehicles Free in Scheduled Window' }}
                      </strong>
                      <span class="avail-count">{{ avail.netAvailableVehicleCount }} free slot(s)</span>
                    </div>
                    <p class="avail-summary">{{ avail.summaryMessage }}</p>
                    @if (avail.availableVehicles.length > 0) {
                      <div class="vehicle-chips">
                        @for (v of avail.availableVehicles; track v.assetId) {
                          <span class="vehicle-chip">#{{ v.assetNumber }} · {{ v.mheTypeName }}</span>
                        }
                      </div>
                    }
                    <p class="avail-footnote">
                      Vehicles remain unbooked right now; dispatch assigns the live vehicle automatically at your scheduled release time.
                    </p>
                  </div>
                }
              }
            </div>
          }

          <div class="field-group">
            <label class="field-label" for="capKg">Required Load (kg, optional)</label>
            <input
              id="capKg"
              type="number"
              min="1"
              class="text-input"
              formControlName="requiredCapacityKg"
              placeholder="e.g. 2000"
              (change)="onScheduleParameterChange()" />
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
            @if (bookingType() === 'SCHEDULED') {
              Vehicles are searched against your scheduled time window; dispatch begins automatically at release time.
            } @else {
              Actual MHE asset registration number is allocated atomically when an eligible factory operator accepts.
            }
          </div>

          <button
            type="submit"
            class="btn btn-primary submit-btn"
            [disabled]="submitting() || loadingCatalog() || !store.isProvisioned() || (bookingType() === 'SCHEDULED' && scheduledAvailability() !== null && !scheduledAvailability()!.canSchedule)">
            @if (submitting()) {
              <span>Submitting Request...</span>
            } @else if (bookingType() === 'SCHEDULED') {
              <span>Schedule MHE Booking</span>
            } @else {
              <span>Book Now</span>
            }
          </button>
        </section>
      </form>
    </div>
  `,
  styles: [`
    .booking-shell {
      max-width: 780px;
      margin: 0 auto;
    }

    .booking-panel {
      padding: 22px;
      display: flex;
      flex-direction: column;
      gap: 16px;
    }

    .panel-head {
      border-bottom: 1px solid var(--border-hairline);
      padding-bottom: 14px;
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

    .form-section {
      display: flex;
      flex-direction: column;
      gap: 14px;
    }

    .section-title {
      margin: 0;
      font-size: 17px;
      font-weight: 700;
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

    @media (min-width: 600px) {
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
      min-height: 44px;
      padding: 8px 12px;
      border-radius: var(--radius-sm);
      border: 1px solid var(--border-strong);
      font-size: 14px;
      color: var(--ink-primary);
      background: var(--bg-surface);

      &.is-invalid {
        border-color: var(--status-danger);
      }
    }

    .select-input {
      cursor: pointer;
    }

    .segmented {
      display: grid;
      grid-template-columns: 1fr 1fr;
      gap: 8px;
    }

    .seg-btn {
      min-height: 44px;
      border-radius: var(--radius-sm);
      border: 1px solid var(--border-strong);
      background: var(--bg-surface);
      font-weight: 600;
      font-size: 14px;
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
      padding: 14px;
      border: 1px solid var(--border-hairline);
      border-radius: var(--radius-sm);
      background: var(--bg-muted);
    }

    .schedule-search-bar {
      display: flex;
      align-items: center;
      gap: 10px;
      flex-wrap: wrap;
    }

    .search-avail-btn {
      min-height: 38px;
      padding: 0 14px;
      font-size: 13px;
      font-weight: 600;
    }

    .search-hint {
      font-size: 12px;
      color: var(--ink-muted);
    }

    .avail-box {
      padding: 12px;
      border-radius: var(--radius-sm);
      border: 1px solid var(--border-hairline);
      background: var(--bg-surface);
      display: flex;
      flex-direction: column;
      gap: 8px;

      &.ok {
        border-color: #b7dec4;
        background: var(--status-ok-bg);
      }

      &.none {
        border-color: #f3c1bd;
        background: var(--status-danger-bg);
      }
    }

    .avail-head {
      display: flex;
      justify-content: space-between;
      align-items: center;
      gap: 8px;
      flex-wrap: wrap;
      font-size: 13px;
    }

    .avail-count {
      font-family: var(--font-mono);
      font-weight: 700;
      font-size: 12px;
    }

    .avail-summary {
      margin: 0;
      font-size: 13px;
      color: var(--ink-primary);
    }

    .vehicle-chips {
      display: flex;
      flex-wrap: wrap;
      gap: 6px;
    }

    .vehicle-chip {
      font-family: var(--font-mono);
      font-size: 12px;
      font-weight: 600;
      padding: 4px 8px;
      border-radius: 6px;
      background: var(--bg-surface);
      border: 1px solid var(--border-strong);
      color: var(--ink-primary);
    }

    .avail-footnote {
      margin: 0;
      font-size: 12px;
      color: var(--ink-secondary);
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
    }

    .state-box {
      padding: 14px;
      text-align: center;
      color: var(--ink-secondary);
      border: 1px dashed var(--border-strong);
      border-radius: var(--radius-sm);
      font-size: 14px;
    }

    .submit-btn {
      width: 100%;
      font-size: 15px;
      min-height: 46px;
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

  readonly selectedPickup = signal<BookingLocationInput | null>(null);
  readonly selectedDrop = signal<BookingLocationInput | null>(null);
  readonly selectedMheId = signal<string | null>(null);
  readonly bookingType = signal<BookingType>('IMMEDIATE');

  readonly searchingSchedule = signal<boolean>(false);
  readonly scheduledAvailability = signal<ScheduledAvailabilityResponse | null>(null);
  readonly scheduleSearchError = signal<string | null>(null);

  readonly submitted = signal<boolean>(false);
  readonly submitting = signal<boolean>(false);
  readonly submitError = signal<string | null>(null);

  readonly orderedMheTypes = computed(() => {
    const items = [...this.mheTypes()];
    return items.sort((a, b) => {
      const ia = CATEGORY_ORDER.indexOf(a.code.toUpperCase());
      const ib = CATEGORY_ORDER.indexOf(b.code.toUpperCase());
      const ra = ia >= 0 ? ia : 99;
      const rb = ib >= 0 ? ib : 99;
      if (ra !== rb) return ra - rb;
      return a.name.localeCompare(b.name);
    });
  });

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
    notes: ['']
  });

  private lastFactorySelection = '';
  private initialized = false;
  private preferredPickupName: string | null = null;
  private preferredDropName: string | null = null;
  private preferredMheName: string | null = null;

  constructor() {
    effect(() => {
      const fid = this.store.selectedFactoryId();
      if (this.initialized && fid && fid !== this.lastFactorySelection) {
        this.lastFactorySelection = fid;
        // Preserve chosen pickup/drop place names and category name; only reload vehicles/IDs for the selected factory.
        this.preferredPickupName = this.selectedPickup()?.label ?? this.preferredPickupName;
        this.preferredDropName = this.selectedDrop()?.label ?? this.preferredDropName;
        const currentMhe = this.mheTypes().find((m) => m.id === this.selectedMheId());
        this.preferredMheName = currentMhe?.name ?? this.preferredMheName;
        this.scheduledAvailability.set(null);
        this.scheduleSearchError.set(null);
        this.loadFactoryData();
      }
    });
  }

  onFactorySelect(factoryId: string): void {
    const clean = factoryId?.trim();
    if (!clean || clean === this.store.selectedFactoryId()) return;
    this.store.setSelectedFactoryId(clean);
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
      },
      error: (err) => this.submitError.set(err?.error?.detail || 'Failed to load factory context.')
    });

    this.api.getFactoryLocations().subscribe({
      next: (locs) => {
        this.locations.set(locs);
        if (this.preferredPickupName) {
          const matchedPickup = locs.find((l) => l.isPickupAllowed && l.name === this.preferredPickupName);
          if (matchedPickup) this.setPickupFromLocation(matchedPickup);
        }
        if (this.preferredDropName) {
          const matchedDrop = locs.find((l) => l.isDropAllowed && l.name === this.preferredDropName);
          if (matchedDrop) this.setDropFromLocation(matchedDrop);
        }
      },
      error: (err) => this.submitError.set(err?.error?.detail || 'Failed to load factory locations.')
    });

    this.api.getMheTypes().subscribe({
      next: (types) => {
        this.mheTypes.set(types);
        const sorted = this.orderedMheTypes();
        const preserved = this.preferredMheName
          ? sorted.find((m) => m.name === this.preferredMheName)
          : undefined;
        if (preserved) {
          this.selectedMheId.set(preserved.id);
        } else if (sorted.length > 0 && (!this.selectedMheId() || !sorted.some((m) => m.id === this.selectedMheId()))) {
          this.selectedMheId.set(sorted[0].id);
        }
        this.loadingCatalog.set(false);
        if (this.bookingType() === 'SCHEDULED' && this.form.value.scheduledStartLocal) {
          this.searchScheduledVehicles(false);
        }
      },
      error: (err) => {
        this.loadingCatalog.set(false);
        this.submitError.set(err?.error?.detail || 'Failed to load equipment categories.');
      }
    });
  }

  onMheSelect(mheId: string): void {
    this.selectedMheId.set(mheId || null);
    this.preferredMheName = this.mheTypes().find((m) => m.id === mheId)?.name ?? null;
    this.onScheduleParameterChange();
  }

  onPickupSelect(locationId: string): void {
    if (!locationId) {
      this.preferredPickupName = null;
      this.selectedPickup.set(null);
      return;
    }
    const found = this.pickupLocations().find((l) => l.id === locationId);
    if (found) {
      this.setPickupFromLocation(found);
    }
  }

  onDropSelect(locationId: string): void {
    if (!locationId) {
      this.preferredDropName = null;
      this.selectedDrop.set(null);
      return;
    }
    const found = this.dropLocations().find((l) => l.id === locationId);
    if (found) {
      this.setDropFromLocation(found);
    }
  }

  setPickupFromLocation(loc: FactoryLocation): void {
    this.preferredPickupName = loc.name;
    this.selectedPickup.set({
      factoryLocationId: loc.id,
      label: loc.name,
      latitude: loc.latitude,
      longitude: loc.longitude
    });
  }

  setDropFromLocation(loc: FactoryLocation): void {
    this.preferredDropName = loc.name;
    this.selectedDrop.set({
      factoryLocationId: loc.id,
      label: loc.name,
      latitude: loc.latitude,
      longitude: loc.longitude
    });
  }

  selectMhe(item: MheTypeSummary): void {
    this.selectedMheId.set(item.id);
    this.onScheduleParameterChange();
  }

  setBookingType(type: BookingType): void {
    this.bookingType.set(type);
    this.scheduleSearchError.set(null);
    this.scheduledAvailability.set(null);
    if (type === 'SCHEDULED' && this.form.value.scheduledStartLocal) {
      this.searchScheduledVehicles(false);
    }
  }

  onScheduleParameterChange(): void {
    if (this.bookingType() !== 'SCHEDULED') return;
    if (!this.form.value.scheduledStartLocal) {
      this.scheduledAvailability.set(null);
      return;
    }
    this.searchScheduledVehicles(false);
  }

  searchScheduledVehicles(showValidationError: boolean): void {
    this.scheduleSearchError.set(null);
    const localVal = this.form.value.scheduledStartLocal;
    if (!localVal) {
      this.scheduledAvailability.set(null);
      if (showValidationError) {
        this.scheduleSearchError.set('Select a future date and time before searching available vehicles.');
      }
      return;
    }

    const parsed = new Date(localVal);
    if (Number.isNaN(parsed.getTime()) || parsed.getTime() <= Date.now() + 60_000) {
      this.scheduledAvailability.set(null);
      if (showValidationError) {
        this.scheduleSearchError.set('Scheduled start time must be at least 1 minute in the future.');
      }
      return;
    }

    const duration = Number(this.form.value.estimatedDurationMinutes || 30);
    if (Number.isNaN(duration) || duration < 5 || duration > 480) {
      this.scheduledAvailability.set(null);
      if (showValidationError) {
        this.scheduleSearchError.set('Estimated duration must be between 5 and 480 minutes.');
      }
      return;
    }

    this.searchingSchedule.set(true);
    this.api.searchScheduledAvailability(
      parsed.toISOString(),
      duration,
      this.selectedMheId(),
      this.form.value.requiredCapacityKg || null
    ).subscribe({
      next: (res) => {
        this.searchingSchedule.set(false);
        this.scheduledAvailability.set(res);
      },
      error: (err) => {
        this.searchingSchedule.set(false);
        this.scheduledAvailability.set(null);
        this.scheduleSearchError.set(err?.error?.detail || 'Failed to search available vehicles for scheduled time.');
      }
    });
  }

  submitBooking(): void {
    this.submitted.set(true);
    this.submitError.set(null);

    const pickup = this.selectedPickup();
    const drop = this.selectedDrop();
    const mheTypeId = this.selectedMheId();

    if (!mheTypeId) {
      this.submitError.set('Select an equipment category.');
      return;
    }
    if (!pickup || !drop) {
      this.submitError.set('Select both a pickup location and a drop destination.');
      return;
    }
    if (this.sameLocationError()) {
      this.submitError.set('Pickup and drop locations must be distinct.');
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
      const avail = this.scheduledAvailability();
      if (avail && !avail.canSchedule) {
        this.submitError.set(avail.summaryMessage);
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
      requestedStationLabel: null,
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
        this.submitError.set(err?.error?.detail || err?.error?.message || 'Failed to submit booking request.');
      }
    });
  }
}
