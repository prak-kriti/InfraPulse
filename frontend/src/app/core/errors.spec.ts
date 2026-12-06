import { HttpErrorResponse } from '@angular/common/http';
import { toApiError } from './errors';

describe('toApiError', () => {
  it('flattens validation errors into the message', () => {
    const e = toApiError(new HttpErrorResponse({
      status: 400, error: { title: 'Validation failed', code: 'validation_failed', errors: { title: ['Title is required.'] } },
    }));
    expect(e.message).toBe('Title is required.');
    expect(e.fieldErrors['title']).toEqual(['Title is required.']);
  });

  it('explains concurrency conflicts', () => {
    const e = toApiError(new HttpErrorResponse({ status: 409, error: { title: 'Conflict', code: 'concurrency_conflict' } }));
    expect(e.code).toBe('concurrency_conflict');
    expect(e.message).toContain('Someone else changed');
  });

  it('handles network and rate-limit errors', () => {
    expect(toApiError(new HttpErrorResponse({ status: 0 })).message).toContain('Cannot reach the server');
    expect(toApiError(new HttpErrorResponse({ status: 429 })).message).toContain('Too many attempts');
    expect(toApiError(new Error('x')).message).toBe('Something went wrong.');
  });
});
