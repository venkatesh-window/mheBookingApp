import { DecimalPipe } from '@angular/common';
import {
  AfterViewInit,
  Component,
  ElementRef,
  OnChanges,
  OnDestroy,
  SimpleChanges,
  ViewChild,
  ViewEncapsulation,
  input
} from '@angular/core';
import * as L from 'leaflet';
import { BookingLocation, DriverFactoryLocation, DriverRoadSegment, RouteSummary } from '../../core/models/driver-portal.models';

@Component({
  selector: 'app-driver-map',
  standalone: true,
  imports: [DecimalPipe],
  encapsulation: ViewEncapsulation.None,
  template: `
    <div class="map-frame cat-drv-map">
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
    .cat-drv-map.map-frame { display: grid; gap: 8px; }
    .cat-drv-map .map-canvas {
      width: 100%;
      height: 320px;
      border-radius: var(--radius-md);
      border: 1px solid var(--border-strong);
      background: #dce3ec;
    }
    @media (min-width: 900px) {
      .cat-drv-map .map-canvas { height: 430px; }
    }
    .cat-drv-map .route-status-banner {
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
    .cat-drv-map .route-status-banner.warn {
      background: var(--status-warn-bg);
      border-color: #f4d39d;
      color: var(--status-warn);
    }
    .cat-drv-map .route-status-banner.ok {
      background: var(--status-ok-bg);
      border-color: #b7dec4;
      color: var(--status-ok);
    }
    .drv-stop-pin {
      display: inline-flex;
      align-items: center;
      gap: 5px;
      padding: 3px 9px 3px 4px;
      border-radius: 999px;
      background: #ffffff;
      border: 2px solid #0d1217;
      box-shadow: 0 4px 12px rgba(13, 18, 23, 0.25);
      white-space: nowrap;
      font-size: 12px;
      font-weight: 700;
      color: #0d1217;
    }
    .drv-stop-pin .badge {
      width: 18px;
      height: 18px;
      border-radius: 999px;
      display: inline-flex;
      align-items: center;
      justify-content: center;
      color: #fff;
      font-size: 10px;
      font-weight: 800;
    }
    .drv-stop-pin.pickup { border-color: #126b2f; }
    .drv-stop-pin.pickup .badge { background: #126b2f; }
    .drv-stop-pin.drop { border-color: #b3261e; }
    .drv-stop-pin.drop .badge { background: #b3261e; }
  `]
})
export class DriverMapComponent implements AfterViewInit, OnChanges, OnDestroy {
  @ViewChild('mapHost', { static: true }) mapHost!: ElementRef<HTMLDivElement>;

  readonly pickup = input<BookingLocation | null>(null);
  readonly drop = input<BookingLocation | null>(null);
  readonly locations = input<DriverFactoryLocation[]>([]);
  readonly roads = input<DriverRoadSegment[]>([]);
  readonly driverLatitude = input<number | null>(null);
  readonly driverLongitude = input<number | null>(null);
  readonly headingDegrees = input<number | null>(null);
  readonly route = input<RouteSummary | null>(null);
  readonly targetGeofenceRadiusMeters = input<number>(20);

  private map: L.Map | null = null;
  private readonly roadsLayer = L.layerGroup();
  private readonly locationsLayer = L.layerGroup();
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

    this.roadsLayer.addTo(this.map);
    this.locationsLayer.addTo(this.map);
    this.routeLayer.addTo(this.map);
    this.endpointsLayer.addTo(this.map);

