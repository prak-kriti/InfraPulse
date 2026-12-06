import { HttpErrorResponse } from '@angular/common/http';

export interface ApiError { message: string; fieldErrors: Record<string, string[]>; code: string | null; status: number; }

/** Normalises RFC 7807 problem responses from the API into a display-friendly shape. */
export function toApiError(err: unknown): ApiError {
  if (err instanceof HttpErrorResponse) {
    const body = err.error ?? {};
    const fieldErrors: Record<string, string[]> = body.errors ?? {};
    const fieldText = Object.values(fieldErrors).flat();
    let message: string = body.title ?? err.message;
    if (err.status === 0) message = 'Cannot reach the server. Check your connection and try again.';
    else if (err.status === 429) message = 'Too many attempts. Please wait a minute and try again.';
    else if (err.status === 409 && body.code === 'concurrency_conflict') message = 'Someone else changed this record. It has been reloaded — please try again.';
    else if (fieldText.length > 0 && body.code === 'validation_failed') message = fieldText.join(' ');
    return { message, fieldErrors, code: body.code ?? null, status: err.status };
  }
  return { message: 'Something went wrong.', fieldErrors: {}, code: null, status: -1 };
}

export const errorMessage = (err: unknown): string => toApiError(err).message;
