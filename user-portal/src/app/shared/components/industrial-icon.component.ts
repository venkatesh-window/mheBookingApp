import { Component, Input } from '@angular/core';

@Component({
  selector: 'app-icon',
  standalone: true,
  template: `
    <svg
      [attr.width]="size"
      [attr.height]="size"
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      stroke-width="1.9"
      stroke-linecap="round"
      stroke-linejoin="round"
      aria-hidden="true">
      @switch (name) {
        @case ('forklift') {
          <path d="M12 12H5a2 2 0 0 0-2 2v4h10v-4a2 2 0 0 0-1-2Z" />
          <path d="M5 12V6h4l3 6" />
          <path d="M16 4v14" />
          <path d="M16 15h5" />
          <circle cx="6" cy="18" r="2" />
          <circle cx="12" cy="18" r="2" />
        }
        @case ('reach-truck') {
          <rect x="3" y="10" width="9" height="8" rx="1" />
          <path d="M15 3v15" />
          <path d="M15 8h6" />
          <path d="M15 14h6" />
          <circle cx="6" cy="19" r="1.8" />
          <circle cx="11" cy="19" r="1.8" />
        }
        @case ('pallet-truck') {
          <path d="M5 6h3v11H5z" />
          <path d="M8 15h12" />
          <path d="M8 11h7" />
          <circle cx="6.5" cy="19" r="1.8" />
          <circle cx="18" cy="17.5" r="1.5" />
        }
        @case ('tow-tractor') {
          <rect x="3" y="9" width="13" height="7" rx="1.5" />
          <path d="M7 9V6h5l2 3" />
          <path d="M16 13h5" />
          <circle cx="6.5" cy="18" r="2" />
          <circle cx="13.5" cy="18" r="2" />
        }
        @case ('map-pin') {
          <path d="M20 10c0 6-8 12-8 12s-8-6-8-12a8 8 0 0 1 16 0Z" />
          <circle cx="12" cy="10" r="3" />
        }
        @case ('radar') {
          <path d="M12 12v-8" />
          <circle cx="12" cy="12" r="9" />
          <circle cx="12" cy="12" r="5" />
          <circle cx="12" cy="12" r="1.5" />
        }
        @case ('shield-check') {
          <path d="M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10z" />
          <path d="m9 12 2 2 4-4" />
        }
        @case ('alert') {
          <path d="m21.73 18-8-14a2 2 0 0 0-3.48 0l-8 14A2 2 0 0 0 4 21h16a2 2 0 0 0 1.73-3Z" />
          <path d="M12 9v4" />
          <path d="M12 17h.01" />
        }
        @case ('wifi') {
          <path d="M5 12.55a11 11 0 0 1 14.08 0" />
          <path d="M1.42 9a16 16 0 0 1 21.16 0" />
          <path d="M8.53 16.11a6 6 0 0 1 6.95 0" />
          <path d="M12 20h.01" />
        }
        @case ('wifi-off') {
          <path d="M2 2 22 22" />
          <path d="M8.5 16.5a5 5 0 0 1 7 0" />
          <path d="M2 8.82a15 15 0 0 1 4.17-2.65" />
          <path d="M10.66 5c4.01-.36 8.14.9 11.34 3.76" />
          <path d="M12 20h.01" />
        }
        @case ('clock') {
          <circle cx="12" cy="12" r="10" />
          <polyline points="12 6 12 12 16 14" />
        }
        @case ('chevron-down') {
          <path d="m6 9 6 6 6-6" />
        }
        @case ('check-circle') {
          <path d="M22 11.08V12a10 10 0 1 1-5.93-9.14" />
          <polyline points="22 4 12 14.01 9 11.01" />
        }
        @case ('x-circle') {
          <circle cx="12" cy="12" r="10" />
          <path d="m15 9-6 6" />
          <path d="m9 9 6 6" />
        }
        @default {
          <polygon points="3 11 22 2 13 21 11 13 3 11" />
        }
      }
    </svg>
  `,
  styles: [`
    :host {
      display: inline-flex;
      align-items: center;
      justify-content: center;
      flex-shrink: 0;
    }
  `]
})
export class IndustrialIconComponent {
  @Input({ required: true }) name!: string;
  @Input() size = 18;
}
