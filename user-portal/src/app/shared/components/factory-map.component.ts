import {
  AfterViewInit,
  Component,
  ElementRef,
  EventEmitter,
  Input,
  OnChanges,
  OnDestroy,
  Output,
  SimpleChanges,
  ViewChild,
  ViewEncapsulation
} from '@angular/core';
import * as L from 'leaflet';
import { FactoryLocation, FactoryRoadSegment, RouteSummary, SearchingAvailableVehicle } from '../../core/models/user-portal.models';

@Component({
  selector: 'app-factory-map',
  standalone: true,
  encapsulation: ViewEncapsulation.None,
  template: `
    <div class="map-shell cat-mhe-map">
      <div #mapContainer class="leaflet-canvas" aria-label="Interactive factory floor map"></div>
      @if (route && !route.isAvailable) {
        <div class="route-warning-chip" role="status">
          Route unavailable ({{ route.unavailableReason || 'NO_VALID_ROUTE' }})
        </div>
      }
    </div>
  `,
  styles: [`
    .cat-mhe-map.map-shell {
      position: relative;
      width: 100%;
      height: 100%;
      min-height: 320px;
      border: 1px solid var(--border-hairline);
      border-radius: var(--radius-md);
      overflow: hidden;
      background: #e9eef5;
    }

    .cat-mhe-map .leaflet-canvas {
      width: 100%;
      height: 100%;
      min-height: 320px;
    }

    .cat-mhe-map .route-warning-chip {
      position: absolute;
      z-index: 500;
      left: 12px;
      bottom: 12px;
      padding: 6px 10px;
      border-radius: 6px;
      background: var(--status-warn-bg);
      color: var(--status-warn);
      border: 1px solid #f4d39d;
      font-size: 12px;
      font-weight: 600;
    }

    .mhe-radar-wrap {
      position: relative;
      width: 200px;
      height: 200px;
      pointer-events: none;
    }

    .mhe-radar-wave {
      position: absolute;
      inset: 0;
      border-radius: 999px;
      border: 2.5px solid rgba(242, 183, 5, 0.85);
      background: radial-gradient(circle, rgba(242, 183, 5, 0.20) 0%, rgba(242, 183, 5, 0.03) 70%, transparent 100%);
      animation: mheRadarWave 2.7s cubic-bezier(0.22, 1, 0.36, 1) infinite;
      will-change: transform, opacity;
    }

    .mhe-radar-wave.wave-2 {
      animation-delay: 0.9s;
    }

    .mhe-radar-wave.wave-3 {
      animation-delay: 1.8s;
    }

    @keyframes mheRadarWave {
      0% {
        transform: scale(0.14);
        opacity: 0.9;
      }
      75% {
        opacity: 0.25;
      }
      100% {
        transform: scale(1);
        opacity: 0;
      }
    }

    .mhe-endpoint-pin {
      display: inline-flex;
      align-items: center;
      gap: 6px;
      padding: 4px 10px 4px 5px;
      border-radius: 999px;
      background: #ffffff;
      border: 2px solid #12161c;
      box-shadow: 0 6px 16px rgba(15, 23, 42, 0.22);
      white-space: nowrap;
      font-family: inherit;
    }

    .mhe-endpoint-pin .pin-badge {
      width: 20px;
      height: 20px;
      border-radius: 999px;
      display: inline-flex;
      align-items: center;
      justify-content: center;
      color: #ffffff;
      font-size: 11px;
      font-weight: 800;
      line-height: 1;
    }

    .mhe-endpoint-pin.pickup {
      border-color: #15803d;
    }

    .mhe-endpoint-pin.pickup .pin-badge {
      background: #16a34a;
    }

    .mhe-endpoint-pin.drop {
      border-color: #b91c1c;
    }

    .mhe-endpoint-pin.drop .pin-badge {
      background: #dc2626;
    }

    .mhe-endpoint-pin .pin-text {
      font-size: 12px;
      font-weight: 700;
      color: #11161c;
      max-width: 140px;
      overflow: hidden;
      text-overflow: ellipsis;
    }

    .mhe-veh-pin {
      display: inline-flex;
      align-items: center;
      gap: 5px;
      padding: 4px 8px;
      border-radius: 999px;
      background: #12161c;
      color: #f8fafc;
      border: 2px solid #f2b705;
      box-shadow: 0 5px 14px rgba(15, 23, 42, 0.34);
      font-size: 11px;
      font-weight: 700;
      white-space: nowrap;
      transition: transform 200ms ease;
    }

    .mhe-veh-pin:hover {
      transform: scale(1.06);
    }

    .mhe-veh-pin svg {
      width: 14px;
      height: 14px;
      color: #f2b705;
      flex-shrink: 0;
    }

    .mhe-live-driver {
      position: relative;
      width: 40px;
      height: 40px;
      display: flex;
      align-items: center;
      justify-content: center;
    }

    .mhe-live-pulse {
      position: absolute;
      inset: 0;
      border-radius: 999px;
      background: rgba(242, 183, 5, 0.35);
      animation: mheDriverBeacon 2s ease-out infinite;
    }

    .mhe-live-core {
      position: relative;
      z-index: 2;
      width: 30px;
      height: 30px;
      border-radius: 999px;
      background: #12161c;
      border: 2.5px solid #f2b705;
      color: #f2b705;
      display: flex;
      align-items: center;
      justify-content: center;
      box-shadow: 0 6px 16px rgba(15, 23, 42, 0.42);
    }

    .mhe-live-core svg {
      width: 16px;
      height: 16px;
    }

    @keyframes mheDriverBeacon {
      0% { transform: scale(0.75); opacity: 0.9; }
      100% { transform: scale(1.65); opacity: 0; }
    }
  `]
})
export class FactoryMapComponent implements AfterViewInit, OnChanges, OnDestroy {
  @ViewChild('mapContainer', { static: true }) mapContainer!: ElementRef<HTMLDivElement>;

