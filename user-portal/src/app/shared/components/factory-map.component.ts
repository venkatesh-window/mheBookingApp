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
  ViewChild
} from '@angular/core';
import * as L from 'leaflet';
import { FactoryLocation, RouteSummary } from '../../core/models/user-portal.models';

@Component({
  selector: 'app-factory-map',
  standalone: true,
  template: `
    <div class="map-shell">
      <div #mapContainer class="leaflet-canvas" aria-label="Interactive factory floor map"></div>
      @if (route && !route.isAvailable) {
        <div class="route-warning-chip" role="status">
          Route unavailable ({{ route.unavailableReason || 'NO_VALID_ROUTE' }})
        </div>
      }
    </div>
  `,
  styles: [`
    .map-shell {
      position: relative;
      width: 100%;
      height: 100%;
      min-height: 300px;
      border: 1px solid var(--border-hairline);
      border-radius: var(--radius-md);
      overflow: hidden;
      background: #e5e9ef;
    }

    .leaflet-canvas {
      width: 100%;
      height: 100%;
      min-height: 300px;
    }

    .route-warning-chip {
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
  `]
})
export class FactoryMapComponent implements AfterViewInit, OnChanges, OnDestroy {
  @ViewChild('mapContainer', { static: true }) mapContainer!: ElementRef<HTMLDivElement>;

  @Input() centerLat = 0;
  @Input() centerLon = 0;
  @Input() geofenceRadiusMeters = 1000;
  @Input() locations: FactoryLocation[] = [];
  @Input() pickup: { latitude: number; longitude: number; label: string } | null = null;
  @Input() drop: { latitude: number; longitude: number; label: string } | null = null;
  @Input() driverPosition: { latitude: number; longitude: number } | null = null;
  @Input() driverHeadingDeg: number | null = null;
  @Input() searchRadiusMeters: number | null = null;
  @Input() route: RouteSummary | null = null;
  @Input() interactiveMode: 'view' | 'pick-pickup' | 'pick-drop' = 'view';

  @Output() stationClicked = new EventEmitter<FactoryLocation>();
  @Output() coordinateClicked = new EventEmitter<{ latitude: number; longitude: number }>();

  private map: L.Map | null = null;
  private readonly staticLayer = L.layerGroup();
  private readonly endpointsLayer = L.layerGroup();
  private readonly routeLayer = L.layerGroup();
  private driverMarker: L.CircleMarker | null = null;
  private driverHeadingLine: L.Polyline | null = null;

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
    this.endpointsLayer.addTo(this.map);
    this.routeLayer.addTo(this.map);

    this.map.on('click', (ev: L.LeafletMouseEvent) => {
      if (this.interactiveMode !== 'view') {
        this.coordinateClicked.emit({
          latitude: Number(ev.latlng.lat.toFixed(6)),
          longitude: Number(ev.latlng.lng.toFixed(6))
        });
      }
    });

    this.renderStaticLayers(true);
    this.renderEndpointLayers();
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
      changes['locations']
    );
    if (staticChanged) {
      const recenter = Boolean(changes['centerLat'] || changes['centerLon'] || changes['locations']);
      this.renderStaticLayers(recenter);
    }

    if (changes['pickup'] || changes['drop'] || changes['searchRadiusMeters']) {
      this.renderEndpointLayers();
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

    if (recenter && (this.centerLat !== 0 || this.centerLon !== 0)) {
      this.map.setView([this.centerLat, this.centerLon], 16);
    }

    if (this.geofenceRadiusMeters > 0 && (this.centerLat !== 0 || this.centerLon !== 0)) {
      L.circle([this.centerLat, this.centerLon], {
        radius: this.geofenceRadiusMeters,
        color: '#434d59',
        weight: 1.5,
        dashArray: '6 4',
        fillColor: '#434d59',
        fillOpacity: 0.04
      }).addTo(this.staticLayer);
    }

    const locPoints: L.LatLngTuple[] = [];
    for (const loc of this.locations) {
      locPoints.push([loc.latitude, loc.longitude]);
      const marker = L.circleMarker([loc.latitude, loc.longitude], {
        radius: 6,
        color: '#11161c',
        weight: 1.5,
        fillColor: '#ffffff',
        fillOpacity: 1
      });
      marker.bindTooltip(`${loc.name} (${loc.code})`, { direction: 'top' });
      marker.on('click', () => this.stationClicked.emit(loc));
      marker.addTo(this.staticLayer);
    }

    if (recenter && locPoints.length > 1 && !this.route?.isAvailable) {
      this.map.fitBounds(L.latLngBounds(locPoints).pad(0.25));
    }
  }

  private renderEndpointLayers(): void {
    this.endpointsLayer.clearLayers();
    const fitPts: L.LatLngTuple[] = [];

    if (this.pickup) {
      fitPts.push([this.pickup.latitude, this.pickup.longitude]);
      L.circleMarker([this.pickup.latitude, this.pickup.longitude], {
        radius: 9,
        color: '#137333',
        weight: 2.5,
        fillColor: '#22c55e',
        fillOpacity: 0.9
      })
        .bindTooltip(`Pickup: ${this.pickup.label}`, { permanent: false })
        .addTo(this.endpointsLayer);

      if (this.searchRadiusMeters && this.searchRadiusMeters > 0) {
        L.circle([this.pickup.latitude, this.pickup.longitude], {
          radius: this.searchRadiusMeters,
          color: '#d99b00',
          weight: 2,
          fillColor: '#f2b705',
          fillOpacity: 0.14
        }).addTo(this.endpointsLayer);
      }
    }

    if (this.drop) {
      fitPts.push([this.drop.latitude, this.drop.longitude]);
      L.circleMarker([this.drop.latitude, this.drop.longitude], {
        radius: 9,
        color: '#b3261e',
        weight: 2.5,
        fillColor: '#ef4444',
        fillOpacity: 0.9
      })
        .bindTooltip(`Drop: ${this.drop.label}`, { permanent: false })
        .addTo(this.endpointsLayer);
    }

    if (this.map && fitPts.length >= 2 && !this.route?.isAvailable) {
      this.map.fitBounds(L.latLngBounds(fitPts).pad(0.25));
    }
  }

  private renderRouteLayer(fitOnLoad: boolean): void {
    if (!this.map) return;
    this.routeLayer.clearLayers();

    if (this.route?.isAvailable && this.route.polyline.length >= 2) {
      const latlngs = this.route.polyline.map((pt) => [pt[0], pt[1]] as L.LatLngTuple);
      const poly = L.polyline(latlngs, {
        color: '#1558d6',
        weight: 4.5,
        opacity: 0.92
      }).addTo(this.routeLayer);

      if (fitOnLoad) {
        this.map.fitBounds(poly.getBounds().pad(0.2));
      }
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
      return;
    }

    const pos: L.LatLngTuple = [this.driverPosition.latitude, this.driverPosition.longitude];
    if (!this.driverMarker) {
      this.driverMarker = L.circleMarker(pos, {
        radius: 10,
        color: '#11161c',
        weight: 2.5,
        fillColor: '#f2b705',
        fillOpacity: 1
      })
        .bindTooltip('Assigned MHE Operator', { permanent: false })
        .addTo(this.map);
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
}
