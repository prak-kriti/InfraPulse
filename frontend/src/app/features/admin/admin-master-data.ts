import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Observable, firstValueFrom } from 'rxjs';
import { AdminApi, LookupApi } from '../../core/api.service';
import { errorMessage } from '../../core/errors';
import { Category, Department, Lookups, PRIORITIES, Priority, Ward } from '../../core/models';
import { Alert, Spinner } from '../../shared/ui';

type Tab = 'departments' | 'wards' | 'categories';

@Component({
  selector: 'ip-admin-master-data',
  imports: [FormsModule, Alert, Spinner],
  template: `
    <h1 class="h3">Master data</h1>
    <ul class="nav nav-tabs mb-3">
      @for (t of tabs; track t) {
        <li class="nav-item"><button class="nav-link text-capitalize" [class.active]="tab() === t" (click)="tab.set(t)">{{ t }}</button></li>
      }
    </ul>
    <ip-alert kind="success" [message]="notice()" />
    <ip-alert [message]="error()" />
    @if (data(); as d) {
      @switch (tab()) {
        @case ('departments') {
          <table class="table table-sm align-middle small">
            <thead><tr><th>Code</th><th>Name</th><th>Active</th><th></th></tr></thead>
            <tbody>
              @for (x of dept; track $index) {
                <tr>
                  <td><input class="form-control form-control-sm" [(ngModel)]="x.code" maxlength="20" aria-label="Code" /></td>
                  <td><input class="form-control form-control-sm" [(ngModel)]="x.name" maxlength="100" aria-label="Name" /></td>
                  <td><input type="checkbox" class="form-check-input" [(ngModel)]="x.isActive" aria-label="Active" /></td>
                  <td><button class="btn btn-sm btn-outline-primary" [disabled]="busy()" (click)="save(api.saveDepartment(x.id || null, { code: x.code, name: x.name, isActive: x.isActive }), x.name)">Save</button></td>
                </tr>
              }
            </tbody>
          </table>
          <button class="btn btn-sm btn-outline-secondary" (click)="dept.push({ id: 0, code: '', name: '', isActive: true })">+ Add department</button>
        }
        @case ('wards') {
          <table class="table table-sm align-middle small">
            <thead><tr><th>Code</th><th>Name</th><th>Centroid lat</th><th>Centroid lng</th><th>Active</th><th></th></tr></thead>
            <tbody>
              @for (x of wards; track $index) {
                <tr>
                  <td><input class="form-control form-control-sm" [(ngModel)]="x.code" maxlength="20" aria-label="Code" /></td>
                  <td><input class="form-control form-control-sm" [(ngModel)]="x.name" maxlength="100" aria-label="Name" /></td>
                  <td><input type="number" step="0.0001" class="form-control form-control-sm" [(ngModel)]="x.centroidLatitude" aria-label="Latitude" /></td>
                  <td><input type="number" step="0.0001" class="form-control form-control-sm" [(ngModel)]="x.centroidLongitude" aria-label="Longitude" /></td>
                  <td><input type="checkbox" class="form-check-input" [(ngModel)]="x.isActive" aria-label="Active" /></td>
                  <td><button class="btn btn-sm btn-outline-primary" [disabled]="busy()" (click)="save(api.saveWard(x.id || null, { code: x.code, name: x.name, centroidLatitude: x.centroidLatitude, centroidLongitude: x.centroidLongitude, isActive: x.isActive }), x.name)">Save</button></td>
                </tr>
              }
            </tbody>
          </table>
          <button class="btn btn-sm btn-outline-secondary" (click)="wards.push({ id: 0, code: '', name: '', centroidLatitude: 26.8467, centroidLongitude: 80.9462, isActive: true })">+ Add ward</button>
        }
        @case ('categories') {
          <table class="table table-sm align-middle small">
            <thead><tr><th>Name</th><th>Department</th><th>Default priority</th><th>Active</th><th></th></tr></thead>
            <tbody>
              @for (x of cats; track $index) {
                <tr>
                  <td><input class="form-control form-control-sm" [(ngModel)]="x.name" maxlength="100" aria-label="Name" /></td>
                  <td><select class="form-select form-select-sm" [(ngModel)]="x.departmentId" aria-label="Department">
                    @for (dp of d.departments; track dp.id) { <option [ngValue]="dp.id">{{ dp.name }}</option> }</select></td>
                  <td><select class="form-select form-select-sm" [(ngModel)]="x.defaultPriority" aria-label="Default priority">
                    @for (p of priorities; track p) { <option [value]="p">{{ p }}</option> }</select></td>
                  <td><input type="checkbox" class="form-check-input" [(ngModel)]="x.isActive" aria-label="Active" /></td>
                  <td><button class="btn btn-sm btn-outline-primary" [disabled]="busy()" (click)="save(api.saveCategory(x.id || null, { name: x.name, departmentId: x.departmentId, defaultPriority: x.defaultPriority, isActive: x.isActive }), x.name)">Save</button></td>
                </tr>
              }
            </tbody>
          </table>
          <button class="btn btn-sm btn-outline-secondary" (click)="addCategory(d)">+ Add category</button>
        }
      }
      <p class="small text-body-secondary mt-3">Deactivated entries remain on existing complaints but are hidden from new submissions.</p>
    } @else if (!error()) { <ip-spinner /> }`,
})
export class AdminMasterDataPage {
  protected readonly api = inject(AdminApi);
  private readonly lookupsApi = inject(LookupApi);
  protected readonly tabs: Tab[] = ['departments', 'wards', 'categories'];
  protected readonly priorities = PRIORITIES;
  protected readonly tab = signal<Tab>('departments');
  protected readonly data = signal<Lookups | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);
  protected dept: Department[] = [];
  protected wards: Ward[] = [];
  protected cats: (Omit<Category, 'department'> & { defaultPriority: Priority })[] = [];

  constructor() { void this.load(); }

  private async load(): Promise<void> {
    try {
      // The API includes inactive entries for administrators.
      const d = await firstValueFrom(this.lookupsApi.lookups(true));
      this.data.set(d);
      this.dept = d.departments.map(x => ({ ...x }));
      this.wards = d.wards.map(x => ({ ...x }));
      this.cats = d.categories.map(x => ({ ...x }));
    } catch (e) {
      this.error.set(errorMessage(e));
    }
  }

  protected addCategory(d: Lookups): void {
    this.cats.push({ id: 0, name: '', departmentId: d.departments[0]?.id ?? 0, defaultPriority: 'Medium', isActive: true });
  }

  protected async save(req: Observable<unknown>, name: string): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    this.notice.set(null);
    try {
      await firstValueFrom(req);
      this.notice.set(`Saved “${name}”.`);
      await this.load();
      this.lookupsApi.lookups(true); // refresh the shared cache used by other pages
    } catch (e) {
      this.error.set(errorMessage(e));
    } finally {
      this.busy.set(false);
    }
  }
}
