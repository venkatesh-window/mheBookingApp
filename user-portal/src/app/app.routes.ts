import { Routes } from '@angular/router';

export const routes: Routes = [
  {
    path: '',
    loadComponent: () =>
      import('./features/home-booking/home-booking.component').then((m) => m.HomeBookingComponent)
  },
  {
    path: 'bookings/:id/dispatch',
    loadComponent: () =>
      import('./features/dispatch-search/dispatch-search.component').then((m) => m.DispatchSearchComponent)
  },
  {
    path: 'bookings/:id/track',
    loadComponent: () =>
      import('./features/live-tracking/live-tracking.component').then((m) => m.LiveTrackingComponent)
  },
  {
    path: 'history',
    loadComponent: () =>
      import('./features/history/booking-history.component').then((m) => m.BookingHistoryComponent)
  },
  { path: '**', redirectTo: '' }
];
