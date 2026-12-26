import { ApiError } from 'Utilities/Fetch/fetchJson';

// Validation errors come as a list, everything else as an object with a message
export function describeApiError(error: ApiError | null | undefined) {
  const body: unknown = error?.statusBody;

  if (Array.isArray(body)) {
    return body
      .map((e: { errorMessage?: string }) => e.errorMessage)
      .filter(Boolean)
      .join(', ');
  }

  return (body as { message?: string } | undefined)?.message ?? '';
}
