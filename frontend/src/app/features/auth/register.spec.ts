import { FormControl, FormGroup } from '@angular/forms';
import { matchesField, passwordPolicy } from './register';

describe('password validators', () => {
  const check = (v: string) => passwordPolicy(new FormControl(v));

  it('mirrors the server policy (10+ chars, upper, lower, digit)', () => {
    expect(check('Demo-Pass-2026')).toBeNull();
    expect(check('Short1A')).toEqual({ policy: true });
    expect(check('alllowercase123')).toEqual({ policy: true });
    expect(check('ALLUPPERCASE123')).toEqual({ policy: true });
    expect(check('NoDigitsHereAtAll')).toEqual({ policy: true });
    expect(check('')).toEqual({ policy: true });
  });

  it('matchesField compares with a sibling control', () => {
    const group = new FormGroup({ newPassword: new FormControl('Abcdefghij1'), confirm: new FormControl('Abcdefghij1', matchesField('newPassword')) });
    expect(group.controls.confirm.errors).toBeNull();
    group.controls.confirm.setValue('different');
    expect(group.controls.confirm.errors).toEqual({ mismatch: true });
  });
});
