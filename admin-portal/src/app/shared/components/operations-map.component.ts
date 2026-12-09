import { AfterViewInit, Component, ElementRef, OnChanges, OnDestroy, ViewChild, input } from '@angular/core';
import * as L from 'leaflet';
import { LiveOperationsMap } from '../../core/models/admin.models';

@Component({
  selector: 'app-operations-map',
  standalone: true,
  template: `
    <div class="ops-map-wrap">
      <div #mapHost class="ops-map-canvas" aria-label="Live factory operations map"></div>
      <div class="map-legend">
        <span>Open Aisle (Slate)</span>
        <span>Closed/Blocked (Red Dashed)</span>
        <span>Active MHE (Amber)</span>
        <span>Route (Blue)</span>
      </div>
    </div>
  `,
  styles: [`
    .ops-map-wrap { display: grid; gap: 6px; }
    .ops-map-canvas {
      width: 100%;
      height: 360px;
      border: 1px solid var(--border-strong);
      border-radius: var(--radius-md);
      background: #e5e9ef;
    }
    .map-legend {
      display: flex;
      flex-wrap: wrap;
      gap: 12px;
      font-size: 11px;
      color: var(--ink-muted);
      font-weight: 600;
    }
  `]
})
export class OperationsMapComponent implements AfterViewInit, OnChanges, OnDestroy {
  @ViewChild('mapHost', { static: true }) mapHost!: ElementRef<HTMLDivElement>;

  readonly snapshot = input<LiveOperationsMap | null>(null);

  private map: L.Map | null = null;
  private readonly staticLayer = L.layerGroup();
  private readonly routesLayer = L.layerGroup();
  private readonly mheMarkers = new Map<string, L.CircleMarker>();

  get mheMarkerCount(): number {
    return this.mheMarkers.size;
  }

  ngAfterViewInit(): void {
    const s = this.snapshot();
    this.map = L.map(this.mapHost.nativeElement, {
      center: [s?.centerLatitude ?? 22.0, s?.centerLongitude ?? 72.0],
      zoom: 16
    });

    L.tileLayer('https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png', {
      attribution: '&copy; OpenStreetMap',
      maxZoom: 19
    }).addTo(this.map);

    this.staticLayer.addTo(this.map);
    this.routesLayer.addTo(this.map);
    this.renderSnapshot();
  }

  ngOnChanges(): void {
    this.renderSnapshot();
  }

  ngOnDestroy(): void {
    this.map?.remove();
    this.map = null;
  }

  renderSnapshot(): void {
    const map = this.map;
    const snap = this.snapshot();
    if (!map || !snap) return;

    this.staticLayer.clearLayers();
    this.routesLayer.clearLayers();

    if (snap.centerLatitude && snap.centerLongitude) {
      L.circle([snap.centerLatitude, snap.centerLongitude], {
        radius: snap.geofenceRadiusMeters,
        color: '#434d59',
        weight: 1.5,
        dashArray: '6 4',
        fillColor: '#d99b00',
        fillOpacity: 0.04
      }).addTo(this.staticLayer);
    }

    for (const e of snap.roadEdges) {
      const closed = e.roadStatus !== 'OPEN';
      const maint = e.roadStatus === 'MAINTENANCE';
      L.polyline(
        [
          [e.startLatitude, e.startLongitude],
          [e.endLatitude, e.endLongitude]
        ],
        {
          color: closed ? (maint ? '#d97706' : '#b3261e') : '#475569',
          weight: closed ? 4 : 3,
          dashArray: closed ? '6 6' : undefined,
          opacity: 0.85
        }
      )
        .bindTooltip(`${e.edgeCode} (${e.roadStatus})`)
        .addTo(this.staticLayer);
    }

    for (const loc of snap.locations) {
      L.circleMarker([loc.latitude, loc.longitude], {
        radius: 5,
        color: '#11161c',
        weight: 1.5,
        fillColor: '#ffffff',
        fillOpacity: 1
      })
        .bindTooltip(`${loc.code}: ${loc.name}`)
        .addTo(this.staticLayer);
    }

    for (const bk of snap.activeBookings) {
      if (bk.activeRoute?.isAvailable && bk.activeRoute.polyline?.length >= 2) {
        L.polyline(bk.activeRoute.polyline as L.LatLngExpression[], {
          color: '#1558d6',
          weight: 4,
          opacity: 0.85
        })
          .bindTooltip(`${bk.bookingReference} (${bk.activeRoute.legType})`)
          .addTo(this.routesLayer);
      }
    }

    const activeIds = new Set<string>();
    for (const op of snap.activeOperators) {
      if (op.latitude == null || op.longitude == null) continue;
      activeIds.add(op.driverId);

      const label = `${op.mheAssetNumber || op.driverCode} · ${op.availabilityStatus} · ${op.processingMode || 'RAW'}${
        op.mapMatchConfidence != null ? ' (' + Math.round(op.mapMatchConfidence * 100) + '%)' : ''
      }`;
      const existing = this.mheMarkers.get(op.driverId);
      if (existing) {
        existing.setLatLng([op.latitude, op.longitude]);
        existing.setStyle({
          fillColor: op.isGpsStale ? '#9aa6b4' : '#d99b00'
        });
        existing.setTooltipContent(label);
      } else {
        const marker = L.circleMarker([op.latitude, op.longitude], {
          radius: 8,
          color: '#11161c',
          weight: 2,
          fillColor: op.isGpsStale ? '#9aa6b4' : '#d99b00',
          fillOpacity: 1
        })
          .bindTooltip(label)
          .addTo(map);
        this.mheMarkers.set(op.driverId, marker);
      }
    }

    for (const [id, marker] of this.mheMarkers.entries()) {
      if (!activeIds.has(id)) {
        marker.remove();
        this.mheMarkers.delete(id);
      }
    }

    map.panTo([snap.centerLatitude, snap.centerLongitude], { animate: false });
  }
}
