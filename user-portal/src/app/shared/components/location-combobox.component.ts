import {
  Component,
  ElementRef,
  EventEmitter,
  HostListener,
  Input,
  Output,
  computed,
  inject,
  signal
} from '@angular/core';
import { FactoryLocation } from '../../core/models/user-portal.models';
import { IndustrialIconComponent } from './industrial-icon.component';

@Component({
  selector: 'app-location-combobox',
  standalone: true,
  imports: [IndustrialIconComponent],
  template: `
    <div class="combo-wrap">
      <label class="combo-label" [attr.for]="inputId">{{ label }}</label>
      <div class="combo-control">
        <button
          type="button"
          class="combo-trigger"
          [id]="inputId"
          role="combobox"
          aria-haspopup="listbox"
          [attr.aria-expanded]="open()"
          [attr.aria-controls]="listboxId"
          [attr.aria-activedescendant]="activeOptionId()"
          [class.is-invalid]="invalid"
          (click)="toggleOpen()"
          (keydown)="onTriggerKeydown($event)">
          <span class="combo-value">
            <app-icon name="map-pin" [size]="16" />
            @if (selectedLocation(); as loc) {
              <span class="value-main">{{ loc.name }}</span>
              <span class="value-meta">{{ loc.code }} / {{ loc.zoneName }}</span>
            } @else {
              <span class="value-placeholder">{{ placeholder }}</span>
            }
          </span>
          <app-icon name="chevron-down" [size]="16" />
        </button>

        @if (open()) {
          <div class="combo-popover">
            <div class="combo-search-box">
              <input
                type="text"
                class="combo-search-input"
                [value]="query()"
                (input)="onSearchInput($event)"
                (keydown)="onSearchKeydown($event)"
                placeholder="Search station name, code, or zone..."
                aria-label="Filter factory locations"
                autofocus />
            </div>
            <ul class="combo-listbox" [id]="listboxId" role="listbox" [attr.aria-label]="label">
              @if (filteredLocations().length === 0) {
                <li class="combo-empty" role="option" aria-disabled="true">
                  No matching factory locations imported
                </li>
              } @else {
                @for (loc of filteredLocations(); track loc.id; let idx = $index) {
                  <li
                    role="option"
                    [id]="optionDomId(idx)"
                    class="combo-option"
                    [class.is-selected]="loc.id === selectedId"
                    [class.is-active]="idx === activeIndex()"
                    [attr.aria-selected]="loc.id === selectedId"
                    (click)="selectLocation(loc)"
                    (mouseenter)="activeIndex.set(idx)">
                    <div class="opt-top">
                      <span class="opt-name">{{ loc.name }}</span>
                      <span class="opt-code">{{ loc.code }}</span>
                    </div>
                    <div class="opt-sub">{{ loc.zoneName }} / {{ loc.locationType }}</div>
                  </li>
                }
              }
            </ul>
          </div>
        }
      </div>
    </div>
  `,
  styles: [`
    .combo-wrap {
      display: flex;
      flex-direction: column;
      gap: 6px;
      position: relative;
    }

    .combo-label {
      font-size: 13px;
      font-weight: 700;
      color: var(--ink-primary);
      text-transform: uppercase;
      letter-spacing: 0.04em;
    }

    .combo-control {
      position: relative;
    }

    .combo-trigger {
      width: 100%;
      min-height: 46px;
      padding: 8px 12px;
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 10px;
      background: var(--bg-surface);
      border: 1px solid var(--border-strong);
      border-radius: var(--radius-sm);
      color: var(--ink-primary);
      cursor: pointer;
      text-align: left;
      transition: border-color 150ms ease, background-color 150ms ease;

      &:hover {
        border-color: var(--ink-primary);
        background: #fafbfc;
      }

      &.is-invalid {
        border-color: var(--status-danger);
      }
    }

    .combo-value {
      display: flex;
      align-items: center;
      gap: 8px;
      min-width: 0;
      flex-wrap: wrap;
    }

    .value-main {
      font-weight: 600;
      font-size: 14px;
    }

    .value-meta {
      font-family: var(--font-mono);
      font-size: 12px;
      color: var(--ink-muted);
    }

    .value-placeholder {
      color: var(--ink-muted);
      font-size: 14px;
    }

    .combo-popover {
      position: absolute;
      z-index: 900;
      top: calc(100% + 4px);
      left: 0;
      right: 0;
      background: var(--bg-surface);
      border: 1px solid var(--border-strong);
      border-radius: var(--radius-sm);
      box-shadow: 0 10px 28px rgba(17, 22, 28, 0.14);
      overflow: hidden;
    }

    .combo-search-box {
      padding: 8px;
      border-bottom: 1px solid var(--border-hairline);
      background: var(--bg-muted);
    }

    .combo-search-input {
      width: 100%;
      min-height: 36px;
      padding: 6px 10px;
      border: 1px solid var(--border-strong);
      border-radius: 4px;
      background: var(--bg-surface);
      font-size: 14px;
      color: var(--ink-primary);
    }

    .combo-listbox {
      list-style: none;
      margin: 0;
      padding: 4px;
      max-height: 240px;
      overflow-y: auto;
    }

    .combo-option {
      padding: 9px 10px;
      border-radius: 4px;
      cursor: pointer;
      display: flex;
      flex-direction: column;
      gap: 2px;

      &.is-active {
        background: var(--bg-muted);
      }

      &.is-selected {
        background: var(--accent-primary-soft);
        border: 1px solid #e2bc54;
      }
    }

    .opt-top {
      display: flex;
      justify-content: space-between;
      align-items: center;
      gap: 8px;
    }

    .opt-name {
      font-weight: 600;
      font-size: 14px;
    }

    .opt-code {
      font-family: var(--font-mono);
      font-size: 12px;
      color: var(--ink-secondary);
    }

    .opt-sub {
      font-size: 12px;
      color: var(--ink-muted);
    }

    .combo-empty {
      padding: 14px 10px;
      font-size: 13px;
      color: var(--ink-muted);
      text-align: center;
    }
  `]
})
export class LocationComboboxComponent {
  private readonly hostRef = inject(ElementRef<HTMLElement>);

