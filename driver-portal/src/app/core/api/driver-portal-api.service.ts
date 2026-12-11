import { HttpClient, HttpHeaders } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import {
  CheckedInEquipment,
  DriverContextStore,
  OpenDriverFactorySummary,
  OpenDriverSummary,
  OpenMheAssetSummary,
  OpenMheTypeSummary
} from '../auth/driver-context.store';
import {
  AcceptBookingResponse,
  ArriveAtDestinationResponse,
  ArriveAtPickupResponse,
  BatchLocationSyncResponse,
  CompleteDeliveryRequest,
  CreatePilotFeedbackRequest,
  DeliveryCompletionResponse,
  DriverActiveBooking,
  DriverArrivalRequest,
  DriverAvailabilityStatus,
  DriverFactoryLocation,
  DriverProfile,
  DriverRoadSegment,
  IncomingBookingRequest,
  PilotFeedbackItem,
  RecordLocationRequest,
  RouteDetails,
  TrackingSnapshot,
  VerifyPickupOtpRequest,
  VerifyPickupOtpResponse
} from '../models/driver-portal.models';

@Injectable({ providedIn: 'root' })
export class DriverPortalApiService {
  private readonly http = inject(HttpClient);
  private readonly store = inject(DriverContextStore);

  private get baseUrl(): string {
    return this.store.apiBaseUrl();
  }

  getProfile(): Observable<DriverProfile> {
    return this.http.get<DriverProfile>(`${this.baseUrl}/driver/profile`);
  }

  getFactoryLocations(): Observable<DriverFactoryLocation[]> {
    return this.http.get<DriverFactoryLocation[]>(`${this.baseUrl}/factory/locations`);
  }

  getFactoryRoads(): Observable<DriverRoadSegment[]> {
    return this.http.get<DriverRoadSegment[]>(`${this.baseUrl}/factory/roads`);
  }

  getOpenBootstrap(factoryId?: string): Observable<{
    authRequired: boolean;
    factories: OpenDriverFactorySummary[];
    drivers: OpenDriverSummary[];
    mheTypes: OpenMheTypeSummary[];
    mheAssets: OpenMheAssetSummary[];
  }> {
    const query = factoryId ? `?factoryId=${encodeURIComponent(factoryId)}` : '';
    return this.http.get<{
      authRequired: boolean;
      factories: OpenDriverFactorySummary[];
      drivers: OpenDriverSummary[];
      mheTypes: OpenMheTypeSummary[];
      mheAssets: OpenMheAssetSummary[];
    }>(`${this.baseUrl}/open/bootstrap${query}`);
  }

  openDriverCheckIn(payload: {
    factoryId?: string | null;
    mheAssetId: string;
    mheTypeId?: string | null;
    latitude?: number | null;
    longitude?: number | null;
  }): Observable<CheckedInEquipment> {
    return this.http.post<CheckedInEquipment>(`${this.baseUrl}/open/driver-checkin`, payload);
  }

  updateAvailability(
    status: DriverAvailabilityStatus,
    latitude: number | null = null,
    longitude: number | null = null
  ): Observable<DriverProfile> {
    return this.http.put<DriverProfile>(`${this.baseUrl}/driver/availability`, {
      status,
      latitude,
      longitude
    });
  }

  getPendingRequests(): Observable<IncomingBookingRequest[]> {
    return this.http.get<IncomingBookingRequest[]>(`${this.baseUrl}/driver/requests/pending`);
  }

  acceptBooking(bookingId: string, idempotencyKey?: string): Observable<AcceptBookingResponse> {
    const key = idempotencyKey || (crypto?.randomUUID ? crypto.randomUUID() : `${Date.now()}-${Math.random()}`);
    const headers = new HttpHeaders({ 'Idempotency-Key': key });
    return this.http.post<AcceptBookingResponse>(`${this.baseUrl}/driver/bookings/${bookingId}/accept`, null, { headers });
  }

