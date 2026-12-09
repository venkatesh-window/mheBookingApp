import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { DriverContextStore } from '../auth/driver-context.store';
import { RecordLocationRequest } from '../models/driver-portal.models';
import { OfflineGpsQueueService } from './offline-gps-queue.service';

describe('OfflineGpsQueueService', () => {
  let service: OfflineGpsQueueService;
  let httpMock: HttpTestingController;
  let store: DriverContextStore;

  beforeEach(async () => {
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()]
    });

    store = TestBed.inject(DriverContextStore);
    store.setProvisionedToken('signed-driver-token');
    httpMock = TestBed.inject(HttpTestingController);
    service = TestBed.inject(OfflineGpsQueueService);
    await service.clearAll();
  });

  afterEach(async () => {
    httpMock.verify();
    await service.clearAll();
    localStorage.clear();
  });

  it('buffers GPS points in IndexedDB when API upload fails and sorts chronologically', async () => {
    const pLate: RecordLocationRequest = {
      pointId: 'pt-2',
      bookingId: '11111111-1111-1111-1111-111111111111',
      latitude: 40.6937,
      longitude: -89.5891,
      accuracyMeters: 4,
      speedMps: 2,
      headingDeg: 90,
      clientTimestampUtc: '2026-12-08T10:00:05.000Z'
    };

    const pEarly: RecordLocationRequest = {
      ...pLate,
      pointId: 'pt-1',
      latitude: 40.6936,
      clientTimestampUtc: '2026-12-08T10:00:01.000Z'
    };

    const sendPromiseLate = service.sendOrBufferGps(pLate);
    const req1 = httpMock.expectOne((r) => r.url.endsWith('/tracking/location'));
    req1.error(new ProgressEvent('network'));
    expect((await sendPromiseLate).buffered).toBeTrue();

    const sendPromiseEarly = service.sendOrBufferGps(pEarly);
    const req2 = httpMock.expectOne((r) => r.url.endsWith('/tracking/location'));
    req2.error(new ProgressEvent('network'));
    expect((await sendPromiseEarly).buffered).toBeTrue();

    const queued = await service.getAllQueuedSorted();
    expect(queued.map((q) => q.pointId)).toEqual(['pt-1', 'pt-2']);
    expect(service.bufferedCount()).toBe(2);
  });

  it('flushes queued IndexedDB GPS points via batch endpoint and empties queue', async () => {
    await service.enqueuePoint({
      pointId: 'batch-pt-1',
      bookingId: null,
      latitude: 40.6936,
      longitude: -89.589,
      accuracyMeters: 5,
      speedMps: 0,
      headingDeg: 0,
      clientTimestampUtc: '2026-12-08T10:01:00.000Z'
    });

    const flushPromise = service.flushPendingQueue();
    await new Promise((r) => setTimeout(r, 20));

    const batchReq = httpMock.expectOne((r) => r.url.endsWith('/tracking/location/batch'));
    expect(batchReq.request.method).toBe('POST');
    expect(batchReq.request.headers.get('Idempotency-Key')).toBeTruthy();
    expect(batchReq.request.body.points.length).toBe(1);

    batchReq.flush({
      acceptedCount: 1,
      duplicateCount: 0,
      rejectedCount: 0,
      latestAcceptedTimestampUtc: '2026-12-08T10:01:00.000Z'
    });

    const result = await flushPromise;
    expect(result?.acceptedCount).toBe(1);
    expect(service.bufferedCount()).toBe(0);
  });
});