  @Input() centerLat = 0;
  @Input() centerLon = 0;
  @Input() geofenceRadiusMeters = 1000;
  @Input() locations: FactoryLocation[] = [];
  @Input() roads: FactoryRoadSegment[] = [];
  @Input() pickup: { latitude: number; longitude: number; label: string } | null = null;
  @Input() drop: { latitude: number; longitude: number; label: string } | null = null;
  @Input() driverPosition: { latitude: number; longitude: number } | null = null;
  @Input() driverHeadingDeg: number | null = null;
  @Input() searchRadiusMeters: number | null = null;
  @Input() availableVehicles: SearchingAvailableVehicle[] = [];
  @Input() route: RouteSummary | null = null;
  @Input() interactiveMode: 'view' | 'pick-pickup' | 'pick-drop' = 'view';

  @Output() stationClicked = new EventEmitter<FactoryLocation>();
  @Output() coordinateClicked = new EventEmitter<{ latitude: number; longitude: number }>();

  private map: L.Map | null = null;
  private readonly staticLayer = L.layerGroup();
  private readonly endpointsLayer = L.layerGroup();
  private readonly availableVehiclesLayer = L.layerGroup();
  private readonly routeLayer = L.layerGroup();
  private driverMarker: L.Marker | null = null;
  private driverHeadingLine: L.Polyline | null = null;
  private hasFittedEndpoints = false;
  private hasFittedDriver = false;

  get hasDriverMarkerInstance(): boolean {
    return this.driverMarker !== null;
  }

  get currentDriverMarkerLatLng(): L.LatLng | null {
    return this.driverMarker ? this.driverMarker.getLatLng() : null;
  }

