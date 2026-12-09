import { Routes } from '@angular/router';

export const routes: Routes = [
  {
    path: '',
    loadComponent: () =>
      import('./features/driver-home/driver-home.component').then((m) => m.DriverHomeComponent)
  },
  {
    path: 'trip/:bookingId',
    loadComponent: () =>
      import('./features/active-trip/active-trip.component').then((m) => m.ActiveTripComponent)
  },
  {
    path: '**',
    redirectTo: ''
  }
];
