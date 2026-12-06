import { MAX_PHOTO_BYTES, validatePhoto } from './new-complaint';

describe('validatePhoto', () => {
  const file = (type: string, size: number) => new File([new Uint8Array(size)], 'p', { type });

  it('accepts JPEG, PNG and WebP under the size limit', () => {
    for (const t of ['image/jpeg', 'image/png', 'image/webp']) expect(validatePhoto(file(t, 1024))).toBeNull();
  });

  it('rejects other types and oversized files', () => {
    expect(validatePhoto(file('image/gif', 10))).toContain('only JPEG, PNG or WebP');
    expect(validatePhoto(file('application/pdf', 10))).not.toBeNull();
    expect(validatePhoto(file('image/jpeg', MAX_PHOTO_BYTES + 1))).toContain('5 MB');
  });
});
