import getQueryPath from 'Utilities/Fetch/getQueryPath';

export function apiHeaders(json = false): HeadersInit {
  return {
    ...(json ? { 'Content-Type': 'application/json' } : {}),
    'X-Api-Key': window.Whisparr.apiKey,
    'X-Whisparr-Client': 'Whisparr',
  };
}

// Validation errors come as a list, everything else as an object with a message
function describeError(body: unknown) {
  if (Array.isArray(body)) {
    return body
      .map((e: { errorMessage?: string }) => e.errorMessage)
      .filter(Boolean)
      .join(', ');
  }

  return (body as { message?: string } | null)?.message;
}

/**
 * Calls the API and throws an error with the server's own explanation when it fails.
 */
async function requestApi<T>(path: string, init: RequestInit = {}) {
  const response = await fetch(getQueryPath(path), {
    headers: apiHeaders(),
    ...init,
  });

  const body: unknown = await response.json().catch(() => null);

  if (!response.ok) {
    throw new Error(
      describeError(body) || response.statusText || `HTTP ${response.status}`
    );
  }

  return body as T | null;
}

export default requestApi;