  @Input({ required: true }) label!: string;
  @Input() placeholder = 'Select factory location...';
  @Input() locations: FactoryLocation[] = [];
  @Input() selectedId: string | null = null;
  @Input() invalid = false;

  @Output() locationSelected = new EventEmitter<FactoryLocation>();

  readonly inputId = `loc-combo-${Math.random().toString(36).slice(2, 8)}`;
  readonly listboxId = `${this.inputId}-list`;

  readonly open = signal(false);
  readonly query = signal('');
  readonly activeIndex = signal(0);

  readonly selectedLocation = computed(() =>
    this.locations.find((l) => l.id === this.selectedId) ?? null
  );

  readonly filteredLocations = computed(() => {
    const q = this.query().trim().toLowerCase();
    if (!q) return this.locations;
    return this.locations.filter((l) =>
      l.name.toLowerCase().includes(q)
      || l.code.toLowerCase().includes(q)
      || l.zoneName.toLowerCase().includes(q)
    );
  });

  readonly activeOptionId = computed(() =>
    this.open() && this.filteredLocations().length > 0
      ? this.optionDomId(this.activeIndex())
      : null
  );

  @HostListener('document:click', ['$event'])
  onDocumentClick(event: MouseEvent): void {
    if (!this.hostRef.nativeElement.contains(event.target as Node)) {
      this.open.set(false);
    }
  }

  toggleOpen(): void {
    const next = !this.open();
    this.open.set(next);
    if (next) {
      this.query.set('');
      const idx = this.locations.findIndex((l) => l.id === this.selectedId);
      this.activeIndex.set(idx >= 0 ? idx : 0);
    }
  }

  onSearchInput(event: Event): void {
    const value = (event.target as HTMLInputElement).value;
    this.query.set(value);
    this.activeIndex.set(0);
  }

  onTriggerKeydown(event: KeyboardEvent): void {
    if (event.key === 'ArrowDown' || event.key === 'ArrowUp' || event.key === 'Enter' || event.key === ' ') {
      event.preventDefault();
      if (!this.open()) this.toggleOpen();
    } else if (event.key === 'Escape') {
      this.open.set(false);
    }
  }

  onSearchKeydown(event: KeyboardEvent): void {
    const list = this.filteredLocations();
    if (event.key === 'ArrowDown') {
      event.preventDefault();
      if (list.length > 0) this.activeIndex.set((this.activeIndex() + 1) % list.length);
    } else if (event.key === 'ArrowUp') {
      event.preventDefault();
      if (list.length > 0) this.activeIndex.set((this.activeIndex() - 1 + list.length) % list.length);
    } else if (event.key === 'Home') {
      event.preventDefault();
      this.activeIndex.set(0);
    } else if (event.key === 'End') {
      event.preventDefault();
      if (list.length > 0) this.activeIndex.set(list.length - 1);
    } else if (event.key === 'Enter') {
      event.preventDefault();
      const target = list[this.activeIndex()];
      if (target) this.selectLocation(target);
    } else if (event.key === 'Escape') {
      event.preventDefault();
      this.open.set(false);
    }
  }

  selectLocation(loc: FactoryLocation): void {
    this.locationSelected.emit(loc);
    this.open.set(false);
  }

  optionDomId(idx: number): string {
    return `${this.listboxId}-opt-${idx}`;
  }
}
