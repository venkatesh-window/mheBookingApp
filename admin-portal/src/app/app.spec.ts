import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { provideRouter } from '@angular/router';
import { of, Subject } from 'rxjs';
import { AdminApiService } from './core/api/admin-api.service';
import { AdminAuthStore } from './core/auth/admin-auth.store';
import { AdminDashboardSummary, LiveOperationsMap, OperationalAlert } from './core/models/admin.models';
import { AdminSignalRService, LiveDriverTelemetryEvent } from './core/realtime/admin-signalr.service';
import { AlertsQueueComponent } from './features/alerts/alerts-queue.component';
import { DashboardOverviewComponent } from './features/dashboard/dashboard-overview.component';
import { ReportsAnalyticsComponent } from './features/reports/reports-analytics.component';
import { DispatchConfigComponent } from './features/settings/dispatch-config.component';
import { OperationsMapComponent } from './shared/components/operations-map.component';

function fakeJwtWithRole(role: string, factoryId = '11111111-1111-1111-1111-111111111111'): string {
  const json = JSON.stringify({ factoryId, contextType: 'FactoryAdmin', adminRole: role, deviceOrStationCode: 'OPS-1' });
  return `${btoa(json)}.sig`;
}

describe('Admin Portal (Phase 8)', () => {
  it('enforces AdminAuthStore RBAC capabilities per role cleanly', () => {
    localStorage.clear();
    const store = new AdminAuthStore();

    store.setProvisionedToken(fakeJwtWithRole('READ_ONLY_AUDITOR'));
    expect(store.adminRole()).toBe('READ_ONLY_AUDITOR');
    expect(store.isReadOnlyAuditor()).toBeTrue();
    expect(store.canManageOperations()).toBeFalse();
    expect(store.canManageFleetAndRoads()).toBeFalse();
    expect(store.canManageFactorySecurity()).toBeFalse();

    store.setProvisionedToken(fakeJwtWithRole('DISPATCH_OPERATOR'));
    expect(store.canManageOperations()).toBeTrue();
    expect(store.canManageFleetAndRoads()).toBeFalse();
    expect(store.canManageFactorySecurity()).toBeFalse();

    store.setProvisionedToken(fakeJwtWithRole('FLEET_MANAGER'));
    expect(store.canManageOperations()).toBeFalse();
    expect(store.canManageFleetAndRoads()).toBeTrue();

    store.setBootstrapKey('bootstrap-secret');
    expect(store.adminRole()).toBe('SUPER_ADMIN');
    expect(store.canManageFactorySecurity()).toBeTrue();
    localStorage.clear();
  });

  it('renders live KPI dashboard, SignalR alert toast, and updates live Leaflet operations map markers', () => {
    localStorage.clear();
    const factoryId = '11111111-1111-1111-1111-111111111111';
    const driverId = '22222222-2222-2222-2222-222222222222';
    const alert$ = new Subject<OperationalAlert>();
    const loc$ = new Subject<LiveDriverTelemetryEvent>();

    const summary: AdminDashboardSummary = {
      factoryId,
      factoryCode: 'CAT_P8',
      factoryName: 'Caterpillar Plant 8',
      generatedAtUtc: '2026-12-08T10:00:00Z',
      totalBookings24h: 18,
      activeBookings: 4,
      searchingBookings: 1,
      completedBookings24h: 14,
      cancelledOrFailedBookings24h: 0,
      totalMheUnits: 10,
      operationalMheUnits: 9,
      availableMheUnits: 5,
      allocatedOrInUseMheUnits: 4,
      liveFleetUtilizationPercent: 44.4,
      totalDrivers: 8,
      onlineDrivers: 6,
      onTripDrivers: 4,
      openAlertsCount: 1,
      criticalOpenAlertsCount: 0,
      acknowledgedAlertsCount: 0,
      routeDeviations24h: 1,
      averageGpsPipelineLatencyMs: 0.9
    };

    const liveMap: LiveOperationsMap = {
      factoryId,
      factoryCode: 'CAT_P8',
      factoryName: 'Caterpillar Plant 8',
      centerLatitude: 22.0,
      centerLongitude: 72.0,
      geofenceRadiusMeters: 2000,
      locations: [{ id: 'loc1', code: 'D1', name: 'Dock 1', locationType: 'DOCK', zoneName: 'Z1', latitude: 22.001, longitude: 72.0, isPickupAllowed: true, isDropAllowed: true }],
      roadNodes: [],
      roadEdges: [{ id: 'e1', edgeCode: 'E01', startNodeId: 'n1', endNodeId: 'n2', startLatitude: 22.0, startLongitude: 72.0, endLatitude: 22.002, endLongitude: 72.0, distanceMeters: 222, speedLimitMps: 4, isOneWay: false, roadStatus: 'OPEN', isRestrictedZone: false }],
      activeOperators: [{ driverId, driverCode: 'D-01', driverName: 'Op 1', availabilityStatus: 'ON_TRIP', isOnline: true, mheAssetNumber: 'MHE-101', activeBookingReference: 'CAT-1', latitude: 22.0005, longitude: 72.0, mapMatchConfidence: 0.95, processingMode: 'KALMAN_HMM_VITERBI', isGpsStale: false }],
      activeBookings: [],
      openAlerts: []
    };

    const apiSpy = jasmine.createSpyObj<AdminApiService>('AdminApiService', ['getDashboard', 'getLiveOperationsMap', 'getSystemHealth']);
    apiSpy.getDashboard.and.returnValue(of(summary));
    apiSpy.getLiveOperationsMap.and.returnValue(of(liveMap));
    apiSpy.getSystemHealth.and.returnValue(of({
      serviceStatus: 'HEALTHY',
      timestampUtc: '2026-12-08T10:00:00Z',
      uptimeSeconds: 120,
      databaseConnected: true,
      databaseProbeLatencyMs: 2.1,
      postGisAvailable: false,
      redisEnabled: false,
      totalFactories: 1,
      activeTrackingSessions: 4,
      openOperationalAlerts: 1,
      environmentName: 'Production'
    }));

    TestBed.configureTestingModule({
      imports: [DashboardOverviewComponent],
      providers: [
        provideRouter([]),
        { provide: AdminApiService, useValue: apiSpy },
        {
          provide: AdminSignalRService,
          useValue: {
            connectionState: signal<'connected'>('connected').asReadonly(),
            alertRaised$: alert$,
            driverLocationUpdated$: loc$,
            ensureConnected: () => Promise.resolve()
          }
        }
      ]
    });

    const store = TestBed.inject(AdminAuthStore);
    store.setProvisionedToken(fakeJwtWithRole('FACTORY_ADMIN', factoryId));

    const fixture: ComponentFixture<DashboardOverviewComponent> = TestBed.createComponent(DashboardOverviewComponent);
    fixture.detectChanges();

    const text = (fixture.nativeElement as HTMLElement).textContent || '';
    expect(text).toContain('Caterpillar Plant 8');
    expect(text).toContain('KALMAN_HMM_VITERBI');
    const mapComp = fixture.debugElement.query(By.directive(OperationsMapComponent)).componentInstance as OperationsMapComponent;
    expect(mapComp.mheMarkerCount).toBe(1);

    alert$.next({
      id: 'a1',
      factoryId,
      alertType: 'OTP_LOCKOUT',
      severity: 'CRITICAL',
      status: 'OPEN',
      deduplicationKey: 'OTPLOCK:1',
      title: 'OTP Lockout Detected',
      message: '5 failed attempts',
      occurrenceCount: 1,
      firstOccurredAtUtc: '2026-12-08T10:01:00Z',
      lastOccurredAtUtc: '2026-12-08T10:01:00Z'
    });
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('OTP Lockout Detected');
  });

  it('supports alert acknowledge/resolve workflow and analytics report rendering', () => {
    localStorage.clear();
    const apiSpy = jasmine.createSpyObj<AdminApiService>('AdminApiService', [
      'listAlerts', 'acknowledgeAlert', 'assignAlert', 'resolveAlert',
      'listPilotFeedback', 'reviewPilotFeedback',
      'getAnalyticsReport', 'exportAnalyticsCsv'
    ]);
    apiSpy.listPilotFeedback.and.returnValue(of([{
      id: 'fb-1',
      factoryId: '11111111-1111-1111-1111-111111111111',
      bookingReference: 'CAT-1',
      source: 'USER_PORTAL',
      category: 'GPS_ACCURACY',
      severity: 'WARNING',
      status: 'OPEN',
      reporterActorId: 'KIOSK-1',
      title: 'Corner drift near bay',
      description: 'HDOP elevated near beam',
      environmentLabel: 'Pilot',
      createdAtUtc: '2026-12-08T10:00:00Z',
      updatedAtUtc: '2026-12-08T10:00:00Z'
    }]));
    apiSpy.reviewPilotFeedback.and.returnValue(of({
      id: 'fb-1',
      factoryId: '11111111-1111-1111-1111-111111111111',
      source: 'USER_PORTAL',
      category: 'GPS_ACCURACY',
      severity: 'WARNING',
      status: 'RESOLVED',
      reporterActorId: 'KIOSK-1',
      title: 'Corner drift near bay',
      description: 'HDOP elevated near beam',
      environmentLabel: 'Pilot',
      createdAtUtc: '2026-12-08T10:00:00Z',
      updatedAtUtc: '2026-12-08T10:02:00Z'
    }));
    apiSpy.listAlerts.and.returnValue(of([{
      id: 'alert-1',
      factoryId: '11111111-1111-1111-1111-111111111111',
      alertType: 'ROUTE_DEVIATION',
      severity: 'WARNING',
      status: 'OPEN',
      deduplicationKey: 'DEV:1',
      title: 'Off-route warning',
      message: '30m off aisle',
      occurrenceCount: 2,
      firstOccurredAtUtc: '2026-12-08T10:00:00Z',
      lastOccurredAtUtc: '2026-12-08T10:01:00Z'
    }]));
    apiSpy.resolveAlert.and.returnValue(of({
      id: 'alert-1',
      factoryId: '11111111-1111-1111-1111-111111111111',
      alertType: 'ROUTE_DEVIATION',
      severity: 'WARNING',
      status: 'RESOLVED',
      deduplicationKey: 'DEV:1',
      title: 'Off-route warning',
      message: '30m off aisle',
      occurrenceCount: 2,
      firstOccurredAtUtc: '2026-12-08T10:00:00Z',
      lastOccurredAtUtc: '2026-12-08T10:01:00Z'
    }));
    apiSpy.getAnalyticsReport.and.returnValue(of({
      factoryId: '11111111-1111-1111-1111-111111111111',
      fromUtc: '2026-12-07T10:00:00Z',
      toUtc: '2026-12-08T10:00:00Z',
      utilizationFormulaDescription: 'MHE Utilization (%) = (Sum of Assigned Operating Seconds in Window) / (Operational MHE Units * Window Seconds) * 100',
      totalBookings: 20,
      completedBookings: 18,
      cancelledBookings: 1,
      driverNotFoundBookings: 1,
      completionRatePercent: 90,
      averageDispatchSearchSeconds: 18,
      averageTripDurationSeconds: 420,
      overallMheUtilizationPercent: 62.5,
      routeDeviationCount: 2,
      otpLockoutCount: 0,
      delayReportCount: 1,
      averagePipelineLatencyMs: 0.7,
      assetUtilization: [{ assetId: 'm1', assetNumber: 'CAT-FL-1', mheTypeCode: 'FL_3T', assignedOperatingSeconds: 54000, availableWindowSeconds: 86400, utilizationPercent: 62.5 }],
      driverPerformance: [{ driverId: 'd1', driverCode: 'DRV-1', displayName: 'Alice', completedTrips: 9, totalAssignedSeconds: 28000, deviationCount: 1 }]
    }));

    TestBed.configureTestingModule({
      imports: [AlertsQueueComponent, ReportsAnalyticsComponent],
      providers: [{ provide: AdminApiService, useValue: apiSpy }]
    });
    const store = TestBed.inject(AdminAuthStore);
    store.setProvisionedToken(fakeJwtWithRole('DISPATCH_OPERATOR'));

    const alertFix = TestBed.createComponent(AlertsQueueComponent);
    alertFix.detectChanges();
    expect((alertFix.nativeElement as HTMLElement).textContent).toContain('Off-route warning');
    alertFix.componentInstance.resolve('alert-1');
    expect(apiSpy.resolveAlert).toHaveBeenCalled();

    alertFix.componentInstance.sectionTab.set('PILOT_FEEDBACK');
    alertFix.detectChanges();
    expect((alertFix.nativeElement as HTMLElement).textContent).toContain('Corner drift near bay');
    alertFix.componentInstance.reviewFeedback('fb-1', 'RESOLVED');
    expect(apiSpy.reviewPilotFeedback).toHaveBeenCalled();

    const repFix = TestBed.createComponent(ReportsAnalyticsComponent);
    repFix.detectChanges();
    const repText = (repFix.nativeElement as HTMLElement).textContent || '';
    expect(repText).toContain('62.5%');
    expect(repText).toContain('CAT-FL-1');
    expect(repText).toContain('Assigned Operating Seconds in Window');
  });

  it('renders Enterprise OIDC & Integrations tab cleanly in Settings without native select tags', () => {
    const apiSpy = jasmine.createSpyObj<AdminApiService>('AdminApiService', [
      'listFactories',
      'listProvisionedContexts',
      'getIntegrationsOverview',
      'listIntegrationRuns',
      'listDeadLetters',
      'listNotificationLogs',
      'listIdentityMappings',
      'triggerIntegrationSync',
      'previewClaimMapping'
    ]);

    apiSpy.listFactories.and.returnValue(of([]));
    apiSpy.listProvisionedContexts.and.returnValue(of([]));
    apiSpy.getIntegrationsOverview.and.returnValue(of({
      environmentName: 'Development',
      authStatus: {
        oidcEnabled: true,
        preserveNoLoginPortals: true,
        providerName: 'CAT_OIDC',
        authorityConfigured: 'https://sso.cat.local',
        audienceConfigured: 'cat-mhe-api',
        jwksConfigured: true,
        roleMappings: { CAT_DISPATCH_OPERATOR: 'DISPATCH_OPERATOR' },
        factoryCodeMappings: {}
      },
      domains: [
        {
          domain: 'MAINTENANCE',
          providerMode: 'SANDBOX_MOCK',
          providerName: 'SANDBOX_MOCK_MAINTENANCE',
          isConfigured: true,
          circuitState: 'CLOSED',
          consecutiveFailures: 0,
          pendingDeadLetters: 0
        }
      ],
      totalPendingDeadLetters: 0
    }));
    apiSpy.listIntegrationRuns.and.returnValue(of([]));
    apiSpy.listDeadLetters.and.returnValue(of([]));
    apiSpy.listNotificationLogs.and.returnValue(of([]));
    apiSpy.listIdentityMappings.and.returnValue(of([]));
    apiSpy.triggerIntegrationSync.and.returnValue(of({
      id: 'run-1',
      factoryId: '11111111-1111-1111-1111-111111111111',
      domain: 'MAINTENANCE',
      providerName: 'SANDBOX_MOCK_MAINTENANCE',
      providerMode: 'SANDBOX_MOCK',
      syncMode: 'INCREMENTAL',
      status: 'SUCCEEDED',
      correlationId: 'corr-1',
      idempotencyKey: 'idemp-1',
      recordsFetched: 0,
      recordsApplied: 0,
      recordsSkippedConflict: 0,
      recordsFailed: 0,
      triggeredBy: 'OPS-1',
      startedAt: '2026-12-08T10:00:00Z'
    }));
    apiSpy.previewClaimMapping.and.returnValue(of({
      isValid: true,
      resolvedContextType: 'FACTORY_ADMIN',
      resolvedAdminRole: 'DISPATCH_OPERATOR',
      resolvedFactoryCode: 'CAT_P8',
      message: 'Valid'
    }));

    TestBed.configureTestingModule({
      imports: [DispatchConfigComponent],
      providers: [{ provide: AdminApiService, useValue: apiSpy }]
    });
    const store = TestBed.inject(AdminAuthStore);
    store.setProvisionedToken(fakeJwtWithRole('FACTORY_ADMIN'));

    const fix = TestBed.createComponent(DispatchConfigComponent);
    fix.detectChanges();
    fix.componentInstance.openIntegrations();
    fix.detectChanges();

    const el = fix.nativeElement as HTMLElement;
    expect(el.textContent).toContain('SANDBOX_MOCK_MAINTENANCE');
    expect(el.querySelectorAll('select').length).toBe(0);
    fix.componentInstance.runSync('MAINTENANCE');
    expect(apiSpy.triggerIntegrationSync).toHaveBeenCalledWith('MAINTENANCE', 'INCREMENTAL');
  });

  it('renders Phase 11 Optimization Intelligence and gated Demand Forecast tabs cleanly', () => {
    const apiSpy = jasmine.createSpyObj<AdminApiService>('AdminApiService', [
      'getAnalyticsReport',
      'listMheTypes',
      'getOperationalIntelligence',
      'getDemandForecast'
    ]);

    apiSpy.listMheTypes.and.returnValue(of([]));
    apiSpy.getAnalyticsReport.and.returnValue(of({
      factoryId: '11111111-1111-1111-1111-111111111111',
      fromUtc: '2026-12-07T10:00:00Z',
      toUtc: '2026-12-08T10:00:00Z',
      utilizationFormulaDescription: 'Util formula',
      totalBookings: 5,
      completedBookings: 4,
      cancelledBookings: 0,
      driverNotFoundBookings: 1,
      completionRatePercent: 80,
      averageDispatchSearchSeconds: 12,
      averageTripDurationSeconds: 300,
      overallMheUtilizationPercent: 45,
      routeDeviationCount: 1,
      otpLockoutCount: 0,
      delayReportCount: 0,
      assetUtilization: [],
      driverPerformance: []
    }));
    apiSpy.getOperationalIntelligence.and.returnValue(of({
      factoryId: '11111111-1111-1111-1111-111111111111',
      fromUtc: '2026-12-07T10:00:00Z',
      toUtc: '2026-12-08T10:00:00Z',
      utilizationFormula: 'Merged Formula',
      utilization: {
        totalAssets: 2,
        operationalAssets: 2,
        windowSeconds: 86400,
        totalAssignedEnRouteSeconds: 3000,
        totalOperatingLoadedSeconds: 6000,
        totalIdleAvailableSeconds: 77400,
        totalMaintenanceUnavailableSeconds: 0,
        fleetUtilizationPercent: 10.4,
        peakUtilizationHours: [],
        underutilizedAssets: [],
        assetDetails: []
      },
      driverWorkload: { activeDrivers: 2, workloadBalanceCv: 0.12, balanceClassification: 'BALANCED', drivers: [] },
      demandPatterns: { peakDemandHourUtc: 10, peakHourCount: 3, averageScheduledLeadMinutes: 15, hourlyDemand: [], dayOfWeekDemand: [], topZones: [], categoryBreakdown: [] },
      dispatchEfficiency: { totalBookingsConsidered: 5, cancelledBookingsExcluded: 1, avgDispatchLatencySeconds: 11, p95DispatchLatencySeconds: 20, attempt1AcceptedCount: 3, attempt2PlusAcceptedCount: 1, attempt2PlusRatePercent: 25, noDriverFoundCount: 1, noDriverFoundRatePercent: 20, offerAcceptanceRatePercent: 80, advisories: [] },
      routeAnalytics: { analyzedTrips: 4, excludedTripsInsufficientGps: 1, excludedLowQualityGpsSamples: 2, plannedTotalDistanceMeters: 500, actualCleanDistanceMeters: 525, distanceVariancePercent: 5, deviationHotspots: [], topVarianceTrips: [] },
      recommendations: [{ recommendationCode: 'STAFFING_PEAK_GAP', severity: 'WARNING', category: 'DISPATCH', title: 'Peak Staffing Advisory', rationale: 'NDF 20%', evidenceFormula: '1/5=20%', suggestedAction: 'Stagger shifts' }],
      dataQuality: { cancelledBookingsExcluded: 1, incompleteTimestampBookingsExcluded: 0, corruptAccuracyGpsExcluded: 2, lowConfidenceMapMatchExcluded: 0, teleportGpsSegmentsExcluded: 0, totalCleanGpsSamplesAnalyzed: 40, notes: ['Excluded 1 cancelled booking'] }
    }));
    apiSpy.getDemandForecast.and.returnValue(of({
      factoryId: '11111111-1111-1111-1111-111111111111',
      historyDays: 30,
      totalHistoricalBookings: 3,
      activeDayBuckets: 1,
      status: 'INSUFFICIENT_HISTORICAL_DATA',
      statusReason: 'Requires at least 7 distinct days',
      trainBuckets: 0,
      holdoutBuckets: 0,
      baselineModelName: 'NaiveTrailingMeanBaseline',
      seasonalModelName: 'SeasonalHourlyMovingAverage',
      forecastHorizonHours: 24,
      forecast: []
    }));

    TestBed.configureTestingModule({
      imports: [ReportsAnalyticsComponent],
      providers: [{ provide: AdminApiService, useValue: apiSpy }]
    });
    const store = TestBed.inject(AdminAuthStore);
    store.setProvisionedToken(fakeJwtWithRole('DISPATCH_OPERATOR'));

    const fix = TestBed.createComponent(ReportsAnalyticsComponent);
    fix.detectChanges();
    fix.componentInstance.openIntelligence();
    fix.detectChanges();
    expect((fix.nativeElement as HTMLElement).textContent).toContain('Peak Staffing Advisory');
    expect((fix.nativeElement as HTMLElement).textContent).toContain('BALANCED');

    fix.componentInstance.openForecast();
    fix.detectChanges();
    expect((fix.nativeElement as HTMLElement).textContent).toContain('INSUFFICIENT_HISTORICAL_DATA');
    expect((fix.nativeElement as HTMLElement).querySelectorAll('select').length).toBe(0);
  });
});
