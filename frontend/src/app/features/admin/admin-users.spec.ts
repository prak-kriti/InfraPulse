import { FormControl } from '@angular/forms';
import { passwordPolicy } from '../auth/register';
import { temporaryPassword } from './admin-users';

describe('temporaryPassword', () => {
  it('always satisfies the password policy and is random', () => {
    const seen = new Set<string>();
    for (let i = 0; i < 50; i++) {
      const p = temporaryPassword();
      expect(passwordPolicy(new FormControl(p))).withContext(p).toBeNull();
      seen.add(p);
    }
    expect(seen.size).toBe(50);
  });
});
