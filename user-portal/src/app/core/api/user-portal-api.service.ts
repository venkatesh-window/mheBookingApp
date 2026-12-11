import { HttpClient, HttpHeaders, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { FactoryContextStore } from '../auth/factory-context.store';
import {
  BookingResponse,
  CreateBookingRequest,
  DeliveryCompletionResponse,
  DriverLocationHistoryItem,
  FactoryContext,
  FactoryLocation,
  FactoryRoadSegment,
  MheTypeSummary,
  PilotFeedbackItem,
  CreatePilotFeedbackRequest,
  RouteDetails,
  ScheduledAvailabilityResponse,
  SearchingAvailableVehicle,
  TrackingSnapshot,
  UserPickupOtpResponse
} from '../models/user-portal.models';

@Injectable({ providedIn: 'root' })
export class UserPortalApiService {
  private readonly http = inject(HttpClient);
  private readonly store = inject(FactoryContextStore);

  private get baseUrl(): string {
    return this.store.apiBaseUrl();
  }

  getFactoryContext(): Observable<FactoryContext> {
    return this.http.get<FactoryContext>(`${this.baseUrl}/factory/context`);
  }

  getOpenBootstrap(factoryId?: string): Observable<{
    authRequired: boolean;
    factories: Array<{ id: string; code: string; name: string }>;
  }> {
    let params = new HttpParams();
    if (factoryId) params = params.set('factoryId', factoryId);
    return this.http.get<{
      authRequired: boolean;
      factories: Array<{ id: string; code: string; name: string }>;
    }>(`${this.baseUrl}/open/bootstrap`, { params });
  }

  getFactoryLocations(search?: string, role?: 'PICKUP' | 'DROP'): Observable<FactoryLocation[]> {
    let params = new HttpParams();
    if (search && search.trim()) params = params.set('search', search.trim());
    if (role) params = params.set('role', role);
    return this.http.get<FactoryLocation[]>(`${this.baseUrl}/factory/locations`, { params });
  }

  getFactoryRoads(): Observable<FactoryRoadSegment[]> {
    return this.http.get<FactoryRoadSegment[]>(`${this.baseUrl}/factory/roads`);
  }

  getMheTypes(): Observable<MheTypeSummary[]> {
    return this.http.get<MheTypeSummary[]>(`${this.baseUrl}/mhe/types`);
  }

  searchScheduledAvailability(
    scheduledStartAtIso: string,
    durationMinutes: number,
    mheTypeId?: string | null,
    requiredCapacityKg?: number | null
  ): Observable<ScheduledAvailabilityResponse> {
    let params = new HttpParams()
      .set('scheduledStartAt', scheduledStartAtIso)
      .set('durationMinutes', String(durationMinutes));
    if (mheTypeId) params = params.set('mheTypeId', mheTypeId);
    if (requiredCapacityKg !== null && requiredCapacityKg !== undefined && requiredCapacityKg > 0) {
      params = params.set('requiredCapacityKg', String(requiredCapacityKg));
    }
    return this.http.get<ScheduledAvailabilityResponse>(`${this.baseUrl}/mhe/availability`, { params });
  }

  createBooking(payload: CreateBookingRequest, idempotencyKey?: string): Observable<BookingResponse> {
    const key = idempotencyKey || (crypto?.randomUUID ? crypto.randomUUID() : `${Date.now()}-${Math.random()}`);
    const headers = new HttpHeaders({ 'Idempotency-Key': key });
    return this.http.post<BookingResponse>(`${this.baseUrl}/bookings`, payload, { headers });
  }

  listBookings(status?: string, page = 1, pageSize = 25): Observable<BookingResponse[]> {
    let params = new HttpParams().set('page', page).set('pageSize', pageSize);
    if (status) params = params.set('status', status);
    return this.http.get<BookingResponse[]>(`${this.baseUrl}/bookings`, { params });
  }

  getBooking(bookingId: string): Observable<BookingResponse> {
    return this.http.get<BookingResponse>(`${this.baseUrl}/bookings/${bookingId}`);
  }

  getAvailableVehicles(bookingId: string): Observable<SearchingAvailableVehicle[]> {
    return this.http.get<SearchingAvailableVehicle[]>(`${this.baseUrl}/bookings/${bookingId}/available-vehicles`);
  }

  cancelBooking(bookingId: string, reason: string): Observable<BookingResponse> {
    return this.http.post<BookingResponse>(`${this.baseUrl}/bookings/${bookingId}/cancel`, { reason });
  }

  retryBooking(bookingId: string): Observable<BookingResponse> {
    return this.http.post<BookingResponse>(`${this.baseUrl}/bookings/${bookingId}/retry`, {});
  }

  reportIssue(
    bookingId: string,
    category: 'DRIVER_LATE' | 'WRONG_ROUTE' | 'NOT_MOVING' | 'OTHER',
    description: string
  ): Observable<{ bookingId: string; status: string }> {
    return this.http.post<{ bookingId: string; status: string }>(
      `${this.baseUrl}/bookings/${bookingId}/reports`,
      { category, description }
    );
  }

  getBookingTracking(bookingId: string): Observable<TrackingSnapshot> {
    return this.http.get<TrackingSnapshot>(`${this.baseUrl}/tracking/bookings/${bookingId}/latest`);
  }

  getTrackingHistory(bookingId: string, limit = 100): Observable<DriverLocationHistoryItem[]> {
    const params = new HttpParams().set('limit', limit);
    return this.http.get<DriverLocationHistoryItem[]>(`${this.baseUrl}/tracking/bookings/${bookingId}/history`, { params });
  }

  getActiveRoute(bookingId: string): Observable<RouteDetails> {
    return this.http.get<RouteDetails>(`${this.baseUrl}/routes/bookings/${bookingId}/active`);
  }

  recalculateRoute(bookingId: string): Observable<RouteDetails> {
    return this.http.post<RouteDetails>(`${this.baseUrl}/routes/bookings/${bookingId}/recalculate`, {});
  }

  getPickupOtp(bookingId: string): Observable<UserPickupOtpResponse> {
    return this.http.get<UserPickupOtpResponse>(`${this.baseUrl}/bookings/${bookingId}/pickup-otp`);
  }

  resendPickupOtp(bookingId: string): Observable<UserPickupOtpResponse> {
    return this.http.post<UserPickupOtpResponse>(`${this.baseUrl}/bookings/${bookingId}/resend-otp`, {});
  }

  confirmDelivery(bookingId: string, confirmationNotes?: string): Observable<DeliveryCompletionResponse> {
    return this.http.post<DeliveryCompletionResponse>(
      `${this.baseUrl}/bookings/${bookingId}/confirm-delivery`,
      confirmationNotes ? { confirmationNotes } : {}
    );
  }

  submitPilotFeedback(payload: CreatePilotFeedbackRequest): Observable<PilotFeedbackItem> {
    return this.http.post<PilotFeedbackItem>(`${this.baseUrl}/feedback`, payload);
  }

  listMyPilotFeedback(page = 1, pageSize = 25): Observable<PilotFeedbackItem[]> {
    const params = new HttpParams().set('page', page).set('pageSize', pageSize);
    return this.http.get<PilotFeedbackItem[]>(`${this.baseUrl}/feedback/mine`, { params });
  }
}
