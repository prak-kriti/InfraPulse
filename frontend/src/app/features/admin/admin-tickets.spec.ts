import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { AdminTicket, AdminTicketDashboard, AdminUser, PagedResult } from '../../core/models';
import { AdminTicketsPage } from './admin-tickets';

const officer = (id: string, departmentId: number, isActive = true): AdminUser => ({
  id, fullName: `Officer ${id}`, email: `${id}@infrapulse.test`, role: 'Officer', departmentId, department: null,
  isActive, mustChangePassword: false, isLockedOut: false, createdAt: '2026-12-01T00:00:00Z',
});

const ticket: AdminTicket = {
  id: 't1', ticketNumber: 'IP-2026-000123', category: 'Pothole', ward: 'Ward 1 – Hazratganj', departmentId: 1,
  department: 'Roads & Footpaths', status: 'Submitted', priority: null, createdAt: '2026-12-05T10:00:00Z', dueAt: null,
  isOverdue: false, handlingOfficerId: null, handlingOfficer: null, callCount: 0, lastCallAt: null,
};

const dashboard: AdminTicketDashboard = {
  total: 1, open: 1, unassigned: 1, overdue: 0, resolvedLast30Days: 0, byStatus: [],
  byDepartment: [{ departmentId: 1, department: 'Roads & Footpaths', open: 1, unassigned: 1, overdue: 0 }],
  officerLoad: [],
};

describe('AdminTicketsPage', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [AdminTicketsPage],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
  });

  async function render() {
    const fixture = TestBed.createComponent(AdminTicketsPage);
    fixture.detectChanges();
    http.expectOne(r => r.url === '/api/admin/users').flush({
      items: [officer('roads', 1), officer('water', 2), officer('gone', 1, false)], page: 1, pageSize: 100, totalCount: 3,
    } satisfies PagedResult<AdminUser>);
    http.expectOne('/api/lookups').flush({ departments: [], wards: [], categories: [] });
    await fixture.whenStable();
    http.expectOne('/api/admin/tickets/dashboard').flush(dashboard);
    http.expectOne(r => r.url === '/api/admin/tickets').flush({ items: [ticket], page: 1, pageSize: 25, totalCount: 1 });
    await fixture.whenStable();
    return fixture;
  }

  it('lists de-identified references and offers only active officers of the ticket department', async () => {
    const fixture = await render();
    const el: HTMLElement = fixture.nativeElement;
    expect(el.textContent).toContain('IP-2026-000123');
    expect(el.textContent).toContain('Not routed to an officer');
    const options = Array.from(el.querySelectorAll<HTMLOptionElement>('tbody select option')).map(o => o.textContent!.trim());
    expect(options).toContain('Officer roads');
    expect(options).not.toContain('Officer water'); // other department
    expect(options).not.toContain('Officer gone');  // inactive
  });

  it('routes a ticket to the chosen officer', async () => {
    const fixture = await render();
    const select = fixture.nativeElement.querySelector('tbody select') as HTMLSelectElement;
    select.value = select.options[1].value;
    select.dispatchEvent(new Event('change'));
    await fixture.whenStable();
    const req = http.expectOne('/api/admin/tickets/t1/handling-officer');
    expect(req.request.method).toBe('PUT');
    expect(req.request.body).toEqual({ officerId: 'roads' });
    req.flush(null, { status: 204, statusText: 'No Content' });
    await fixture.whenStable();
    fixture.detectChanges(); // run the reload effects
    http.expectOne('/api/admin/tickets/dashboard').flush(dashboard);
    http.expectOne(r => r.url === '/api/admin/tickets').flush({ items: [{ ...ticket, handlingOfficerId: 'roads' }], page: 1, pageSize: 25, totalCount: 1 });
    await fixture.whenStable();
    expect(fixture.nativeElement.textContent).toContain('routed to Officer roads');
  });

  afterEach(() => http.verify());
});
