import { Component, computed, effect, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { AuthService } from '../../core/auth.service';
import { InsightsApi, LookupApi } from '../../core/api.service';
import { errorMessage } from '../../core/errors';
import { COMPLAINT_STATUSES, ComplaintStatus, MapMarker } from '../../core/models';
import { MapFocus, MapPoint, MapView } from '../../shared/map-view';
import { Alert, STATUS_COLORS, humanize } from '../../shared/ui';

@Component({
  selector: 'ip-map-page',
  imports: [FormsModule, MapView, Alert],
  template: `
    <h1 class="h3">{{ title() }}</h1>
    <p class="text-body-secondary small">{{ subtitle() }}</p>
    <div class="row g-2 mb-2">
      <div class="col-sm-4 col-md-3">
        <select class="form-select form-select-sm" aria-label="Status filter" [ngModel]="status()" (ngModelChange)="status.set($event)">
          <option [ngValue]="null">All statuses</option>
          @for (s of statuses; track s) { <option [ngValue]="s">{{ humanize(s) }}</option> }
        </select>
      </div>
      <div class="col-sm-4 col-md-3">
        <select class="form-select form-select-sm" aria-label="Category filter" [ngModel]="categoryId()" (ngModelChange)="categoryId.set($event)">
          <option [ngValue]="null">All categories</option>
          @for (c of lookups()?.categories ?? []; track c.id) { <option [ngValue]="c.id">{{ c.name }}</option> }
        </select>
      </div>
      <div class="col-sm-4 col-md-3">
        <select class="form-select form-select-sm" aria-label="Ward filter" [ngModel]="wardId()" (ngModelChange)="wardId.set($event)">
          <option [ngValue]="null">All wards</option>
          @for (w of lookups()?.wards ?? []; track w.id) { <option [ngValue]="w.id">{{ w.name }}</option> }
        </select>
      </div>
      <div class="col-md-3 small align-self-center text-body-secondary">{{ markers().length }} marker(s)</div>
    </div>
    <ip-alert [message]="error()" />
    <ip-map-view [points]="points()" [focus]="wardFocus()" height="560px" (open)="openLink($event)" />
    <div class="d-flex flex-wrap gap-3 small mt-2" aria-label="Legend">
      @for (s of statuses; track s) {
        <span><span class="legend-dot" [style.background]="colors[s]"></span> {{ humanize(s) }}</span>
      }
      @if (canOpen()) { <span class="text-body-secondary">Double-click a marker to open the complaint.</span> }
    </div>`,
  styles: `.legend-dot { display: inline-block; width: .75rem; height: .75rem; border-radius: 50%; vertical-align: middle; }`,
})
export class MapPage {
  private readonly api = inject(InsightsApi);
  private readonly router = inject(Router);
  private readonly role = inject(AuthService).user()?.role;
  protected readonly lookups = toSignal(inject(LookupApi).lookups());
  protected readonly statuses = COMPLAINT_STATUSES;
  protected readonly colors = STATUS_COLORS;
  protected readonly humanize = humanize;
  protected readonly status = signal<ComplaintStatus | null>(null);
  protected readonly categoryId = signal<number | null>(null);
  protected readonly wardId = signal<number | null>(null);
  protected readonly markers = signal<MapMarker[]>([]);
  protected readonly error = signal<string | null>(null);
  protected readonly canOpen = computed(() => this.role === 'Officer');

  protected readonly title = computed(() =>
    this.role === 'Officer' ? 'Department map' : this.role === 'FieldWorker' ? 'My work locations' : 'Issues in your city');
  protected readonly subtitle = computed(() =>
    this.role === 'Citizen'
      ? 'Public view: locations are approximate (about 100 m) and no personal details are shown.'
      : 'Precise locations for complaints within your scope.');

  /** Choosing a ward flies the map to that Lucknow locality and outlines it. */
  protected readonly wardFocus = computed<MapFocus | null>(() => {
    const ward = this.lookups()?.wards.find(w => w.id === this.wardId());
    return ward ? { latitude: ward.centroidLatitude, longitude: ward.centroidLongitude, label: ward.name } : null;
  });

  protected readonly points = computed<MapPoint[]>(() => this.markers().map(m => ({
    latitude: m.latitude,
    longitude: m.longitude,
    status: m.status,
    label: m.complaintNumber ?? m.category,
    detail: m.title ? `${m.title} · ${m.category}` : (m.priority ? `Priority ${m.priority}` : undefined),
    precise: m.isPrecise,
    overdue: m.isOverdue,
    link: this.role === 'Officer' && m.id ? `/officer/complaints/${m.id}` : null,
  })));

  constructor() {
    effect(onCleanup => {
      const sub = this.api.map({ status: this.status(), categoryId: this.categoryId(), wardId: this.wardId() }).subscribe({
        next: m => { this.markers.set(m); this.error.set(null); },
        error: e => this.error.set(errorMessage(e)),
      });
      onCleanup(() => sub.unsubscribe());
    });
  }

  protected openLink(link: string): void { void this.router.navigateByUrl(link); }
}