    this.renderFactoryRoads();
    this.renderFactoryLocations();
    this.renderEndpointLayers();
    this.renderRouteLayer(true);
    this.updateDriverMarker();
    setTimeout(() => this.map?.invalidateSize(), 60);
  }

  ngOnChanges(changes: SimpleChanges): void {
    if (!this.map) return;

    if (changes['roads']) {
      this.renderFactoryRoads();
    }
    if (changes['locations']) {
      this.renderFactoryLocations();
    }
    if (changes['pickup'] || changes['drop'] || changes['route'] || changes['targetGeofenceRadiusMeters']) {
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
    return [13.09715, 79.90455];
  }

  private renderFactoryRoads(): void {
    if (!this.map) return;
    this.roadsLayer.clearLayers();
    for (const seg of this.roads()) {
      L.polyline(
        [
          [seg.startLatitude, seg.startLongitude],
          [seg.endLatitude, seg.endLongitude]
        ],
        {
          color: '#64748b',
          weight: 4,
          opacity: 0.5,
          lineCap: 'round',
          interactive: false
        }
      ).addTo(this.roadsLayer);
    }
  }

  private renderFactoryLocations(): void {
    if (!this.map) return;
    this.locationsLayer.clearLayers();
    for (const loc of this.locations()) {
      L.circleMarker([loc.latitude, loc.longitude], {
        radius: 4.5,
        color: '#0d1217',
        weight: 1.5,
        fillColor: '#f2b705',
        fillOpacity: 0.85
      })
        .bindTooltip(loc.name, { direction: 'top' })
        .bindPopup(`<strong>${this.escapeHtml(loc.name)}</strong><br>${loc.latitude.toFixed(6)}, ${loc.longitude.toFixed(6)}`)
        .addTo(this.locationsLayer);
    }
  }

  private renderEndpointLayers(): void {
    if (!this.map) return;
    this.endpointsLayer.clearLayers();
    const bounds: L.LatLngTuple[] = [];
    const geofenceM = this.targetGeofenceRadiusMeters() > 0 ? this.targetGeofenceRadiusMeters() : 20;
    const isDestLeg = this.route()?.legType === 'LEG_TO_DESTINATION';

    const p = this.pickup();
    if (p) {
      bounds.push([p.latitude, p.longitude]);
      if (!isDestLeg) {
        L.circle([p.latitude, p.longitude], {
          radius: geofenceM,
          color: '#126b2f',
          weight: 1.5,
          dashArray: '4 4',
          fillColor: '#126b2f',
          fillOpacity: 0.12
        }).addTo(this.endpointsLayer);
      }

      const pIcon = L.divIcon({
        className: '',
        html: `<div class="drv-stop-pin pickup"><span class="badge">P</span><span>${this.escapeHtml(p.label)}</span></div>`,
        iconSize: [0, 0],
        iconAnchor: [14, 14]
      });
      L.marker([p.latitude, p.longitude], { icon: pIcon })
        .bindPopup(`<strong>Pickup (${geofenceM}m zone)</strong><br>${this.escapeHtml(p.label)}`)
        .addTo(this.endpointsLayer);
    }

    const d = this.drop();
    if (d) {
      bounds.push([d.latitude, d.longitude]);
      if (isDestLeg) {
        L.circle([d.latitude, d.longitude], {
          radius: geofenceM,
          color: '#b3261e',
          weight: 1.5,
          dashArray: '4 4',
          fillColor: '#b3261e',
          fillOpacity: 0.12
        }).addTo(this.endpointsLayer);
      }

      const dIcon = L.divIcon({
        className: '',
        html: `<div class="drv-stop-pin drop"><span class="badge">D</span><span>${this.escapeHtml(d.label)}</span></div>`,
        iconSize: [0, 0],
        iconAnchor: [14, 14]
      });
      L.marker([d.latitude, d.longitude], { icon: dIcon })
        .bindPopup(`<strong>Drop (${geofenceM}m zone)</strong><br>${this.escapeHtml(d.label)}`)
        .addTo(this.endpointsLayer);
    }

    if (!this.route()?.isAvailable) {
      if (bounds.length === 1) {
        this.map.setView(bounds[0], 17);
      } else if (bounds.length > 1) {
        this.map.fitBounds(L.latLngBounds(bounds).pad(0.28), { maxZoom: 18 });
      }
    }
  }

  private renderRouteLayer(fitOnLoad: boolean): void {
    if (!this.map) return;
    this.routeLayer.clearLayers();

    const r = this.route();
    if (r?.isAvailable && r.polyline.length > 1) {
      const coords = r.polyline.map((pt) => [pt[0], pt[1]] as L.LatLngTuple);
      L.polyline(coords, {
        color: '#ffffff',
        weight: 8,
        opacity: 0.9,
        lineCap: 'round',
        lineJoin: 'round'
      }).addTo(this.routeLayer);

      const line = L.polyline(coords, {
        color: '#1558d6',
        weight: 4.5,
        opacity: 0.96,
        lineCap: 'round',
        lineJoin: 'round'
      }).addTo(this.routeLayer);

      if (fitOnLoad) {
        const bounds = line.getBounds();
        const p = this.pickup();
        const d = this.drop();
        const dLat = this.driverLatitude();
        const dLon = this.driverLongitude();
        if (p) bounds.extend([p.latitude, p.longitude]);
        if (d) bounds.extend([d.latitude, d.longitude]);
        if (dLat != null && dLon != null) bounds.extend([dLat, dLon]);
        this.map.fitBounds(bounds.pad(0.25), { maxZoom: 18 });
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

  private escapeHtml(raw: string): string {
    return raw
      .replace(/&/g, '&amp;')
      .replace(/</g, '&lt;')
      .replace(/>/g, '&gt;')
      .replace(/"/g, '&quot;');
  }
}
