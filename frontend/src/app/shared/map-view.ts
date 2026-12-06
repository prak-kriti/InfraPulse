import { AfterViewInit, Component, DestroyRef, ElementRef, effect, inject, input, output, viewChild } from '@angular/core';
import * as L from 'leaflet';
import { ComplaintStatus } from '../core/models';
import { STATUS_COLORS, humanize } from './ui';

export interface MapPoint {
  latitude: number;
  longitude: number;
  status?: ComplaintStatus;
  label?: string;
  detail?: string;
  link?: string | null;
  precise?: boolean;
  overdue?: boolean;
}

/** An area to zoom to and outline, e.g. the ward (Lucknow locality) the user just chose. */
export interface MapFocus {
  latitude: number;
  longitude: number;
  label?: string;
  /** Radius of the highlighted area in metres (wards are stored as centroids). */
  radiusMeters?: number;
}

/** Zoom level used when focusing on a single ward. */
export const WARD_ZOOM = 15;

/** Default view: Lucknow (service area of the demo). */
export const DEFAULT_CENTER: [number, number] = [26.8467, 80.9462]; // Lucknow

/**
 * Leaflet map. Uses circle markers (no external marker images). Imprecise (coarsened) public markers are drawn
 * as larger translucent circles so users can see the location is approximate.
 * In pick mode a click emits the chosen coordinate (used when reporting a complaint).
 */
@Component({
  selector: 'ip-map-view',
  template: `<div #host class="map-host rounded border" [style.height]="height()" role="region" [attr.aria-label]="ariaLabel()"></div>`,
  styles: `.map-host { width: 100%; z-index: 0; }`,
})
export class MapView implements AfterViewInit {
  readonly points = input<MapPoint[]>([]);
  readonly height = input('420px');
  readonly pickMode = input(false);
  readonly picked = input<{ lat: number; lng: number } | null>(null);
  readonly center = input<[number, number]>(DEFAULT_CENTER);
  readonly ariaLabel = input('Complaint map');
  /** When set, the map flies to this area and outlines it; when cleared, it returns to the markers or default view. */
  readonly focus = input<MapFocus | null>(null);
  readonly pick = output<{ lat: number; lng: number }>();
  readonly open = output<string>();

  private readonly host = viewChild.required<ElementRef<HTMLDivElement>>('host');
  private map: L.Map | null = null;
  private layer = L.layerGroup();
  private pickMarker: L.CircleMarker | null = null;
  private focusLayer: L.Circle | null = null;

  constructor() {
    effect(() => this.render(this.points()));
    effect(() => this.showPicked(this.picked()));
    effect(() => this.showFocus(this.focus()));
    inject(DestroyRef).onDestroy(() => this.map?.remove());
  }

  ngAfterViewInit(): void {
    this.map = L.map(this.host().nativeElement, { zoomControl: true }).setView(this.center(), 13);
    L.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', {
      maxZoom: 19,
      attribution: '&copy; OpenStreetMap contributors',
    }).addTo(this.map);
    this.layer.addTo(this.map);
    this.map.on('click', (e: L.LeafletMouseEvent) => {
      if (!this.pickMode()) return;
      const p = { lat: +e.latlng.lat.toFixed(6), lng: +e.latlng.lng.toFixed(6) };
      this.pick.emit(p);
      this.showPicked(p);
    });
    this.showFocus(this.focus(), false);
    this.render(this.points(), false);
    this.showPicked(this.picked());
    // The container may have been laid out after creation (tabs, cards).
    setTimeout(() => this.map?.invalidateSize(), 0);
  }

  private render(points: MapPoint[], animate = true): void {
    if (!this.map) return;
    this.layer.clearLayers();
    for (const p of points) {
      const color = p.status ? STATUS_COLORS[p.status] : '#0d6efd';
      const marker = L.circleMarker([p.latitude, p.longitude], {
        radius: p.precise === false ? 12 : 8,
        color: p.overdue ? '#dc3545' : color,
        weight: p.overdue ? 3 : 2,
        fillColor: color,
        fillOpacity: p.precise === false ? 0.25 : 0.75,
      });
      const lines = [
        p.label ? `<strong>${escapeHtml(p.label)}</strong>` : '',
        p.detail ? escapeHtml(p.detail) : '',
        p.status ? `Status: ${humanize(p.status)}` : '',
        p.overdue ? '<span style="color:#dc3545">Overdue</span>' : '',
        p.precise === false ? '<em>Approximate location</em>' : '',
      ].filter(Boolean);
      marker.bindPopup(lines.join('<br>'));
      if (p.link) marker.on('dblclick', () => this.open.emit(p.link!));
      marker.addTo(this.layer);
    }
    this.fit(animate);
  }

  /** Frames the focused ward (plus any markers in it), or else all markers. */
  private fit(animate: boolean): void {
    if (!this.map) return;
    const points = this.points();
    const markerBounds = points.length > 0
      ? L.latLngBounds(points.map(p => [p.latitude, p.longitude] as [number, number])) : null;
    if (this.focusLayer) {
      const bounds = this.focusLayer.getBounds();
      if (markerBounds && !this.pickMode()) bounds.extend(markerBounds);
      const reduced = typeof matchMedia === 'function' && matchMedia('(prefers-reduced-motion: reduce)').matches;
      if (animate && !reduced) this.map.flyToBounds(bounds.pad(0.1), { maxZoom: WARD_ZOOM, duration: 0.8 });
      else this.map.fitBounds(bounds.pad(0.1), { maxZoom: WARD_ZOOM });
    } else if (markerBounds && !this.pickMode()) {
      this.map.fitBounds(markerBounds.pad(0.15), { maxZoom: 15 });
    }
  }

  private showFocus(f: MapFocus | null, animate = true): void {
    if (!this.map) return;
    this.focusLayer?.remove();
    this.focusLayer = null;
    if (!f) {
      this.fit(animate); // back to the markers' extent
      return;
    }
    this.focusLayer = L.circle([f.latitude, f.longitude], {
      radius: f.radiusMeters ?? 1200, color: '#0d6efd', weight: 2, dashArray: '6 6', fillOpacity: 0.06, interactive: false,
    }).addTo(this.map);
    if (f.label) this.focusLayer.bindTooltip(f.label, { permanent: true, direction: 'top', className: 'fw-semibold' });
    this.fit(animate);
  }

  private showPicked(p: { lat: number; lng: number } | null): void {
    if (!this.map) return;
    this.pickMarker?.remove();
    this.pickMarker = p
      ? L.circleMarker([p.lat, p.lng], { radius: 9, color: '#dc3545', fillColor: '#dc3545', fillOpacity: 0.8 }).addTo(this.map)
      : null;
  }
}

function escapeHtml(s: string): string {
  return s.replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]!);
}
