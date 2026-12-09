import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { AdminAuthStore } from '../auth/admin-auth.store';
import {
  AdminDashboardSummary,
  AdminDriver,
  AdminFactory,
  AdminMheAsset,
  AdminMheType,
  AnalyticsReport,
  AuditLogEntry,
  ClaimMappingPreviewResult,
  DemandForecastReport,
  EnterpriseIntegrationsOverview,
  ExternalIdentityMapping,
  FactoryDatasetValidationReport,
  FactoryDispatchConfig,
  FactoryLocation,
  IntegrationDeadLetter,
  IntegrationSyncRun,
  LiveOperationsMap,
  LiveOperationsRoadEdge,
  LiveOperationsRoadNode,
  NotificationDeliveryLog,
  OperationalAlert,
  OperationalIntelligenceReport,
  PilotFeedbackItem,
  ProvisionedContextSummary,
  RoadNetworkValidation,
  SystemHealthMetrics
} from '../models/admin.models';

@Injectable({ providedIn: 'root' })
export class AdminApiService {
  private readonly http = inject(HttpClient);
  private readonly store = inject(AdminAuthStore);

  private get baseUrl(): string {
    return this.store.apiBaseUrl();
  }

  private get rootUrl(): string {
    return this.store.apiBaseUrl();
  }

  private apiUrl(path: string): string {
    return `${this.store.apiBaseUrl()}${path}`;
  }

  private factoryParams(extra: Record<string, string | number | undefined | null> = {}): HttpParams {
    let params = new HttpParams();
    if (this.store.isBootstrapSuperAdmin() && this.store.activeFactoryId()) {
      params = params.set('factoryId', this.store.activeFactoryId()!);
    }
    for (const [k, v] of Object.entries(extra)) {
      if (v !== undefined && v !== null && `${v}` !== '') {
        params = params.set(k, String(v));
      }
    }
    return params;
  }

  getDashboard(): Observable<AdminDashboardSummary> {
    return this.http.get<AdminDashboardSummary>(this.apiUrl('/admin/dashboard'), { params: this.factoryParams() });
  }

  getLiveOperationsMap(): Observable<LiveOperationsMap> {
    return this.http.get<LiveOperationsMap>(this.apiUrl('/admin/operations/live'), { params: this.factoryParams() });
  }

  getSystemHealth(): Observable<SystemHealthMetrics> {
    return this.http.get<SystemHealthMetrics>(this.apiUrl('/admin/system/health-metrics'));
  }

  listAlerts(filters?: { status?: string; severity?: string; alertType?: string; page?: number; pageSize?: number }): Observable<OperationalAlert[]> {
    return this.http.get<OperationalAlert[]>(this.apiUrl('/admin/alerts'), {
      params: this.factoryParams(filters ?? {})
    });
  }

  acknowledgeAlert(alertId: string, notes?: string): Observable<OperationalAlert> {
    return this.http.post<OperationalAlert>(this.apiUrl(`/admin/alerts/${alertId}/acknowledge`), notes ? { notes } : {}, {
      params: this.factoryParams()
    });
  }

  assignAlert(alertId: string, assignedOperator: string, notes?: string): Observable<OperationalAlert> {
    return this.http.post<OperationalAlert>(this.apiUrl(`/admin/alerts/${alertId}/assign`), { assignedOperator, notes }, {
      params: this.factoryParams()
    });
  }

  resolveAlert(alertId: string, notes?: string): Observable<OperationalAlert> {
    return this.http.post<OperationalAlert>(this.apiUrl(`/admin/alerts/${alertId}/resolve`), notes ? { notes } : {}, {
      params: this.factoryParams()
    });
  }

  getAnalyticsReport(fromUtc?: string, toUtc?: string): Observable<AnalyticsReport> {
    return this.http.get<AnalyticsReport>(this.apiUrl('/admin/reports/analytics'), {
      params: this.factoryParams({ fromUtc, toUtc })
    });
  }

  exportAnalyticsCsv(fromUtc?: string, toUtc?: string): Observable<Blob> {
    return this.http.get(this.apiUrl('/admin/reports/export.csv'), {
      params: this.factoryParams({ fromUtc, toUtc }),
      responseType: 'blob'
    });
  }

  getOperationalIntelligence(fromUtc?: string, toUtc?: string, mheTypeId?: string): Observable<OperationalIntelligenceReport> {
    return this.http.get<OperationalIntelligenceReport>(this.apiUrl('/admin/analytics/intelligence'), {
      params: this.factoryParams({ fromUtc, toUtc, mheTypeId })
    });
  }

  getDemandForecast(historyDays = 30, horizonHours = 24): Observable<DemandForecastReport> {
    return this.http.get<DemandForecastReport>(this.apiUrl('/admin/analytics/forecast'), {
      params: this.factoryParams({ historyDays, horizonHours })
    });
  }

  applyDispatchAdvisory(payload: {
    advisoryId: string;
    initialRadiusMeters: number;
    expansionIntervalSeconds: number;
    notes?: string;
  }): Observable<FactoryDispatchConfig> {
    return this.http.post<FactoryDispatchConfig>(this.apiUrl('/admin/analytics/dispatch-advisories/apply'), payload, {
      params: this.factoryParams()
    });
  }

