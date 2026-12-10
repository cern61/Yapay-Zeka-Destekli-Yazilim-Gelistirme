import { beforeEach, describe, expect, it, vi } from 'vitest';
import { loginUser, registerUser } from '../../src/services/authService.js';
import { lastRequest, mockFetch, mockNetworkError } from '../helpers.js';

const authResponse = {
  accessToken: 'jwt-token',
  expiresAt: '2026-12-31T00:00:00Z',
  user: { id: '1', username: 'ali_test', displayName: 'Ali Test' }
};

describe('authService', () => {
  beforeEach(() => sessionStorage.clear());

  describe('registerUser', () => {
    it('alanları kırpıp /api/auth/register adresine POST eder', async () => {
      const fetchMock = mockFetch(201, authResponse);

      await registerUser({
        username: '  ali_test ',
        displayName: ' Ali Test ',
        email: ' ali@example.com ',
        password: ' sifre boslukla '
      });

      const { url, options } = lastRequest(fetchMock);
      expect(url).toBe('http://api.test/api/auth/register');
      expect(options.method).toBe('POST');
      expect(JSON.parse(options.body)).toEqual({
        username: 'ali_test',
        displayName: 'Ali Test',
        email: 'ali@example.com',
        password: ' sifre boslukla '   // şifre kırpılmamalı
      });
    });

    it('başarılı kayıtta token ve kullanıcıyı sessionStorage\'a yazar', async () => {
      mockFetch(201, authResponse);

      const result = await registerUser({
        username: 'ali_test', displayName: 'Ali Test', email: 'ali@example.com', password: 'GucluSifre123'
      });

      expect(result).toEqual(authResponse);
      expect(sessionStorage.getItem('authToken')).toBe('jwt-token');
      expect(JSON.parse(sessionStorage.getItem('authUser'))).toEqual(authResponse.user);
    });

    it('backend doğrulama hatalarını tek mesajda birleştirir', async () => {
      mockFetch(400, {
        errors: {
          username: ['Kullanıcı adı zaten kullanılıyor.'],
          email: ['E-posta zaten kayıtlı.']
        }
      });

      await expect(registerUser({
        username: 'ali_test', displayName: 'Ali', email: 'ali@example.com', password: 'GucluSifre123'
      })).rejects.toThrow('Kullanıcı adı zaten kullanılıyor. E-posta zaten kayıtlı.');
      expect(sessionStorage.getItem('authToken')).toBeNull();
    });
  });

  describe('loginUser', () => {
    it('giriş bilgisini kırpıp /api/auth/login adresine gönderir', async () => {
      const fetchMock = mockFetch(200, authResponse);

      await loginUser({ login: '  ali_test  ', password: 'GucluSifre123' });

      const { url, options } = lastRequest(fetchMock);
      expect(url).toBe('http://api.test/api/auth/login');
      expect(JSON.parse(options.body)).toEqual({ login: 'ali_test', password: 'GucluSifre123' });
      expect(sessionStorage.getItem('authToken')).toBe('jwt-token');
    });

    it('401 cevabında backend mesajını gösterir ve token kaydetmez', async () => {
      mockFetch(401, { title: 'Unauthorized' });

      await expect(loginUser({ login: 'ali_test', password: 'yanlis' })).rejects.toThrow('Unauthorized');
      expect(sessionStorage.getItem('authToken')).toBeNull();
    });

    it('gövdesiz hata cevabında HTTP durum kodunu gösterir', async () => {
      mockFetch(500, undefined);

      await expect(loginUser({ login: 'ali_test', password: 'x' })).rejects.toThrow('HTTP 500');
    });

    it('sunucuya ulaşılamazsa anlaşılır bir hata verir', async () => {
      mockNetworkError();

      await expect(loginUser({ login: 'ali_test', password: 'x' }))
        .rejects.toThrow('Backend sunucusuna bağlanılamadı.');
    });

    it('cevapta accessToken yoksa hata verir', async () => {
      mockFetch(200, { user: authResponse.user });

      await expect(loginUser({ login: 'ali_test', password: 'x' }))
        .rejects.toThrow('API yanıtında accessToken bulunamadı.');
    });
  });

  it('API adresi tanımlı değilse istek atmadan hata verir', async () => {
    vi.stubEnv('VITE_API_BASE_URL', '');
    vi.resetModules();
    const fetchMock = mockFetch(200, authResponse);
    const { loginUser: loginWithoutApi } = await import('../../src/services/authService.js');

    await expect(loginWithoutApi({ login: 'ali_test', password: 'x' }))
      .rejects.toThrow('Backend API adresi tanımlanmamış.');
    expect(fetchMock).not.toHaveBeenCalled();
  });
});
