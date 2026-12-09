import { vi } from 'vitest';

// fetch'i taklit eder: verilen durum kodu ve gövdeyle cevap döner, çağrıları kaydeder.
export function mockFetch(status, body) {
  const fetchMock = vi.fn(async () => ({
    ok: status >= 200 && status < 300,
    status,
    json: async () => {
      if (body === undefined) {
        throw new SyntaxError('Boş gövde');
      }
      return body;
    }
  }));
  vi.stubGlobal('fetch', fetchMock);
  return fetchMock;
}

// Ağ hatası (sunucuya hiç ulaşılamaması) taklidi.
export function mockNetworkError() {
  const fetchMock = vi.fn(async () => {
    throw new TypeError('Failed to fetch');
  });
  vi.stubGlobal('fetch', fetchMock);
  return fetchMock;
}

// Son fetch çağrısının adresini ve ayarlarını döndürür.
export function lastRequest(fetchMock) {
  const [url, options] = fetchMock.mock.calls.at(-1);
  return { url: String(url), options: options ?? {} };
}

export function login(token = 'test-token') {
  sessionStorage.setItem('authToken', token);
}