  getAuditLogs(filters?: { action?: string; actorType?: string; outcome?: string; page?: number; pageSize?: number }): Observable<AuditLogEntry[]> {
    return this.http.get<AuditLogEntry[]>(this.apiUrl('/admin/audit-logs'), {
      params: this.factoryParams(filters ?? {})
    });
  }

  listFactories(): Observable<AdminFactory[]> {
    const fId = this.store.isBootstrapSuperAdmin() ? undefined : this.store.activeFactoryId();
    let params = new HttpParams();
    if (fId) params = params.set('factoryId', fId);
    return this.http.get<AdminFactory[]>(this.apiUrl('/admin/factories'), { params });
  }

  createFactory(payload: {
    code: string;
    name: string;
    timezone: string;
    centerLatitude: number;
    centerLongitude: number;
    geofenceRadiusMeters: number;
  }): Observable<AdminFactory> {
    return this.http.post<AdminFactory>(this.apiUrl('/admin/factories'), payload);
  }

  updateFactory(factoryId: string, payload: {
    name: string;
    timezone: string;
    centerLatitude: number;
    centerLongitude: number;
    geofenceRadiusMeters: number;
    isActive: boolean;
  }): Observable<AdminFactory> {
    return this.http.put<AdminFactory>(this.apiUrl(`/admin/factories/${factoryId}`), payload);
  }

  updateDispatchConfig(factoryId: string, config: FactoryDispatchConfig): Observable<FactoryDispatchConfig> {
    return this.http.put<FactoryDispatchConfig>(this.apiUrl(`/admin/factories/${factoryId}/dispatch-config`), config);
  }

  listMheTypes(): Observable<AdminMheType[]> {
    return this.http.get<AdminMheType[]>(this.apiUrl('/admin/mhe/types'), { params: this.factoryParams() });
  }

  createMheType(payload: {
    code: string;
    name: string;
    description: string;
    minCapacityKg: number;
    maxCapacityKg: number;
    defaultSpeedMps: number;
  }): Observable<AdminMheType> {
    return this.http.post<AdminMheType>(this.apiUrl('/admin/mhe/types'), payload, { params: this.factoryParams() });
  }

  listMheAssets(): Observable<AdminMheAsset[]> {
    return this.http.get<AdminMheAsset[]>(this.apiUrl('/admin/mhe/assets'), { params: this.factoryParams() });
  }

  createMheAsset(payload: { mheTypeId: string; assetNumber: string; capacityKg: number }): Observable<AdminMheAsset> {
    return this.http.post<AdminMheAsset>(this.apiUrl('/admin/mhe/assets'), payload, { params: this.factoryParams() });
  }

  updateMheAssetStatus(assetId: string, operationalStatus: string): Observable<AdminMheAsset> {
    return this.http.patch<AdminMheAsset>(
      this.apiUrl(`/admin/mhe/assets/${assetId}/status`),
      { operationalStatus },
      { params: this.factoryParams() }
    );
  }

  listDrivers(): Observable<AdminDriver[]> {
    return this.http.get<AdminDriver[]>(this.apiUrl('/admin/drivers'), { params: this.factoryParams() });
  }

  createDriver(payload: { driverCode: string; displayName: string; badgeNumber: string }): Observable<AdminDriver> {
    return this.http.post<AdminDriver>(this.apiUrl('/admin/drivers'), payload, { params: this.factoryParams() });
  }

  addDriverQualification(driverId: string, payload: { mheTypeId: string; certificationCode: string }): Observable<AdminDriver> {
    return this.http.post<AdminDriver>(this.apiUrl(`/admin/drivers/${driverId}/qualifications`), payload, {
      params: this.factoryParams()
    });
  }

  listLocations(): Observable<FactoryLocation[]> {
    return this.http.get<FactoryLocation[]>(this.apiUrl('/admin/locations'), { params: this.factoryParams() });
  }

  createLocation(payload: {
    code: string;
    name: string;
    locationType: string;
    zoneName: string;
    latitude: number;
    longitude: number;
    isPickupAllowed: boolean;
    isDropAllowed: boolean;
  }): Observable<FactoryLocation> {
    return this.http.post<FactoryLocation>(this.apiUrl('/admin/locations'), payload, { params: this.factoryParams() });
  }

  getRoadNetwork(): Observable<{ factoryId: string; nodes: LiveOperationsRoadNode[]; edges: LiveOperationsRoadEdge[] }> {
    return this.http.get<{ factoryId: string; nodes: LiveOperationsRoadNode[]; edges: LiveOperationsRoadEdge[] }>(
      this.apiUrl('/admin/road-network'),
      { params: this.factoryParams() }
    );
  }

  createRoadNode(payload: {
    nodeCode: string;
    name: string;
    nodeType: string;
    latitude: number;
    longitude: number;
    isRestrictedZone: boolean;
  }): Observable<LiveOperationsRoadNode> {
    return this.http.post<LiveOperationsRoadNode>(this.apiUrl('/admin/road-nodes'), payload, { params: this.factoryParams() });
  }

