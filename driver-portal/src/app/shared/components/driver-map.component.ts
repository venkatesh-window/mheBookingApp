import { DecimalPipe } from '@angular/common';
import {
  AfterViewInit,
  Component,
  ElementRef,
  OnChanges,
  OnDestroy,
  SimpleChanges,
  ViewChild,
  input
} from '@angular/core';
import * as L from 'leaflet';
import { BookingLocation, RouteSummary } from '../../core/models/driver-portal.models';

@Component({
  selector: 'app-driver-map',
  standalone: true,
  imports: [DecimalPipe],
  template: `
    <div class="map-frame">
      <div #mapHost class="map-canvas" role="region" aria-label="Driver navigation map"></div>

      @if (route(); as r) {
        @if (!r.isAvailable) {
          <div class="route-status-banner warn" role="status">
            <strong>Route Unavailable:</strong>
            <span>{{ r.unavailableReason || 'NO_VALID_ROUTE: No valid traversable A* road path exists for your MHE.' }}</span>
          </div>
        } @else {
          <div class="route-status-banner ok" role="status">
            <strong>A* Route Active:</strong>
            <span>{{ r.legType }} · {{ r.totalDistanceMeters | number:'1.0-0' }} m · {{ r.nodeIds.length }} nodes</span>
          </div>
        }
      } @else {
        <div class="route-status-banner" role="status">
          <span>Awaiting route calculation from backend A* engine.</span>
        </div>
      }
    </div>
  `,
  styles: [`
    .map-frame { display: grid; gap: 8px; }
    .map-canvas {
      width: 100%;
      height: 300px;
      border-radius: var(--radius-md);
      border: 1px solid var(--border-strong);
      background: #dce3ec;
    }
    @media (min-width: 900px) {
      .map-canvas { height: 400px; }
    }
    .route-status-banner {
      padding: 10px 12px;
      border-radius: var(--radius-sm);
      border: 1px solid var(--border-hairline);
      background: var(--bg-surface);
      font-size: 13px;
      color: var(--ink-secondary);
      display: flex;
      flex-wrap: wrap;
      gap: 6px;
    }
    .route-status-banner.warn {
      background: var(--status-warn-bg);
      border-color: #f4d39d;
      color: var(--status-warn);
    }
    .route-status-banner.ok {
      background: var(--status-ok-bg);
      border-color: #b7dec4;
      color: var(--status-ok);
    }
  `]
})
export class DriverMapComponent implements AfterViewInit, OnChanges, OnDestroy {
  @ViewChild('mapHost', { static: true }) mapHost!: ElementRef<HTMLDivElement>;

  readonly pickup = input<BookingLocation | null>(null);
  readonly drop = input<BookingLocation | null>(null);
  readonly driverLatitude = input<number | null>(null);
  readonly driverLongitude = input<number | null>(null);
  readonly headingDegrees = input<number | null>(null);
  readonly route = input<RouteSummary | null>(null);

  private map: L.Map | null = null;
  private readonly endpointsLayer = L.layerGroup();
  private readonly routeLayer = L.layerGroup();
  private driverMarker: L.CircleMarker | null = null;
  private headingLine: L.Polyline | null = null;

  get hasDriverMarkerInstance(): boolean {
    return this.driverMarker !== null;
  }

  get currentDriverMarkerLatLng(): L.LatLng | null {
    return this.driverMarker ? this.driverMarker.getLatLng() : null;
  }

  ngAfterViewInit(): void {
    const center = this.resolveInitialCenter();
    this.map = L.map(this.mapHost.nativeElement, {
      center,
      zoom: 16,
      zoomControl: true
    });

    L.tileLayer('https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png', {
      maxZoom: 20,
      attribution: '&copy; OpenStreetMap contributors'
    }).addTo(this.map);

    this.endpointsLayer.addTo(this.map);
    this.routeLayer.addTo(this.map);

    this.renderEndpointLayers();
    this.renderRouteLayer(true);
    this.updateDriverMarker();
    setTimeout(() => this.map?.invalidateSize(), 60);
  }