  rejectBooking(bookingId: string, reason: string): Observable<{ bookingId: string; status: string }> {
    return this.http.post<{ bookingId: string; status: string }>(
      `${this.baseUrl}/driver/bookings/${bookingId}/reject`,
      { reason }
    );
  }

  getBookingForTrip(bookingId: string): Observable<DriverActiveBooking> {
    return this.http.get<DriverActiveBooking>(`${this.baseUrl}/bookings/${bookingId}`);
  }

  reportIssue(
    bookingId: string,
    category: 'ROAD_BLOCKED' | 'DESTINATION_INACCESSIBLE' | 'EQUIPMENT_ISSUE' | 'SAFETY_ISSUE' | 'OTHER_DELAY',
    description: string
  ): Observable<{ bookingId: string; status: string }> {
    return this.http.post<{ bookingId: string; status: string }>(
      `${this.baseUrl}/driver/bookings/${bookingId}/reports`,
      { category, description }
    );
  }

  sendSingleGps(point: RecordLocationRequest): Observable<BatchLocationSyncResponse> {
    return this.http.post<BatchLocationSyncResponse>(`${this.baseUrl}/tracking/location`, point);
  }

  syncOfflineGpsBatch(points: RecordLocationRequest[], idempotencyKey?: string): Observable<BatchLocationSyncResponse> {
    const key = idempotencyKey || (crypto?.randomUUID ? crypto.randomUUID() : `${Date.now()}-${Math.random()}`);
    const headers = new HttpHeaders({ 'Idempotency-Key': key });
    return this.http.post<BatchLocationSyncResponse>(`${this.baseUrl}/tracking/location/batch`, { points }, { headers });
  }

  getTrackingLatest(bookingId: string): Observable<TrackingSnapshot> {
    return this.http.get<TrackingSnapshot>(`${this.baseUrl}/tracking/bookings/${bookingId}/latest`);
  }

  getActiveRoute(bookingId: string): Observable<RouteDetails> {
    return this.http.get<RouteDetails>(`${this.baseUrl}/routes/bookings/${bookingId}/active`);
  }

  calculateRoute(bookingId: string): Observable<RouteDetails> {
    return this.http.post<RouteDetails>(`${this.baseUrl}/routes/bookings/${bookingId}/calculate`, {});
  }

  recalculateRoute(bookingId: string): Observable<RouteDetails> {
    return this.http.post<RouteDetails>(`${this.baseUrl}/routes/bookings/${bookingId}/recalculate`, {});
  }

  startPickupRoute(bookingId: string): Observable<DriverActiveBooking> {
    return this.http.post<DriverActiveBooking>(`${this.baseUrl}/driver/bookings/${bookingId}/start-pickup-route`, {});
  }

  arriveAtPickup(bookingId: string, request: DriverArrivalRequest): Observable<ArriveAtPickupResponse> {
    return this.http.post<ArriveAtPickupResponse>(`${this.baseUrl}/driver/bookings/${bookingId}/arrive-pickup`, request);
  }

  verifyPickupOtp(bookingId: string, request: VerifyPickupOtpRequest): Observable<VerifyPickupOtpResponse> {
    return this.http.post<VerifyPickupOtpResponse>(`${this.baseUrl}/driver/bookings/${bookingId}/verify-otp`, request);
  }

  arriveAtDestination(bookingId: string, request: DriverArrivalRequest): Observable<ArriveAtDestinationResponse> {
    return this.http.post<ArriveAtDestinationResponse>(`${this.baseUrl}/driver/bookings/${bookingId}/arrive-destination`, request);
  }

  completeDelivery(bookingId: string, request: CompleteDeliveryRequest): Observable<DeliveryCompletionResponse> {
    return this.http.post<DeliveryCompletionResponse>(`${this.baseUrl}/driver/bookings/${bookingId}/deliver`, request);
  }

  submitPilotFeedback(payload: CreatePilotFeedbackRequest): Observable<PilotFeedbackItem> {
    return this.http.post<PilotFeedbackItem>(`${this.baseUrl}/feedback`, payload);
  }
}