  createRoadEdge(payload: {
    startNodeId: string;
    endNodeId: string;
    edgeCode: string;
    speedLimitMps: number;
    roadType: string;
    isOneWay: boolean;
    roadStatus: string;
  }): Observable<LiveOperationsRoadEdge> {
    return this.http.post<LiveOperationsRoadEdge>(this.apiUrl('/admin/road-edges'), payload, { params: this.factoryParams() });
  }

  updateRoadEdgeStatus(edgeId: string, roadStatus: string): Observable<{ edgeId: string; roadStatus: string }> {
    return this.http.patch<{ edgeId: string; roadStatus: string }>(
      this.apiUrl(`/admin/road-edges/${edgeId}/status`),
      { roadStatus },
      { params: this.factoryParams() }
    );
  }

  validateRoadNetwork(): Observable<RoadNetworkValidation> {
    return this.http.get<RoadNetworkValidation>(this.apiUrl('/admin/road-network/validate'), { params: this.factoryParams() });
  }

  listProvisionedContexts(): Observable<ProvisionedContextSummary[]> {
    return this.http.get<ProvisionedContextSummary[]>(this.apiUrl('/admin/provisioning/contexts'), { params: this.factoryParams() });
  }

  provisionContext(payload: {
    factoryId: string;
    contextType: string;
    driverId?: string | null;
    deviceOrStationCode: string;
    expiresInHours?: number;
    adminRole?: string | null;
  }): Observable<{ provisionedContextId: string; token: string; contextType: string; adminRole?: string | null }> {
    return this.http.post<{ provisionedContextId: string; token: string; contextType: string; adminRole?: string | null }>(
      this.apiUrl('/admin/provisioning/contexts'),
      payload
    );
  }

  revokeContext(contextId: string): Observable<void> {
    return this.http.delete<void>(this.apiUrl(`/admin/provisioning/contexts/${contextId}`), {
      params: this.factoryParams()
    });
  }

  getDatasetValidationReport(): Observable<FactoryDatasetValidationReport> {
    return this.http.get<FactoryDatasetValidationReport>(this.apiUrl('/admin/validation/dataset-report'), {
      params: this.factoryParams()
    });
  }

  listPilotFeedback(filters?: { status?: string; category?: string; page?: number; pageSize?: number }): Observable<PilotFeedbackItem[]> {
    return this.http.get<PilotFeedbackItem[]>(this.apiUrl('/admin/pilot/feedback'), {
      params: this.factoryParams(filters ?? {})
    });
  }

  reviewPilotFeedback(feedbackId: string, status: string, resolutionNotes?: string): Observable<PilotFeedbackItem> {
    return this.http.patch<PilotFeedbackItem>(
      this.apiUrl(`/admin/pilot/feedback/${feedbackId}`),
      { status, resolutionNotes },
      { params: this.factoryParams() }
    );
  }

  getIntegrationsOverview(): Observable<EnterpriseIntegrationsOverview> {
    return this.http.get<EnterpriseIntegrationsOverview>(this.apiUrl('/admin/integrations/overview'), {
      params: this.factoryParams()
    });
  }

  triggerIntegrationSync(domain: string, syncMode = 'INCREMENTAL'): Observable<IntegrationSyncRun> {
    return this.http.post<IntegrationSyncRun>(
      this.apiUrl(`/admin/integrations/${domain}/sync`),
      { syncMode },
      { params: this.factoryParams() }
    );
  }

  listIntegrationRuns(domain?: string, take = 20): Observable<IntegrationSyncRun[]> {
    return this.http.get<IntegrationSyncRun[]>(this.apiUrl('/admin/integrations/runs'), {
      params: this.factoryParams({ domain, take })
    });
  }

  listDeadLetters(status?: string, take = 30): Observable<IntegrationDeadLetter[]> {
    return this.http.get<IntegrationDeadLetter[]>(this.apiUrl('/admin/integrations/dead-letters'), {
      params: this.factoryParams({ status, take })
    });
  }

  retryDeadLetter(deadLetterId: string): Observable<IntegrationDeadLetter> {
    return this.http.post<IntegrationDeadLetter>(
      this.apiUrl(`/admin/integrations/dead-letters/${deadLetterId}/retry`),
      {},
      { params: this.factoryParams() }
    );
  }

  listNotificationLogs(take = 25): Observable<NotificationDeliveryLog[]> {
    return this.http.get<NotificationDeliveryLog[]>(this.apiUrl('/admin/integrations/notifications'), {
      params: this.factoryParams({ take })
    });
  }

  listIdentityMappings(take = 25): Observable<ExternalIdentityMapping[]> {
    return this.http.get<ExternalIdentityMapping[]>(this.apiUrl('/admin/integrations/identity-mappings'), {
      params: this.factoryParams({ take })
    });
  }

  previewClaimMapping(payload: { externalRole: string; externalPlantCode: string; driverCode?: string | null }): Observable<ClaimMappingPreviewResult> {
    return this.http.post<ClaimMappingPreviewResult>(this.apiUrl('/admin/integrations/identity/preview-mapping'), payload, {
      params: this.factoryParams()
    });
  }
}