  ngAfterViewInit(): void {
    this.map = L.map(this.mapContainer.nativeElement, {
      center: [this.centerLat, this.centerLon],
      zoom: 16,
      zoomControl: true
    });

    L.tileLayer('https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png', {
      maxZoom: 20,
      attribution: '&copy; OpenStreetMap'
    }).addTo(this.map);

    this.staticLayer.addTo(this.map);
    this.routeLayer.addTo(this.map);
    this.endpointsLayer.addTo(this.map);
    this.availableVehiclesLayer.addTo(this.map);

    this.map.on('click', (ev: L.LeafletMouseEvent) => {
      if (this.interactiveMode !== 'view') {
        this.coordinateClicked.emit({
          latitude: Number(ev.latlng.lat.toFixed(6)),
          longitude: Number(ev.latlng.lng.toFixed(6))
        });
      }
    });

    this.renderStaticLayers(true);
    this.renderEndpointLayers(true);
    this.renderAvailableVehicles();
    this.renderRouteLayer(true);
    this.updateDriverMarker();
    setTimeout(() => this.map?.invalidateSize(), 60);
  }

  ngOnChanges(changes: SimpleChanges): void {
    if (!this.map) return;

    const staticChanged = Boolean(
      changes['centerLat'] ||
      changes['centerLon'] ||
      changes['geofenceRadiusMeters'] ||
      changes['locations'] ||
      changes['roads']
    );
    if (staticChanged) {
      const recenter = Boolean(changes['centerLat'] || changes['centerLon'] || changes['locations']);
      this.renderStaticLayers(recenter);
    }

    if (changes['pickup'] || changes['drop'] || changes['searchRadiusMeters']) {
      const refit = Boolean(changes['pickup'] || changes['drop']) && !this.hasFittedEndpoints;
      this.renderEndpointLayers(refit || Boolean(changes['pickup'] || changes['drop']));
      this.renderRouteLayer(false);
    }

    if (changes['availableVehicles']) {
      this.renderAvailableVehicles();
    }

    if (changes['route']) {
      this.renderRouteLayer(true);
    }

    if (changes['driverPosition'] || changes['driverHeadingDeg']) {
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

  private renderStaticLayers(recenter: boolean): void {
    if (!this.map) return;
    this.staticLayer.clearLayers();

    if (recenter && (this.centerLat !== 0 || this.centerLon !== 0) && !this.pickup) {
      this.map.setView([this.centerLat, this.centerLon], 16);
    }

    if (this.geofenceRadiusMeters > 0 && (this.centerLat !== 0 || this.centerLon !== 0)) {
      L.circle([this.centerLat, this.centerLon], {
        radius: this.geofenceRadiusMeters,
        color: '#64748b',
        weight: 1,
        dashArray: '6 6',
        fillColor: '#64748b',
        fillOpacity: 0.02
      }).addTo(this.staticLayer);
    }

    for (const seg of this.roads) {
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
      ).addTo(this.staticLayer);
    }

    const locPoints: L.LatLngTuple[] = [];
    for (const loc of this.locations) {
      locPoints.push([loc.latitude, loc.longitude]);
      const marker = L.circleMarker([loc.latitude, loc.longitude], {
        radius: 5.5,
        color: '#0d1217',
        weight: 1.5,
        fillColor: '#f2b705',
        fillOpacity: 0.9
      });
      marker.bindTooltip(`${loc.name}`, { direction: 'top' });
      marker.bindPopup(`<strong>${this.escapeHtml(loc.name)}</strong><br>${loc.latitude.toFixed(6)}, ${loc.longitude.toFixed(6)}`);
      marker.on('click', () => this.stationClicked.emit(loc));
      marker.addTo(this.staticLayer);
    }

    if (recenter && locPoints.length > 1 && !this.route?.isAvailable && !this.pickup) {
      this.map.fitBounds(L.latLngBounds(locPoints).pad(0.25), { maxZoom: 18 });
    }
  }

  private renderEndpointLayers(fitEndpoints: boolean): void {
    this.endpointsLayer.clearLayers();
    const fitPts: L.LatLngTuple[] = [];

    if (this.pickup) {
      fitPts.push([this.pickup.latitude, this.pickup.longitude]);

      if (this.searchRadiusMeters && this.searchRadiusMeters > 0) {
        L.circle([this.pickup.latitude, this.pickup.longitude], {
          radius: this.searchRadiusMeters,
          color: '#d99b00',
          weight: 1.75,
          opacity: 0.8,
          fillColor: '#f2b705',
          fillOpacity: 0.09
        }).addTo(this.endpointsLayer);

        const radarIcon = L.divIcon({
          className: '',
          html: `<div class="mhe-radar-wrap" aria-hidden="true">
                   <span class="mhe-radar-wave wave-1"></span>
                   <span class="mhe-radar-wave wave-2"></span>
                   <span class="mhe-radar-wave wave-3"></span>
                 </div>`,
          iconSize: [200, 200],
          iconAnchor: [100, 100]
        });
        L.marker([this.pickup.latitude, this.pickup.longitude], {
          icon: radarIcon,
          interactive: false
        }).addTo(this.endpointsLayer);
      }

      const pickupIcon = L.divIcon({
        className: '',
        html: `<div class="mhe-endpoint-pin pickup">
                 <span class="pin-badge">P</span>
                 <span class="pin-text">${this.escapeHtml(this.pickup.label)}</span>
               </div>`,
        iconSize: [0, 0],
        iconAnchor: [14, 15]
      });
      L.marker([this.pickup.latitude, this.pickup.longitude], { icon: pickupIcon })
        .bindTooltip(`Pickup: ${this.pickup.label}`, { direction: 'top' })
        .addTo(this.endpointsLayer);
    }

    if (this.drop) {
      fitPts.push([this.drop.latitude, this.drop.longitude]);
      const dropIcon = L.divIcon({
        className: '',
        html: `<div class="mhe-endpoint-pin drop">
                 <span class="pin-badge">D</span>
                 <span class="pin-text">${this.escapeHtml(this.drop.label)}</span>
               </div>`,
        iconSize: [0, 0],
        iconAnchor: [14, 15]
      });
      L.marker([this.drop.latitude, this.drop.longitude], { icon: dropIcon })
        .bindTooltip(`Drop: ${this.drop.label}`, { direction: 'top' })
        .addTo(this.endpointsLayer);
    }

    if (this.map && fitEndpoints && fitPts.length >= 2 && !this.route?.isAvailable) {
      this.hasFittedEndpoints = true;
      this.map.fitBounds(L.latLngBounds(fitPts).pad(0.45), { maxZoom: 18 });
    } else if (this.map && fitEndpoints && fitPts.length === 1 && !this.route?.isAvailable) {
      this.hasFittedEndpoints = true;
      this.map.setView(fitPts[0], 17);
    }
  }

  private renderAvailableVehicles(): void {
    this.availableVehiclesLayer.clearLayers();
    for (const v of this.availableVehicles) {
      const icon = L.divIcon({
        className: '',
        html: `<div class="mhe-veh-pin">
                 <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
                   <path d="M5 17h10v-5H5z"></path>
                   <path d="M15 12l2-4h3"></path>
                   <path d="M18 5v12h3"></path>
                   <circle cx="7" cy="18" r="2"></circle>
                   <circle cx="14" cy="18" r="2"></circle>
                 </svg>
                 <span>#${this.escapeHtml(v.assetNumber)}</span>
               </div>`,
        iconSize: [0, 0],
        iconAnchor: [18, 14]
      });

      L.marker([v.latitude, v.longitude], { icon })
        .bindTooltip(
          `MHE #${v.assetNumber} · ${v.mheTypeName} (${Math.round(v.distanceFromPickupMeters)} m from pickup)`,
          { direction: 'top' }
        )
        .addTo(this.availableVehiclesLayer);
    }
  }

  private renderRouteLayer(fitOnLoad: boolean): void {
    if (!this.map) return;
    this.routeLayer.clearLayers();

    if (this.route?.isAvailable && this.route.polyline.length >= 2) {
      const latlngs = this.route.polyline.map((pt) => [pt[0], pt[1]] as L.LatLngTuple);
      L.polyline(latlngs, {
        color: '#ffffff',
        weight: 8,
        opacity: 0.92,
        lineCap: 'round',
        lineJoin: 'round'
      }).addTo(this.routeLayer);

      const poly = L.polyline(latlngs, {
        color: '#1558d6',
        weight: 4.5,
        opacity: 0.96,
        lineCap: 'round',
        lineJoin: 'round'
      }).addTo(this.routeLayer);

      if (fitOnLoad) {
        const bounds = poly.getBounds();
        if (this.driverPosition) {
          bounds.extend([this.driverPosition.latitude, this.driverPosition.longitude]);
        }
        if (this.pickup) {
          bounds.extend([this.pickup.latitude, this.pickup.longitude]);
        }
        if (this.drop) {
          bounds.extend([this.drop.latitude, this.drop.longitude]);
        }
        this.map.fitBounds(bounds.pad(0.22), { maxZoom: 18 });
      }
      return;
    }

    if (this.pickup && this.drop) {
      L.polyline(
        [
          [this.pickup.latitude, this.pickup.longitude],
          [this.drop.latitude, this.drop.longitude]
        ],
        {
          color: '#334155',
          weight: 2.5,
          dashArray: '6 8',
          opacity: 0.65
        }
      ).addTo(this.routeLayer);
    }
  }

  private updateDriverMarker(): void {
    if (!this.map) return;

    if (!this.driverPosition) {
      if (this.driverMarker) {
        this.driverMarker.remove();
        this.driverMarker = null;
      }
      if (this.driverHeadingLine) {
        this.driverHeadingLine.remove();
        this.driverHeadingLine = null;
      }
      this.hasFittedDriver = false;
      return;
    }

    const pos: L.LatLngTuple = [this.driverPosition.latitude, this.driverPosition.longitude];
    if (!this.driverMarker) {
      const liveIcon = L.divIcon({
        className: '',
        html: `<div class="mhe-live-driver" aria-label="Assigned MHE operator live location">
                 <span class="mhe-live-pulse"></span>
                 <span class="mhe-live-core">
                   <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
                     <path d="M5 17h10v-5H5z"></path>
                     <path d="M15 12l2-4h3"></path>
                     <path d="M18 5v12h3"></path>
                     <circle cx="7" cy="18" r="2"></circle>
                     <circle cx="14" cy="18" r="2"></circle>
                   </svg>
                 </span>
               </div>`,
        iconSize: [40, 40],
        iconAnchor: [20, 20]
      });

      this.driverMarker = L.marker(pos, { icon: liveIcon, zIndexOffset: 900 })
        .bindTooltip('Assigned MHE Operator (Live)', { permanent: false, direction: 'top' })
        .addTo(this.map);

      if (!this.hasFittedDriver) {
        this.hasFittedDriver = true;
        const pts: L.LatLngTuple[] = [pos];
        if (this.pickup) pts.push([this.pickup.latitude, this.pickup.longitude]);
        if (this.drop) pts.push([this.drop.latitude, this.drop.longitude]);
        if (pts.length >= 2) {
          this.map.fitBounds(L.latLngBounds(pts).pad(0.28), { maxZoom: 18 });
        } else {
          this.map.setView(pos, 17);
        }
      }
    } else {
      // Smoothly move the existing Leaflet marker instead of recreating the map or marker instance
      this.driverMarker.setLatLng(pos);
    }

    if (this.driverHeadingDeg != null && Number.isFinite(this.driverHeadingDeg)) {
      const rad = (this.driverHeadingDeg * Math.PI) / 180;
      const dLat = (Math.cos(rad) * 14) / 111111;
      const dLon = (Math.sin(rad) * 14) / (111111 * Math.max(0.1, Math.cos((pos[0] * Math.PI) / 180)));
      const tip: L.LatLngTuple = [pos[0] + dLat, pos[1] + dLon];
      if (!this.driverHeadingLine) {
        this.driverHeadingLine = L.polyline([pos, tip], {
          color: '#11161c',
          weight: 3,
          opacity: 0.95
        }).addTo(this.map);
      } else {
        this.driverHeadingLine.setLatLngs([pos, tip]);
      }
    } else if (this.driverHeadingLine) {
      this.driverHeadingLine.remove();
      this.driverHeadingLine = null;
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
