import { Component, computed, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { CitizenApi, LookupApi } from '../../core/api.service';
import { toApiError } from '../../core/errors';
import { Alert } from '../../shared/ui';
import { DEFAULT_CENTER, MapFocus, MapView } from '../../shared/map-view';

export const MAX_PHOTOS = 5;
export const MAX_PHOTO_BYTES = 5 * 1024 * 1024;
export const ACCEPTED_TYPES = ['image/jpeg', 'image/png', 'image/webp'];

/** Client-side pre-check only; the server re-validates file content, size and dimensions. */
export function validatePhoto(file: File): string | null {
  if (!ACCEPTED_TYPES.includes(file.type)) return `${file.name}: only JPEG, PNG or WebP images are accepted.`;
  if (file.size > MAX_PHOTO_BYTES) return `${file.name}: larger than 5 MB.`;
  return null;
}

@Component({
  selector: 'ip-new-complaint',
  imports: [ReactiveFormsModule, Alert, MapView],
  template: `
    <h1 class="h3">Report an issue</h1>
    <p class="text-body-secondary">Describe the problem and mark its location. Photo location data (GPS/EXIF) is removed automatically on upload.</p>
    <ip-alert [message]="error()" />
    <form [formGroup]="form" (ngSubmit)="submit()" novalidate class="row g-4">
      <div class="col-lg-6">
        <div class="mb-3">
          <label class="form-label" for="title">Title</label>
          <input id="title" class="form-control" formControlName="title" maxlength="150" placeholder="e.g. Deep pothole near the bus stop"
                 [class.is-invalid]="bad('title')" />
          <div class="invalid-feedback">{{ fieldError('title') ?? 'Enter a title (5–150 characters).' }}</div>
        </div>
        <div class="mb-3">
          <label class="form-label" for="description">Description</label>
          <textarea id="description" class="form-control" rows="5" formControlName="description" maxlength="2000"
                    [class.is-invalid]="bad('description')"></textarea>
          <div class="form-text">{{ form.controls.description.value.length }}/2000</div>
          <div class="invalid-feedback">{{ fieldError('description') ?? 'Describe the issue (10–2000 characters).' }}</div>
        </div>
        <div class="row g-3 mb-3">
          <div class="col-sm-6">
            <label class="form-label" for="category">Category</label>
            <select id="category" class="form-select" formControlName="categoryId" [class.is-invalid]="bad('categoryId')">
              <option [ngValue]="null" disabled>Select…</option>
              @for (c of lookups()?.categories ?? []; track c.id) { <option [ngValue]="c.id">{{ c.name }}</option> }
            </select>
            @if (selectedCategory(); as c) { <div class="form-text">Routed to {{ c.department }}</div> }
            <div class="invalid-feedback">Select a category.</div>
          </div>
          <div class="col-sm-6">
            <label class="form-label" for="ward">Ward</label>
            <select id="ward" class="form-select" formControlName="wardId" (change)="centerOnWard()" [class.is-invalid]="bad('wardId')">
              <option [ngValue]="null" disabled>Select…</option>
              @for (w of lookups()?.wards ?? []; track w.id) { <option [ngValue]="w.id">{{ w.name }}</option> }
            </select>
            <div class="invalid-feedback">Select a ward.</div>
          </div>
        </div>
        <div class="mb-3">
          <label class="form-label" for="address">Address / landmark (optional)</label>
          <input id="address" class="form-control" formControlName="addressText" maxlength="300" />
        </div>
        <div class="mb-3">
          <label class="form-label" for="photos">Photos (optional, up to {{ maxPhotos }})</label>
          <input id="photos" class="form-control" type="file" accept="image/jpeg,image/png,image/webp" multiple (change)="onFiles($event)" />
          <div class="form-text">JPEG, PNG or WebP, max 5 MB each.</div>
          @for (f of files(); track f.name) { <span class="badge text-bg-light border me-1">{{ f.name }}</span> }
          @for (w of fileWarnings(); track w) { <div class="text-danger small">{{ w }}</div> }
        </div>
      </div>
      <div class="col-lg-6">
        <label class="form-label" id="mapLabel">Location — click the map to place the marker</label>
        <ip-map-view [pickMode]="true" [picked]="location()" [center]="center()" [focus]="wardFocus()" height="380px"
                     ariaLabel="Pick the issue location" (pick)="location.set($event)" />
        @if (location(); as l) {
          <div class="form-text">Selected: {{ l.lat.toFixed(5) }}, {{ l.lng.toFixed(5) }}</div>
        } @else if (submitted()) {
          <div class="text-danger small">Click the map to mark the location.</div>
        }
        @if (fieldError('latitude')) { <div class="text-danger small">The location must be inside the municipal service area.</div> }
        <button type="button" class="btn btn-link btn-sm px-0" (click)="useMyLocation()">Use my current location</button>
      </div>
      <div class="col-12">
        <button class="btn btn-primary" type="submit" [disabled]="busy()">
          @if (busy()) { <span class="spinner-border spinner-border-sm me-1"></span> {{ progress() }} } @else { Submit complaint }
        </button>
      </div>
    </form>`,
})
export class NewComplaintPage {
  private readonly api = inject(CitizenApi);
  private readonly router = inject(Router);
  protected readonly lookups = toSignal(inject(LookupApi).lookups());
  protected readonly maxPhotos = MAX_PHOTOS;

  protected readonly form = inject(FormBuilder).nonNullable.group({
    title: ['', [Validators.required, Validators.minLength(5), Validators.maxLength(150)]],
    description: ['', [Validators.required, Validators.minLength(10), Validators.maxLength(2000)]],
    categoryId: [null as number | null, Validators.required],
    wardId: [null as number | null, Validators.required],
    addressText: [''],
  });

  protected readonly location = signal<{ lat: number; lng: number } | null>(null);
  protected readonly center = signal<[number, number]>(DEFAULT_CENTER);
  protected readonly wardFocus = signal<MapFocus | null>(null);
  protected readonly files = signal<File[]>([]);
  protected readonly fileWarnings = signal<string[]>([]);
  protected readonly busy = signal(false);
  protected readonly progress = signal('');
  protected readonly submitted = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly serverErrors = signal<Record<string, string[]>>({});
  private readonly categoryId = toSignal(this.form.controls.categoryId.valueChanges, { initialValue: null });
  protected readonly selectedCategory = computed(() => this.lookups()?.categories.find(c => c.id === this.categoryId()));

  protected bad(name: keyof typeof this.form.controls): boolean {
    const c = this.form.controls[name];
    return ((c.touched || this.submitted()) && c.invalid) || !!this.serverErrors()[name];
  }

  protected fieldError(name: string): string | null { return this.serverErrors()[name]?.join(' ') ?? null; }

  /** Choosing a ward flies the map to that Lucknow locality so the citizen can pin the exact spot. */
  protected centerOnWard(): void {
    const ward = this.lookups()?.wards.find(w => w.id === this.form.controls.wardId.value);
    if (ward) this.center.set([ward.centroidLatitude, ward.centroidLongitude]);
    this.wardFocus.set(ward ? { latitude: ward.centroidLatitude, longitude: ward.centroidLongitude, label: ward.name } : null);
  }

  protected useMyLocation(): void {
    navigator.geolocation?.getCurrentPosition(p =>
      this.location.set({ lat: +p.coords.latitude.toFixed(6), lng: +p.coords.longitude.toFixed(6) }));
  }

  protected onFiles(event: Event): void {
    const list = Array.from((event.target as HTMLInputElement).files ?? []);
    const warnings = list.map(validatePhoto).filter((w): w is string => !!w);
    if (list.length > MAX_PHOTOS) warnings.push(`Only the first ${MAX_PHOTOS} photos will be uploaded.`);
    this.fileWarnings.set(warnings);
    this.files.set(list.filter(f => !validatePhoto(f)).slice(0, MAX_PHOTOS));
  }

  async submit(): Promise<void> {
    this.submitted.set(true);
    this.form.markAllAsTouched();
    const loc = this.location();
    if (this.form.invalid || !loc) return;

    this.busy.set(true);
    this.error.set(null);
    this.serverErrors.set({});
    try {
      const v = this.form.getRawValue();
      this.progress.set('Submitting…');
      const created = await firstValueFrom(this.api.create({
        title: v.title, description: v.description, categoryId: v.categoryId!, wardId: v.wardId!,
        latitude: loc.lat, longitude: loc.lng, addressText: v.addressText || null,
      }));
      const failures: string[] = [];
      for (const [i, f] of this.files().entries()) {
        this.progress.set(`Uploading photo ${i + 1} of ${this.files().length}…`);
        try { await firstValueFrom(this.api.uploadPhoto(created.id, f)); }
        catch (e) { failures.push(`${f.name}: ${toApiError(e).message}`); }
      }
      await this.router.navigate(['/citizen/complaints', created.id], {
        state: { notice: failures.length ? `Complaint submitted, but some photos failed: ${failures.join('; ')}` : `Complaint ${created.complaintNumber} submitted.` },
      });
    } catch (e) {
      const err = toApiError(e);
      this.error.set(err.message);
      this.serverErrors.set(err.fieldErrors);
    } finally {
      this.busy.set(false);
    }
  }
}