  ngOnChanges(changes: SimpleChanges): void {
    if (!this.map) return;

    if (changes['pickup'] || changes['drop']) {
      this.renderEndpointLayers();
    }
    if (changes['route']) {
      this.renderRouteLayer(true);
    }
    if (changes['driverLatitude'] || changes['driverLongitude'] || changes['headingDegrees']) {
      this.updateDriverMarker();
    }
    setTimeout(() => this.map?.invalidateSize(), 30);
  }

  ngOnDestroy(): void {
    if (this.map) {
      this.map.remove();
      this.map = null;
    }
  }

  private resolveInitialCenter(): L.LatLngExpression {
    const lat = this.driverLatitude();
    const lon = this.driverLongitude();
    if (lat != null && lon != null) return [lat, lon];
    const p = this.pickup();
    if (p) return [p.latitude, p.longitude];
    return [40.6936, -89.589];
  }

  private renderEndpointLayers(): void {
    if (!this.map) return;
    this.endpointsLayer.clearLayers();
    const bounds: L.LatLngExpression[] = [];

    const p = this.pickup();
    if (p) {
      bounds.push([p.latitude, p.longitude]);
      L.circleMarker([p.latitude, p.longitude], {
        radius: 9,
        color: '#ffffff',
        weight: 2,
        fillColor: '#126b2f',
        fillOpacity: 1
      })
        .bindPopup(`<strong>Pickup</strong><br>${p.label}`)
        .addTo(this.endpointsLayer);
    }

    const d = this.drop();
    if (d) {
      bounds.push([d.latitude, d.longitude]);
      L.circleMarker([d.latitude, d.longitude], {
        radius: 9,
        color: '#ffffff',
        weight: 2,
        fillColor: '#b3261e',
        fillOpacity: 1
      })
        .bindPopup(`<strong>Drop</strong><br>${d.label}`)
        .addTo(this.endpointsLayer);
    }

    if (bounds.length === 1) {
      this.map.setView(bounds[0], 17);
    } else if (bounds.length > 1) {
      this.map.fitBounds(L.latLngBounds(bounds).pad(0.2));
    }
  }

  private renderRouteLayer(fitOnLoad: boolean): void {
    if (!this.map) return;
    this.routeLayer.clearLayers();

    const r = this.route();
    if (r?.isAvailable && r.polyline.length > 1) {
      const coords = r.polyline.map((pt) => [pt[0], pt[1]] as L.LatLngTuple);
      const line = L.polyline(coords, {
        color: '#1558d6',
        weight: 4.5,
        opacity: 0.92
      }).addTo(this.routeLayer);

      if (fitOnLoad) {
        this.map.fitBounds(line.getBounds().pad(0.2));
      }
    }
  }

  private updateDriverMarker(): void {
    if (!this.map) return;

    const dLat = this.driverLatitude();
    const dLon = this.driverLongitude();
    if (dLat == null || dLon == null) {
      if (this.driverMarker) {
        this.driverMarker.remove();
        this.driverMarker = null;
      }
      if (this.headingLine) {
        this.headingLine.remove();
        this.headingLine = null;
      }
      return;
    }

    const pos: L.LatLngTuple = [dLat, dLon];
    if (!this.driverMarker) {
      this.driverMarker = L.circleMarker(pos, {
        radius: 10,
        color: '#0d1217',
        weight: 2.5,
        fillColor: '#e0a100',
        fillOpacity: 1
      })
        .bindPopup('<strong>Your Vehicle</strong>')
        .addTo(this.map);
    } else {
      this.driverMarker.setLatLng(pos);
    }

    const heading = this.headingDegrees();
    if (heading != null && Number.isFinite(heading)) {
      const rad = (heading * Math.PI) / 180;
      const dLatOff = (Math.cos(rad) * 14) / 111111;
      const dLonOff = (Math.sin(rad) * 14) / (111111 * Math.max(0.1, Math.cos((dLat * Math.PI) / 180)));
      const tip: L.LatLngTuple = [dLat + dLatOff, dLon + dLonOff];
      if (!this.headingLine) {
        this.headingLine = L.polyline([pos, tip], {
          color: '#0d1217',
          weight: 3,
          opacity: 0.95
        }).addTo(this.map);
      } else {
        this.headingLine.setLatLngs([pos, tip]);
      }
    } else if (this.headingLine) {
      this.headingLine.remove();
      this.headingLine = null;
    }
  }
}
