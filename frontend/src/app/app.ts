import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AuthService } from './core/auth.service';
import { Role } from './core/models';
import { humanize } from './shared/ui';

interface NavItem { label: string; link: string; roles: Role[]; exact?: boolean; }

const NAV: NavItem[] = [
  { label: 'My complaints', link: '/citizen', roles: ['Citizen'], exact: true },
  { label: 'Report an issue', link: '/citizen/new', roles: ['Citizen'] },
  { label: 'Dashboard', link: '/officer', roles: ['Officer'], exact: true },
  { label: 'Reopen requests', link: '/officer/reopen-requests', roles: ['Officer'] },
  { label: 'My assignments', link: '/worker', roles: ['FieldWorker'], exact: true },
  { label: 'Map', link: '/map', roles: ['Citizen', 'Officer', 'FieldWorker'] },
  { label: 'Analytics', link: '/analytics', roles: ['Officer', 'Administrator'] },
  { label: 'Tickets', link: '/admin/tickets', roles: ['Administrator'] },
  { label: 'Users', link: '/admin/users', roles: ['Administrator'] },
  { label: 'Master data', link: '/admin/master-data', roles: ['Administrator'] },
  { label: 'Policies', link: '/admin/policies', roles: ['Administrator'] },
  { label: 'Audit trail', link: '/admin/audit', roles: ['Administrator'] },
  { label: 'Operations Portal', link: '/open-portal', roles: ['Officer', 'FieldWorker', 'Administrator'] },
];

@Component({
  selector: 'ip-root',
  imports: [RouterOutlet, RouterLink, RouterLinkActive],
  templateUrl: './app.html',
  styleUrl: './app.css',
})
export class App {
  protected readonly auth = inject(AuthService);
  protected readonly menuOpen = signal(false);
  protected readonly humanize = humanize;
  protected readonly nav = computed(() => {
    const user = this.auth.user();
    if (!user || user.mustChangePassword) return [];
    return NAV.filter(n => n.roles.includes(user.role));
  });
}
