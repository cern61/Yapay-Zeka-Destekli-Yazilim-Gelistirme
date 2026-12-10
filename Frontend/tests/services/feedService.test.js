import { beforeEach, describe, expect, it } from 'vitest';
import { getHomeFeed, getPublicFeed } from '../../src/services/feedService.js';
import { lastRequest, login, mockFetch, mockNetworkError } from '../helpers.js';

const page = { items: [{ id: 't1' }], nextCursor: 'next' };

describe('feedService', () => {
  beforeEach(() => sessionStorage.clear());

  describe('getPublicFeed', () => {
    it('giriş yapmadan genel akışı getirir', async () => {
      const fetchMock = mockFetch(200, page);

      const result = await getPublicFeed();

      expect(result).toEqual(page);
      expect(lastRequest(fetchMock).url).toBe('http://api.test/api/feed/public');
      expect(lastRequest(fetchMock).options.headers.Authorization).toBeUndefined();
    });

    it('cursor ile sonraki sayfayı ister', async () => {
      const fetchMock = mockFetch(200, page);

      await getPublicFeed('abc');

      expect(lastRequest(fetchMock).url).toBe('http://api.test/api/feed/public?cursor=abc');
    });

    it('beklenmeyen cevap formatında hata verir', async () => {
      mockFetch(200, { tweets: [] });

      await expect(getPublicFeed()).rejects.toThrow('Backend yanıt formatı beklenen yapıda değil.');
    });
  });

  describe('getHomeFeed', () => {
    it('giriş yapılmadıysa istek atmadan hata verir', async () => {
      const fetchMock = mockFetch(200, page);

      await expect(getHomeFeed()).rejects.toThrow('giriş yapmalısınız');
      expect(fetchMock).not.toHaveBeenCalled();
    });

    it('token ile kişisel akışı getirir', async () => {
      login('abc');
      const fetchMock = mockFetch(200, page);

      const result = await getHomeFeed('c1');

      expect(result.items).toHaveLength(1);
      expect(lastRequest(fetchMock).url).toBe('http://api.test/api/feed/home?cursor=c1');
      expect(lastRequest(fetchMock).options.headers.Authorization).toBe('Bearer abc');
    });

    it('bozuk cursor (400) cevabında backend mesajını gösterir', async () => {
      login();
      mockFetch(400, { title: 'One or more validation errors occurred.' });

      await expect(getHomeFeed('bozuk')).rejects.toThrow('One or more validation errors occurred.');
    });

    it('sunucuya ulaşılamazsa anlaşılır hata verir', async () => {
      login();
      mockNetworkError();

      await expect(getHomeFeed()).rejects.toThrow('Kişiselleştirilmiş akışa ulaşılamadı.');
    });
  });
});
